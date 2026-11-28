using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.Entity.Core.EntityClient;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Web;
using System.Web.Mvc;
using ClothingShop.Filters;
using ClothingShop.Models;

namespace ClothingShop.Areas.Admin.Controllers
{
    public class BackupFileInfo
    {
        public string FileName { get; set; }
        public DateTime CreatedAt { get; set; }
        public long SizeBytes { get; set; }

        public string SizeFormatted
        {
            get
            {
                if (SizeBytes >= 1024 * 1024)
                    return (SizeBytes / (1024.0 * 1024.0)).ToString("0.00") + " MB";
                return Math.Max(1, SizeBytes / 1024.0).ToString("0.0") + " KB";
            }
        }
    }

    [AdminAuthorize(Roles = AppRoles.Admin)]
    public class DatabaseBackupController : AdminBaseController
    {
        private ClothingShopDBEntities db = new ClothingShopDBEntities();

        private SqlConnectionStringBuilder GetSqlBuilder()
        {
            var efConn = ConfigurationManager.ConnectionStrings["ClothingShopDBEntities"].ConnectionString;
            var efBuilder = new EntityConnectionStringBuilder(efConn);
            return new SqlConnectionStringBuilder(efBuilder.ProviderConnectionString);
        }

        private string GetMasterConnectionString(SqlConnectionStringBuilder sqlBuilder)
        {
            var masterBuilder = new SqlConnectionStringBuilder(sqlBuilder.ConnectionString)
            {
                InitialCatalog = "master"
            };
            return masterBuilder.ConnectionString;
        }

        private string ResolveBackupDirectory(SqlConnectionStringBuilder sqlBuilder)
        {
            // Ưu tiên thư mục Backup mặc định của SQL Server (SQL Server service luôn có quyền ghi/đọc)
            try
            {
                using (var conn = new SqlConnection(GetMasterConnectionString(sqlBuilder)))
                {
                    conn.Open();
                    using (var cmd = new SqlCommand("SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS NVARCHAR(500))", conn))
                    {
                        var defaultPath = cmd.ExecuteScalar() as string;
                        if (!string.IsNullOrWhiteSpace(defaultPath) && Directory.Exists(defaultPath))
                        {
                            // Kiểm tra ASP.NET có quyền liệt kê/đọc thư mục này không
                            Directory.GetFiles(defaultPath, "*.bak");
                            return defaultPath;
                        }
                    }
                }
            }
            catch
            {
                // Fallback sang App_Data/Backups nếu không truy cập được thư mục mặc định
            }

            string appBackupDir = Server.MapPath("~/App_Data/Backups");
            if (!Directory.Exists(appBackupDir))
                Directory.CreateDirectory(appBackupDir);
            return appBackupDir;
        }

        private bool IsSafeBackupFileName(string fileName, string dbName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return false;
            if (Path.GetFileName(fileName) != fileName) return false;
            if (!fileName.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) return false;
            return fileName.StartsWith(dbName + "_", StringComparison.OrdinalIgnoreCase);
        }

        // GET: Admin/DatabaseBackup
        public ActionResult Index()
        {
            var sqlBuilder = GetSqlBuilder();
            string dbName = sqlBuilder.InitialCatalog;
            string backupDir = ResolveBackupDirectory(sqlBuilder);

            ViewBag.DatabaseName = dbName;
            ViewBag.ServerName = sqlBuilder.DataSource;
            ViewBag.BackupDirectory = backupDir;
            ViewBag.ProductCount = db.Products.Count();
            ViewBag.OrderCount = db.Orders.Count();
            ViewBag.UserCount = db.Users.Count();
            ViewBag.SupplierCount = db.Suppliers.Count();
            ViewBag.ImportReceiptCount = db.ImportReceipts.Count();

            var files = new List<BackupFileInfo>();
            if (Directory.Exists(backupDir))
            {
                files = Directory.GetFiles(backupDir, dbName + "_*.bak")
                    .Select(p => new FileInfo(p))
                    .OrderByDescending(f => f.LastWriteTime)
                    .Select(f => new BackupFileInfo
                    {
                        FileName = f.Name,
                        CreatedAt = f.LastWriteTime,
                        SizeBytes = f.Length
                    })
                    .ToList();
            }

            return View(files);
        }

        // POST: Admin/DatabaseBackup/CreateBackup
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult CreateBackup()
        {
            try
            {
                var sqlBuilder = GetSqlBuilder();
                string dbName = sqlBuilder.InitialCatalog;
                string backupDir = ResolveBackupDirectory(sqlBuilder);
                string fileName = $"{dbName}_{DateTime.Now:yyyyMMdd_HHmmss}.bak";
                string fullPath = Path.Combine(backupDir, fileName);

                using (var conn = new SqlConnection(GetMasterConnectionString(sqlBuilder)))
                {
                    conn.Open();
                    string sql = $"BACKUP DATABASE [{dbName}] TO DISK = @path WITH FORMAT, INIT, NAME = @name";
                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.CommandTimeout = 120;
                        cmd.Parameters.AddWithValue("@path", fullPath);
                        cmd.Parameters.AddWithValue("@name", $"Full Backup {dbName} - {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
                        cmd.ExecuteNonQuery();
                    }
                }

                TempData["Success"] = $"Đã sao lưu CSDL thành công ra file: {fileName}";
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Không thể sao lưu CSDL: " + ex.Message;
            }

            return RedirectToAction("Index");
        }

