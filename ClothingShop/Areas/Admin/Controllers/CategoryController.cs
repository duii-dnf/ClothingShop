using ClothingShop.Models;
using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Web.Mvc;

namespace ClothingShop.Areas.Admin.Controllers
{
    public class CategoryController : AdminBaseController
    {
        private readonly ClothingShopDBEntities db = new ClothingShopDBEntities();

        public ActionResult Index(string keyword, string level, string status, int page = 1)
        {
            const int targetPageSize = 10;
            if (page < 1) page = 1;

            var allCategories = db.Categories.ToList();
            ViewBag.TotalCountAll = allCategories.Count;
            ViewBag.RootCount = allCategories.Count(c => c.ParentId == null);
            ViewBag.ChildCount = allCategories.Count(c => c.ParentId != null);
            ViewBag.ActiveCount = allCategories.Count(c => c.IsActive);

            var query = db.Categories
                .Include(c => c.Category1)
                .Include("Categories1.Products")
                .Include(c => c.Products)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string term = keyword.Trim();
                query = query.Where(c => c.Name.Contains(term));
                ViewBag.Keyword = term;
            }

            if (level == "root")
                query = query.Where(c => c.ParentId == null);
            else if (level == "child")
                query = query.Where(c => c.ParentId != null);

            if (status == "active")
                query = query.Where(c => c.IsActive);
            else if (status == "hidden")
                query = query.Where(c => !c.IsActive);

            var orderedList = query
                .OrderBy(c => c.ParentId ?? c.CategoryId)
                .ThenBy(c => c.ParentId.HasValue)
                .ThenBy(c => c.CategoryId)
                .ToList();

            // Gom nhóm theo danh mục cha để không bao giờ tách con sang trang khác
            var groups = orderedList
                .GroupBy(c => c.ParentId ?? c.CategoryId)
                .Select(g => g.ToList())
                .ToList();

            var pages = new List<List<Category>>();
            var currentPageItems = new List<Category>();

            foreach (var grp in groups)
            {
                currentPageItems.AddRange(grp);

                // Chỉ ngắt trang sau khi đã nạp trọn nhóm và đạt ngưỡng >= 10 dòng
                if (currentPageItems.Count >= targetPageSize)
                {
                    pages.Add(currentPageItems);
                    currentPageItems = new List<Category>();
                }
            }

            if (currentPageItems.Any())
            {
                pages.Add(currentPageItems);
            }

            int totalCount = orderedList.Count;
            int totalPages = pages.Count > 0 ? pages.Count : 1;
            if (page > totalPages) page = totalPages;

            var pagedList = pages.Count > 0 ? pages[page - 1] : new List<Category>();

            // Tính chính xác số thứ tự hiển thị (VD: Trang 1 là 1-11, Trang 2 là 12-15)
            int skippedCount = 0;
            for (int i = 0; i < page - 1; i++)
            {
                skippedCount += pages[i].Count;
            }

            ViewBag.Level = level;
            ViewBag.Status = status;
            ViewBag.CurrentPage = page;
            ViewBag.TotalPages = totalPages;
            ViewBag.TotalCount = totalCount;
            ViewBag.FromItem = totalCount == 0 ? 0 : skippedCount + 1;
            ViewBag.ToItem = totalCount == 0 ? 0 : skippedCount + pagedList.Count;

            return View(pagedList);
        }

        public ActionResult Details(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);

            var category = db.Categories
                .Include(c => c.Category1)
                .Include(c => c.Categories1)
                .Include("Categories1.Products")
                .Include(c => c.Products)
                .FirstOrDefault(c => c.CategoryId == id);

