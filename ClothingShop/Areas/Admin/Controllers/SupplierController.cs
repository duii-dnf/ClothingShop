using System;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Web.Mvc;
using ClothingShop.Filters;
using ClothingShop.Models;

namespace ClothingShop.Areas.Admin.Controllers
{
    public class SupplierController : AdminBaseController
    {
        private readonly ClothingShopDBEntities db = new ClothingShopDBEntities();

        // GET: Admin/Supplier (Admin & Staff đều xem được)
        public ActionResult Index(string keyword, string status, int page = 1)
        {
            const int pageSize = 10;
            if (page < 1) page = 1;

            var all = db.Suppliers.ToList();
            ViewBag.TotalCountAll = all.Count;
            ViewBag.ActiveCount = all.Count(s => s.IsActive);
            ViewBag.InactiveCount = all.Count(s => !s.IsActive);

            var query = db.Suppliers.Include(s => s.ImportReceipts).AsQueryable();

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string kw = keyword.Trim();
                query = query.Where(s => s.Name.Contains(kw)
                                      || (s.ContactName != null && s.ContactName.Contains(kw))
                                      || (s.Phone != null && s.Phone.Contains(kw)));
                ViewBag.Keyword = kw;
            }

            if (status == "active")
                query = query.Where(s => s.IsActive);
            else if (status == "inactive")
                query = query.Where(s => !s.IsActive);

            int totalCount = query.Count();
            int totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
            if (totalPages < 1) totalPages = 1;
            if (page > totalPages) page = totalPages;

            ViewBag.Status = status;
            ViewBag.CurrentPage = page;
            ViewBag.TotalPages = totalPages;
            ViewBag.TotalCount = totalCount;
            ViewBag.PageSize = pageSize;

            var pagedSuppliers = query
                .OrderByDescending(s => s.IsActive)
                .ThenByDescending(s => s.SupplierId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            return View(pagedSuppliers);
        }

        // GET: Admin/Supplier/Details/5
        public ActionResult Details(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);

            var supplier = db.Suppliers
                .Include(s => s.ImportReceipts)
                .FirstOrDefault(s => s.SupplierId == id);
            if (supplier == null) return HttpNotFound();

            var receipts = supplier.ImportReceipts ?? new System.Collections.Generic.List<ImportReceipt>();
            var approvedReceipts = receipts.Where(r => r.Status == ImportReceiptStatus.Approved).ToList();

            ViewBag.TotalReceiptsCount = receipts.Count;
            ViewBag.ApprovedReceiptsCount = approvedReceipts.Count;
            ViewBag.TotalImportValue = approvedReceipts.Sum(r => r.TotalAmount);

            return View(supplier);
        }

        // GET: Admin/Supplier/Create (Chỉ Admin)
        [AdminAuthorize(Roles = AppRoles.Admin)]
        public ActionResult Create()
        {
            return View(new Supplier { IsActive = true });
        }

        // POST: Admin/Supplier/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AdminAuthorize(Roles = AppRoles.Admin)]
        public ActionResult Create(Supplier model)
        {
            ValidateSupplier(model, isEdit: false);

            if (ModelState.IsValid)
            {
                model.Name = model.Name.Trim();
                model.TaxCode = string.IsNullOrWhiteSpace(model.TaxCode) ? null : model.TaxCode.Trim();
                model.ContactName = string.IsNullOrWhiteSpace(model.ContactName) ? null : model.ContactName.Trim();
                model.Phone = string.IsNullOrWhiteSpace(model.Phone) ? null : model.Phone.Trim();
                model.Email = string.IsNullOrWhiteSpace(model.Email) ? null : model.Email.Trim();
                model.Address = string.IsNullOrWhiteSpace(model.Address) ? null : model.Address.Trim();
                model.CreatedAt = DateTime.Now;

                db.Suppliers.Add(model);
                db.SaveChanges();

                TempData["Success"] = $"Đã thêm nhà cung cấp \"{model.Name}\".";
                return RedirectToAction("Index");
            }

            return View(model);
        }

