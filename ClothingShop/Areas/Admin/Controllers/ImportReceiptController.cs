using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Web.Mvc;
using ClothingShop.Filters;
using ClothingShop.Models;
using ClothingShop.Services;

namespace ClothingShop.Areas.Admin.Controllers
{
    public class ImportReceiptController : AdminBaseController
    {
        private readonly ClothingShopDBEntities db = new ClothingShopDBEntities();

        // GET: Admin/ImportReceipt (Admin & Staff đều xem được)
        public ActionResult Index(string status, string keyword, int page = 1)
        {
            const int pageSize = 10;
            if (page < 1) page = 1;

            var all = db.ImportReceipts.ToList();
            ViewBag.PendingCount = all.Count(r => r.Status == ImportReceiptStatus.Pending);
            ViewBag.ApprovedCount = all.Count(r => r.Status == ImportReceiptStatus.Approved);
            ViewBag.RejectedCount = all.Count(r => r.Status == ImportReceiptStatus.Rejected);
            ViewBag.TotalUnpaidDebt = all
                .Where(r => r.Status == ImportReceiptStatus.Approved)
                .Sum(r => r.TotalAmount - r.PaidAmount);

            var query = db.ImportReceipts
                .Include(r => r.Supplier)
                .Include(r => r.CreatedByUser)
                .Include(r => r.ApprovedByUser)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(status))
                query = query.Where(r => r.Status == status);

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string kw = keyword.Trim();
                query = query.Where(r => r.ReceiptCode.Contains(kw) || r.SupplierName.Contains(kw));
                ViewBag.Keyword = kw;
            }

            int totalCount = query.Count();
            int totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
            if (totalPages < 1) totalPages = 1;
            if (page > totalPages) page = totalPages;

            ViewBag.Status = status;
            ViewBag.CurrentPage = page;
            ViewBag.TotalPages = totalPages;
            ViewBag.TotalCount = totalCount;

            return View(query.OrderByDescending(r => r.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList());
        }

        // GET: Admin/ImportReceipt/Details/5
        public ActionResult Details(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);

            var receipt = db.ImportReceipts
                .Include(r => r.Supplier)
                .Include(r => r.CreatedByUser)
                .Include(r => r.ApprovedByUser)
                .Include("ImportReceiptDetails.Product")
                .Include("ImportReceiptDetails.ProductVariant.ProductSize")
                .Include("ImportReceiptDetails.ProductVariant.ProductColor")
                .FirstOrDefault(r => r.ReceiptId == id);