        // GET: Admin/DatabaseBackup/Download
        public ActionResult Download(string fileName)
        {
            var sqlBuilder = GetSqlBuilder();
            string dbName = sqlBuilder.InitialCatalog;
            if (!IsSafeBackupFileName(fileName, dbName))
            {
                TempData["Error"] = "Tên file sao lưu không hợp lệ.";
                return RedirectToAction("Index");
            }

            string fullPath = Path.Combine(ResolveBackupDirectory(sqlBuilder), fileName);
            if (!System.IO.File.Exists(fullPath))
            {
                TempData["Error"] = "Không tìm thấy file sao lưu.";
                return RedirectToAction("Index");
            }

            return File(fullPath, "application/octet-stream", fileName);
        }

        private void ExecuteRestore(SqlConnectionStringBuilder sqlBuilder, string fullPath)
        {
            string dbName = sqlBuilder.InitialCatalog;

            // Đóng mọi kết nối đang mở tới ClothingShopDB trước khi chuyển SINGLE_USER
            db.Dispose();
            SqlConnection.ClearAllPools();

            using (var conn = new SqlConnection(GetMasterConnectionString(sqlBuilder)))
            {
                conn.Open();
                try
                {
                    using (var cmdSingle = new SqlCommand($"ALTER DATABASE [{dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;", conn))
                    {
                        cmdSingle.CommandTimeout = 120;
                        cmdSingle.ExecuteNonQuery();
                    }

                    using (var cmdRestore = new SqlCommand($"RESTORE DATABASE [{dbName}] FROM DISK = @path WITH REPLACE;", conn))
                    {
                        cmdRestore.CommandTimeout = 180;
                        cmdRestore.Parameters.AddWithValue("@path", fullPath);
                        cmdRestore.ExecuteNonQuery();
                    }
                }
                finally
                {
                    using (var cmdMulti = new SqlCommand($"ALTER DATABASE [{dbName}] SET MULTI_USER;", conn))
                    {
                        cmdMulti.CommandTimeout = 120;
                        cmdMulti.ExecuteNonQuery();
                    }
                }
            }

            SqlConnection.ClearAllPools();
        }

        // POST: Admin/DatabaseBackup/Restore
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Restore(string fileName)
        {
            try
            {
                var sqlBuilder = GetSqlBuilder();
                string dbName = sqlBuilder.InitialCatalog;
                if (!IsSafeBackupFileName(fileName, dbName))
                {
                    TempData["Error"] = "Tên file sao lưu không hợp lệ.";
                    return RedirectToAction("Index");
                }

                string fullPath = Path.Combine(ResolveBackupDirectory(sqlBuilder), fileName);
                if (!System.IO.File.Exists(fullPath))
                {
                    TempData["Error"] = "File sao lưu không tồn tại.";
                    return RedirectToAction("Index");
                }

                ExecuteRestore(sqlBuilder, fullPath);
                TempData["Success"] = $"Đã phục hồi thành công CSDL [{dbName}] từ bản sao lưu {fileName}.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Lỗi khi phục hồi CSDL: " + ex.Message;
            }

            return RedirectToAction("Index");
        }

        // POST: Admin/DatabaseBackup/UploadAndRestore
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult UploadAndRestore(HttpPostedFileBase backupFile)
        {
            if (backupFile == null || backupFile.ContentLength == 0)
            {
                TempData["Error"] = "Vui lòng chọn file sao lưu (.bak) từ máy tính.";
                return RedirectToAction("Index");
            }

            string ext = Path.GetExtension(backupFile.FileName);
            if (!string.Equals(ext, ".bak", StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = "Chỉ chấp nhận tệp sao lưu SQL Server định dạng .bak.";
                return RedirectToAction("Index");
            }

            try
            {
                var sqlBuilder = GetSqlBuilder();
                string dbName = sqlBuilder.InitialCatalog;
                string backupDir = ResolveBackupDirectory(sqlBuilder);
                string savedName = $"{dbName}_upload_{DateTime.Now:yyyyMMdd_HHmmss}.bak";
                string fullPath = Path.Combine(backupDir, savedName);

                backupFile.SaveAs(fullPath);
                ExecuteRestore(sqlBuilder, fullPath);

                TempData["Success"] = $"Đã tải lên và phục hồi thành công CSDL [{dbName}] từ file {savedName}.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Lỗi khi tải lên & phục hồi CSDL: " + ex.Message;
            }

            return RedirectToAction("Index");
        }

        // POST: Admin/DatabaseBackup/Delete
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Delete(string fileName)
        {
            try
            {
                var sqlBuilder = GetSqlBuilder();
                string dbName = sqlBuilder.InitialCatalog;
                if (!IsSafeBackupFileName(fileName, dbName))
                {
                    TempData["Error"] = "Tên file sao lưu không hợp lệ.";
                    return RedirectToAction("Index");
                }

                string fullPath = Path.Combine(ResolveBackupDirectory(sqlBuilder), fileName);
                if (System.IO.File.Exists(fullPath))
                {
                    System.IO.File.Delete(fullPath);
                    TempData["Success"] = $"Đã xóa file sao lưu {fileName}.";
                }
                else
                {
                    TempData["Error"] = "Không tìm thấy file cần xóa.";
                }
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Không thể xóa file sao lưu: " + ex.Message;
            }

            return RedirectToAction("Index");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}