        // GET: Admin/Supplier/Edit/5 (Chỉ Admin)
        [AdminAuthorize(Roles = AppRoles.Admin)]
        public ActionResult Edit(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            var supplier = db.Suppliers.Find(id);
            if (supplier == null) return HttpNotFound();
            return View(supplier);
        }

        // POST: Admin/Supplier/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AdminAuthorize(Roles = AppRoles.Admin)]
        public ActionResult Edit(Supplier model)
        {
            ValidateSupplier(model, isEdit: true);

            if (ModelState.IsValid)
            {
                var existing = db.Suppliers.Find(model.SupplierId);
                if (existing == null) return HttpNotFound();

                existing.Name = model.Name.Trim();
                existing.TaxCode = string.IsNullOrWhiteSpace(model.TaxCode) ? null : model.TaxCode.Trim();
                existing.ContactName = string.IsNullOrWhiteSpace(model.ContactName) ? null : model.ContactName.Trim();
                existing.Phone = string.IsNullOrWhiteSpace(model.Phone) ? null : model.Phone.Trim();
                existing.Email = string.IsNullOrWhiteSpace(model.Email) ? null : model.Email.Trim();
                existing.Address = string.IsNullOrWhiteSpace(model.Address) ? null : model.Address.Trim();
                existing.IsActive = model.IsActive;

                db.SaveChanges();
                TempData["Success"] = $"Đã cập nhật nhà cung cấp \"{existing.Name}\".";
                return RedirectToAction("Index");
            }

            return View(model);
        }

        // POST: Admin/Supplier/ToggleActive/5 (Chỉ Admin)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AdminAuthorize(Roles = AppRoles.Admin)]
        public ActionResult ToggleActive(int id)
        {
            var supplier = db.Suppliers.Find(id);
            if (supplier == null) return HttpNotFound();

            supplier.IsActive = !supplier.IsActive;
            db.SaveChanges();

            TempData["Success"] = supplier.IsActive
                ? $"Đã khôi phục hợp tác với nhà cung cấp \"{supplier.Name}\"."
                : $"Đã ngừng hợp tác với nhà cung cấp \"{supplier.Name}\".";

            return RedirectToAction("Index");
        }

        // POST: Admin/Supplier/Delete/5 (Chỉ Admin - chỉ cho xóa hồ sơ tạo nhầm chưa có chứng từ)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AdminAuthorize(Roles = AppRoles.Admin)]
        public ActionResult Delete(int id)
        {
            var supplier = db.Suppliers.Find(id);
            if (supplier == null) return HttpNotFound();

            if (db.ImportReceipts.Any(r => r.SupplierId == id))
            {
                TempData["Error"] = $"Không thể xóa nhà cung cấp \"{supplier.Name}\" vì đã phát sinh phiếu nhập kho. Hãy chuyển sang 'Ngừng hợp tác' để giữ nguyên lịch sử chứng từ.";
                return RedirectToAction("Index");
            }

            db.Suppliers.Remove(supplier);
            db.SaveChanges();
            TempData["Success"] = $"Đã xóa hồ sơ nhà cung cấp \"{supplier.Name}\" (chưa phát sinh giao dịch).";
            return RedirectToAction("Index");
        }

        private void ValidateSupplier(Supplier model, bool isEdit)
        {
            if (string.IsNullOrWhiteSpace(model.Name))
            {
                ModelState.AddModelError("Name", "Vui lòng nhập tên nhà cung cấp.");
            }
            else
            {
                string cleanName = model.Name.Trim().ToLower();
                bool dup = isEdit
                    ? db.Suppliers.Any(s => s.SupplierId != model.SupplierId && s.Name.ToLower() == cleanName)
                    : db.Suppliers.Any(s => s.Name.ToLower() == cleanName);
                if (dup)
                    ModelState.AddModelError("Name", "Tên nhà cung cấp này đã tồn tại.");
            }

            if (!string.IsNullOrWhiteSpace(model.Phone))
            {
                string cleanPhone = model.Phone.Trim();
                if (!Regex.IsMatch(cleanPhone, @"^0\d{9}$"))
                    ModelState.AddModelError("Phone", "Số điện thoại phải gồm đúng 10 chữ số và bắt đầu bằng số 0.");
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}