            if (receipt == null) return HttpNotFound();
            return View(receipt);
        }

        // GET: Admin/ImportReceipt/Create (Admin & Staff đều lập được phiếu nhập)
        public ActionResult Create()
        {
            PopulateCreateViewBag();
            return View();
        }

        // POST: Admin/ImportReceipt/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create(int? supplierId, string note, int[] variantIds, int[] quantities, decimal[] unitCosts)
        {
            var currentUser = SessionHelper.GetCurrentUser(Session);
            if (currentUser == null)
                return RedirectToAction("Login", "Account", new { area = "" });

            Supplier supplier = null;
            if (!supplierId.HasValue || supplierId.Value <= 0)
            {
                ModelState.AddModelError("", "Vui lòng chọn nhà cung cấp.");
            }
            else
            {
                supplier = db.Suppliers.Find(supplierId.Value);
                if (supplier == null)
                    ModelState.AddModelError("", "Nhà cung cấp không tồn tại.");
                else if (!supplier.IsActive)
                    ModelState.AddModelError("", $"Nhà cung cấp \"{supplier.Name}\" đã ngừng hợp tác, không thể lập phiếu nhập mới.");
            }

            var details = new List<ImportReceiptDetail>();
            var seenVariants = new HashSet<int>();

            if (variantIds == null || quantities == null || unitCosts == null || variantIds.Length == 0)
            {
                ModelState.AddModelError("", "Phiếu nhập phải có ít nhất 1 dòng sản phẩm.");
            }
            else
            {
                int count = Math.Min(variantIds.Length, Math.Min(quantities.Length, unitCosts.Length));
                for (int i = 0; i < count; i++)
                {
                    int vId = variantIds[i];
                    int qty = quantities[i];
                    decimal cost = unitCosts[i];

                    if (vId <= 0) continue;

                    if (!seenVariants.Add(vId))
                    {
                        ModelState.AddModelError("", "Có sản phẩm / biến thể bị trùng lặp trong phiếu nhập. Vui lòng gộp thành 1 dòng.");
                        break;
                    }

                    if (qty <= 0)
                    {
                        ModelState.AddModelError("", "Số lượng nhập của từng dòng phải lớn hơn 0.");
                        break;
                    }

                    if (cost < 0)
                    {
                        ModelState.AddModelError("", "Đơn giá nhập không được âm.");
                        break;
                    }

                    var variant = db.ProductVariants.Include(v => v.Product).FirstOrDefault(v => v.VariantId == vId);
                    if (variant == null || !variant.IsActive || variant.Product == null || !variant.Product.IsActive)
                    {
                        ModelState.AddModelError("", "Biến thể hoặc sản phẩm đã ngừng kinh doanh, không thể lập phiếu nhập.");
                        break;
                    }

                    details.Add(new ImportReceiptDetail
                    {
                        ProductId = variant.ProductId,
                        VariantId = variant.VariantId,
                        Quantity = qty,
                        UnitCost = cost,
                        LineTotal = qty * cost
                    });
                }

                if (ModelState.IsValid && !details.Any())
                    ModelState.AddModelError("", "Vui lòng chọn ít nhất 1 sản phẩm hợp lệ để nhập kho.");
            }

            if (!ModelState.IsValid)
            {
                PopulateCreateViewBag(supplierId);
                ViewBag.Note = note;
                return View();
            }

            using (var tx = db.Database.BeginTransaction())
            {
                try
                {
                    string prefix = "PN-" + DateTime.Now.ToString("yyyyMMdd") + "-";
                    int todayCount = db.ImportReceipts.Count(r => r.ReceiptCode.StartsWith(prefix));
                    string receiptCode = prefix + (todayCount + 1).ToString("000");
                    while (db.ImportReceipts.Any(r => r.ReceiptCode == receiptCode))
                    {
                        todayCount++;
                        receiptCode = prefix + (todayCount + 1).ToString("000");
                    }

                    var receipt = new ImportReceipt
                    {
                        ReceiptCode = receiptCode,
                        SupplierId = supplier.SupplierId,
                        SupplierName = supplier.Name,
                        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                        Status = ImportReceiptStatus.Pending,
                        TotalAmount = details.Sum(d => d.LineTotal),
                        PaidAmount = 0m,
                        PayableStatus = PayableStatuses.Unpaid,
                        CreatedByUserId = currentUser.UserId,
                        CreatedAt = DateTime.Now
                    };

                    db.ImportReceipts.Add(receipt);
                    db.SaveChanges();

                    foreach (var d in details)
                    {
                        d.ReceiptId = receipt.ReceiptId;
                        db.ImportReceiptDetails.Add(d);
                    }
                    db.SaveChanges();
                    tx.Commit();

                    TempData["Success"] = $"Đã lập phiếu nhập kho {receipt.ReceiptCode} thành công! Phiếu đang chờ Quản trị viên (Admin) duyệt.";
                    return RedirectToAction("Details", new { id = receipt.ReceiptId });
                }
                catch (Exception ex)
                {
                    tx.Rollback();
                    ModelState.AddModelError("", "Lỗi khi lưu phiếu nhập: " + ex.Message);
                    PopulateCreateViewBag(supplierId);
                    ViewBag.Note = note;
                    return View();
                }
            }
        }

        // POST: Admin/ImportReceipt/Approve/5 (Chỉ Admin duyệt & cộng tồn kho)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AdminAuthorize(Roles = AppRoles.Admin)]
        public ActionResult Approve(int id)
        {
            var admin = SessionHelper.GetCurrentUser(Session);
            using (var tx = db.Database.BeginTransaction())
            {
                try
                {
                    var receipt = db.ImportReceipts
                        .Include(r => r.ImportReceiptDetails)
                        .FirstOrDefault(r => r.ReceiptId == id);

                    if (receipt == null) return HttpNotFound();

                    if (receipt.Status != ImportReceiptStatus.Pending)
                    {
                        TempData["Error"] = $"Phiếu nhập {receipt.ReceiptCode} đã được xử lý ({receipt.Status}), không thể duyệt lại.";
                        return RedirectToAction("Details", new { id });
                    }

                    var affectedProductIds = new HashSet<int>();

                    foreach (var d in receipt.ImportReceiptDetails)
                    {
                        if (d.VariantId.HasValue)
                        {
                            var variant = db.ProductVariants.Find(d.VariantId.Value);
                            if (variant != null)
                            {
                                variant.Stock += d.Quantity;
                                db.InventoryLogs.Add(new InventoryLog
                                {
                                    ProductId = d.ProductId,
                                    VariantId = variant.VariantId,
                                    ChangeType = "ImportApproved",
                                    QuantityChange = d.Quantity,
                                    StockAfter = variant.Stock,
                                    ReferenceType = "ImportReceipt",
                                    ReferenceId = receipt.ReceiptId,
                                    Note = $"Duyệt phiếu nhập {receipt.ReceiptCode} (NCC: {receipt.SupplierName})",
                                    CreatedAt = DateTime.Now,
                                    CreatedBy = admin != null ? admin.Email : "Admin"
                                });
                            }
                            affectedProductIds.Add(d.ProductId);
                        }
                        else
                        {
                            var prod = db.Products.Find(d.ProductId);
                            if (prod != null)
                            {
                                prod.Stock += d.Quantity;
                                db.InventoryLogs.Add(new InventoryLog
                                {
                                    ProductId = d.ProductId,
                                    VariantId = null,
                                    ChangeType = "ImportApproved",
                                    QuantityChange = d.Quantity,
                                    StockAfter = prod.Stock,
                                    ReferenceType = "ImportReceipt",
                                    ReferenceId = receipt.ReceiptId,
                                    Note = $"Duyệt phiếu nhập {receipt.ReceiptCode} (NCC: {receipt.SupplierName})",
                                    CreatedAt = DateTime.Now,
                                    CreatedBy = admin != null ? admin.Email : "Admin"
                                });
                            }
                        }
                    }

                    db.SaveChanges();

                    // Đồng bộ lại tổng tồn kho của các sản phẩm bị ảnh hưởng theo biến thể đang hoạt động
                    foreach (var pid in affectedProductIds)
                    {
                        var prod = db.Products.Find(pid);
                        if (prod != null)
                        {
                            prod.Stock = db.ProductVariants
                                .Where(v => v.ProductId == pid && v.IsActive)
                                .Sum(v => (int?)v.Stock) ?? 0;
                        }
                    }

                    receipt.Status = ImportReceiptStatus.Approved;
                    receipt.ApprovedByUserId = admin != null ? (int?)admin.UserId : null;
                    receipt.ApprovedAt = DateTime.Now;
                    receipt.RejectReason = null;

                    db.SaveChanges();
                    tx.Commit();

                    TempData["Success"] = $"Đã duyệt phiếu nhập {receipt.ReceiptCode}, cộng tồn kho và ghi lịch sử kho thành công!";
                }
                catch (Exception ex)
                {
                    tx.Rollback();
                    TempData["Error"] = "Không thể duyệt phiếu nhập: " + ex.Message;
                }
            }

            return RedirectToAction("Details", new { id });
        }

        // POST: Admin/ImportReceipt/Reject/5 (Chỉ Admin từ chối)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AdminAuthorize(Roles = AppRoles.Admin)]
        public ActionResult Reject(int id, string rejectReason)
        {
            if (string.IsNullOrWhiteSpace(rejectReason))
            {
                TempData["Error"] = "Vui lòng nhập lý do từ chối phiếu nhập.";
                return RedirectToAction("Details", new { id });
            }

            var receipt = db.ImportReceipts.Find(id);
            if (receipt == null) return HttpNotFound();

            if (receipt.Status != ImportReceiptStatus.Pending)
            {
                TempData["Error"] = $"Phiếu nhập {receipt.ReceiptCode} đã được xử lý ({receipt.Status}).";
                return RedirectToAction("Details", new { id });
            }

            var admin = SessionHelper.GetCurrentUser(Session);
            string cleanReason = rejectReason.Trim();
            receipt.Status = ImportReceiptStatus.Rejected;
            receipt.ApprovedByUserId = admin != null ? (int?)admin.UserId : null;
            receipt.ApprovedAt = DateTime.Now;
            receipt.RejectReason = cleanReason.Length > 500 ? cleanReason.Substring(0, 500) : cleanReason;

            db.SaveChanges();
            TempData["Success"] = $"Đã từ chối phiếu nhập {receipt.ReceiptCode}.";
            return RedirectToAction("Details", new { id });
        }

        // POST: Admin/ImportReceipt/RecordPayment/5 (Chỉ Admin thanh toán công nợ NCC)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AdminAuthorize(Roles = AppRoles.Admin)]
        public ActionResult RecordPayment(int id, decimal amount)
        {
            if (amount <= 0)
            {
                TempData["Error"] = "Số tiền thanh toán công nợ phải lớn hơn 0.";
                return RedirectToAction("Details", new { id });
            }

            var receipt = db.ImportReceipts.Find(id);
            if (receipt == null) return HttpNotFound();

            if (receipt.Status != ImportReceiptStatus.Approved)
            {
                TempData["Error"] = "Chỉ được thanh toán công nợ cho phiếu nhập đã duyệt.";
                return RedirectToAction("Details", new { id });
            }

            decimal nextPaid = receipt.PaidAmount + amount;
            if (nextPaid > receipt.TotalAmount)
            {
                decimal remain = receipt.TotalAmount - receipt.PaidAmount;
                TempData["Error"] = $"Số tiền thanh toán vượt quá công nợ còn lại ({PriceFormatter.Vnd(remain)}).";
                return RedirectToAction("Details", new { id });
            }

            receipt.PaidAmount = nextPaid;
            receipt.PayableStatus = nextPaid >= receipt.TotalAmount ? PayableStatuses.Paid : PayableStatuses.Partial;
            db.SaveChanges();

            TempData["Success"] = $"Đã ghi nhận thanh toán {PriceFormatter.Vnd(amount)} cho phiếu nhập {receipt.ReceiptCode}.";
            return RedirectToAction("Details", new { id });
        }

        private void PopulateCreateViewBag(int? selectedSupplierId = null)
        {
            ViewBag.Suppliers = new SelectList(
                db.Suppliers.Where(s => s.IsActive).OrderBy(s => s.Name).ToList(),
                "SupplierId", "Name", selectedSupplierId);

            ViewBag.Variants = db.ProductVariants
                .Include(v => v.Product)
                .Include(v => v.ProductSize)
                .Include(v => v.ProductColor)
                .Where(v => v.IsActive && v.Product.IsActive)
                .OrderBy(v => v.Product.Name)
                .ThenBy(v => v.SKU)
                .ToList();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}