            if (category == null) return HttpNotFound();
            return View(category);
        }

        public ActionResult Create()
        {
            ViewBag.ParentId = new SelectList(
                db.Categories.Where(c => c.ParentId == null && c.IsActive).OrderBy(c => c.CategoryId),
                "CategoryId", "Name");
            return View(new Category { IsActive = true });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create([Bind(Include = "CategoryId,Name,ParentId,IsActive")] Category category)
        {
            if (string.IsNullOrWhiteSpace(category.Name))
            {
                ModelState.AddModelError("Name", "Vui lòng nhập tên loại sản phẩm.");
            }
            else
            {
                string cleanName = category.Name.Trim();
                bool isDuplicate = db.Categories.Any(c =>
                    c.ParentId == category.ParentId &&
                    c.Name.ToLower() == cleanName.ToLower());

                if (isDuplicate)
                {
                    ModelState.AddModelError("Name", "Tên loại sản phẩm này đã tồn tại trong cùng cấp danh mục.");
                }
            }

            if (category.ParentId.HasValue)
            {
                var parent = db.Categories.Find(category.ParentId.Value);
                if (parent == null || parent.ParentId != null)
                {
                    ModelState.AddModelError("ParentId", "Danh mục cha không hợp lệ (hệ thống chỉ hỗ trợ tối đa 2 cấp).");
                }
                else if (!parent.IsActive && category.IsActive)
                {
                    ModelState.AddModelError("IsActive", "Không thể bật hiển thị danh mục con khi danh mục cha đang bị ẩn.");
                }
            }

            if (ModelState.IsValid)
            {
                category.Name = category.Name.Trim();
                db.Categories.Add(category);
                db.SaveChanges();
                TempData["Success"] = "Đã thêm loại sản phẩm mới.";
                return RedirectToAction("Index");
            }

            ViewBag.ParentId = new SelectList(
                db.Categories.Where(c => c.ParentId == null && c.IsActive).OrderBy(c => c.CategoryId),
                "CategoryId", "Name", category.ParentId);
            return View(category);
        }

        public ActionResult Edit(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);

            var category = db.Categories
                .Include(c => c.Categories1)
                .FirstOrDefault(c => c.CategoryId == id);

            if (category == null) return HttpNotFound();

            ViewBag.HasChildren = category.Categories1 != null && category.Categories1.Any();
            ViewBag.ParentId = new SelectList(
                db.Categories.Where(c => c.ParentId == null && c.CategoryId != category.CategoryId).OrderBy(c => c.CategoryId),
                "CategoryId", "Name", category.ParentId);

            return View(category);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit([Bind(Include = "CategoryId,Name,ParentId,IsActive")] Category category)
        {
            var existing = db.Categories
                .Include(c => c.Categories1)
                .FirstOrDefault(c => c.CategoryId == category.CategoryId);

            if (existing == null) return HttpNotFound();

            bool hasChildren = existing.Categories1 != null && existing.Categories1.Any();

            if (string.IsNullOrWhiteSpace(category.Name))
            {
                ModelState.AddModelError("Name", "Vui lòng nhập tên loại sản phẩm.");
            }
            else
            {
                string cleanName = category.Name.Trim();
                bool isDuplicate = db.Categories.Any(c =>
                    c.CategoryId != category.CategoryId &&
                    c.ParentId == category.ParentId &&
                    c.Name.ToLower() == cleanName.ToLower());

                if (isDuplicate)
                {
                    ModelState.AddModelError("Name", "Tên loại sản phẩm này đã tồn tại trong cùng cấp danh mục.");
                }
            }

            if (category.ParentId == category.CategoryId)
            {
                ModelState.AddModelError("ParentId", "Danh mục cha không được trùng với chính nó.");
            }
            else if (hasChildren && category.ParentId.HasValue)
            {
                ModelState.AddModelError("ParentId", "Loại này đang có danh mục con nên phải giữ là danh mục gốc.");
            }
            else if (category.ParentId.HasValue)
            {
                var parent = db.Categories.Find(category.ParentId.Value);
                if (parent == null || parent.ParentId != null)
                {
                    ModelState.AddModelError("ParentId", "Danh mục cha không hợp lệ (chỉ hỗ trợ tối đa 2 cấp).");
                }
                else if (!parent.IsActive && category.IsActive)
                {
                    ModelState.AddModelError("IsActive", $"Danh mục cha \"{parent.Name}\" đang ẩn, hãy bật hiển thị danh mục cha trước.");
                }
            }

            if (ModelState.IsValid)
            {
                existing.Name = category.Name.Trim();
                existing.ParentId = category.ParentId;
                existing.IsActive = category.IsActive;

                // Nếu ẩn danh mục cha -> tự động ẩn toàn bộ danh mục con trực thuộc
                if (!existing.IsActive && hasChildren)
                {
                    foreach (var child in existing.Categories1)
                    {
                        child.IsActive = false;
                    }
                }

                db.SaveChanges();
                TempData["Success"] = "Đã cập nhật loại sản phẩm.";
                return RedirectToAction("Index");
            }

            ViewBag.HasChildren = hasChildren;
            ViewBag.ParentId = new SelectList(
                db.Categories.Where(c => c.ParentId == null && c.CategoryId != category.CategoryId).OrderBy(c => c.CategoryId),
                "CategoryId", "Name", category.ParentId);

            return View(category);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ToggleStatus(int id)
        {
            var category = db.Categories
                .Include(c => c.Category1)
                .Include(c => c.Categories1)
                .FirstOrDefault(c => c.CategoryId == id);

            if (category == null) return HttpNotFound();

            // Chặn bật danh mục con nếu danh mục cha đang ẩn
            if (!category.IsActive && category.Category1 != null && !category.Category1.IsActive)
            {
                TempData["Error"] = $"Không thể bật hiển thị \"{category.Name}\" vì danh mục cha \"{category.Category1.Name}\" đang bị ẩn.";
                return RedirectToAction("Index");
            }

            category.IsActive = !category.IsActive;

            // Ẩn danh mục cha -> tự động ẩn luôn các danh mục con
            if (!category.IsActive && category.Categories1 != null && category.Categories1.Any())
            {
                foreach (var child in category.Categories1)
                {
                    child.IsActive = false;
                }
                db.SaveChanges();
                TempData["Success"] = $"Đã ẩn danh mục \"{category.Name}\" cùng {category.Categories1.Count} danh mục con trực thuộc.";
                return RedirectToAction("Index");
            }

            db.SaveChanges();
            TempData["Success"] = category.IsActive
                ? $"Đã bật hiển thị loại \"{category.Name}\"."
                : $"Đã ẩn loại \"{category.Name}\" khỏi cửa hàng.";

            return RedirectToAction("Index");
        }

        public ActionResult Delete(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);

            var category = db.Categories
                .Include(c => c.Category1)
                .Include(c => c.Categories1)
                .Include(c => c.Products)
                .FirstOrDefault(c => c.CategoryId == id);

            if (category == null) return HttpNotFound();
            return View(category);
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public ActionResult DeleteConfirmed(int id)
        {
            var category = db.Categories
                .Include(c => c.Categories1)
                .Include(c => c.Products)
                .FirstOrDefault(c => c.CategoryId == id);

            if (category == null) return HttpNotFound();

            if (category.Categories1.Any())
            {
                TempData["Error"] = "Không thể xóa vì loại này đang có danh mục con.";
                return RedirectToAction("Index");
            }

            if (category.Products.Any())
            {
                TempData["Error"] = "Không thể xóa vì đang có sản phẩm thuộc loại này.";
                return RedirectToAction("Index");
            }

            db.Categories.Remove(category);
            db.SaveChanges();
            TempData["Success"] = "Đã xóa loại sản phẩm.";
            return RedirectToAction("Index");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}