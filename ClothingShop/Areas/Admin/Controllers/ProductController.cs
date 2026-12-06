using System;
using System.Data.Entity;
using System.IO;
using System.Linq;
using System.Net;
using System.Web;
using System.Web.Mvc;
using ClothingShop.Models;
using ClothingShop.Services;

namespace ClothingShop.Areas.Admin.Controllers
{
    public class ProductController : AdminBaseController
    {
        private ClothingShopDBEntities db = new ClothingShopDBEntities();

        // GET: Admin/Product
        public ActionResult Index(string keyword, int? categoryId, int page = 1)
        {
            const int pageSize = 10;
            if (page < 1) page = 1;

            var products = db.Products
                .Include(p => p.Category)
                .Include(p => p.ProductVariants)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(keyword))
                products = products.Where(p => p.Name.Contains(keyword.Trim()));

            // Lọc được cả danh mục cấp 1 (gồm tất cả danh mục con) lẫn danh mục cấp 2
            if (categoryId.HasValue)
            {
                var catIds = db.Categories
                    .Where(c => c.CategoryId == categoryId.Value || c.ParentId == categoryId.Value)
                    .Select(c => c.CategoryId)
                    .ToList();

                products = products.Where(p => catIds.Contains(p.CategoryId));
            }

            int totalCount = products.Count();
            int totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
            if (totalPages < 1) totalPages = 1;
            if (page > totalPages) page = totalPages;

            var pagedList = products
                .OrderByDescending(p => p.ProductId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            // Sắp xếp dropdown theo cây 2 cấp (Cha -> Con) để dễ phân biệt khi lọc
            var allCats = db.Categories.OrderBy(c => c.CategoryId).ToList();
            var categoryItems = new System.Collections.Generic.List<SelectListItem>();
            foreach (var root in allCats.Where(c => c.ParentId == null))
            {
                categoryItems.Add(new SelectListItem
                {
                    Value = root.CategoryId.ToString(),
                    Text = root.Name,
                    Selected = categoryId.HasValue && categoryId.Value == root.CategoryId
                });

                foreach (var child in allCats.Where(c => c.ParentId == root.CategoryId))
                {
                    categoryItems.Add(new SelectListItem
                    {
                        Value = child.CategoryId.ToString(),
                        Text = "- " + child.Name,
                        Selected = categoryId.HasValue && categoryId.Value == child.CategoryId
                    });
                }
            }

            ViewBag.CategoryId = categoryItems;
            ViewBag.SelectedCategoryId = categoryId;
            ViewBag.Keyword = keyword;
            ViewBag.CurrentPage = page;
            ViewBag.TotalPages = totalPages;
            ViewBag.TotalCount = totalCount;
            ViewBag.PageSize = pageSize;

            return View(pagedList);
        }

        // GET: Admin/Product/Details/5
        public ActionResult Details(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            var product = db.Products
                .Include(p => p.Category)
                .Include("ProductVariants.ProductSize")
                .Include("ProductVariants.ProductColor")
                .Include("ProductStyles")
                .FirstOrDefault(p => p.ProductId == id);
            if (product == null) return HttpNotFound();
            return View(product);
        }

        // GET: Admin/Product/Create
        public ActionResult Create()
        {
            ViewBag.CategoryId = new SelectList(db.Categories.OrderBy(c => c.Name), "CategoryId", "Name");
            return View(new Product { Gender = "Unisex", IsActive = true, Stock = 0 });
        }

        // POST: Admin/Product/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create(Product product, HttpPostedFileBase fileUpload)
        {
            if (string.IsNullOrWhiteSpace(product.Name))
                ModelState.AddModelError("Name", "Vui lòng nhập tên sản phẩm.");

            if (product.Price <= 0)
                ModelState.AddModelError("Price", "Giá sản phẩm phải lớn hơn 0.");

            if (product.CostPrice < 0)
                ModelState.AddModelError("CostPrice", "Giá vốn không được âm.");
            if (product.CostPrice > product.Price)
                ModelState.AddModelError("CostPrice", "Giá vốn không nên lớn hơn giá niêm yết.");

            // Không nhập cứng giá khuyến mãi ở bảng sản phẩm — sẽ chạy theo Chiến dịch khuyến mãi
            product.DiscountPrice = null;

            if (product.Stock < 0)
                ModelState.AddModelError("Stock", "Số lượng tồn kho không được âm.");

            if (ModelState.IsValid)
            {
                if (fileUpload != null && fileUpload.ContentLength > 0)
                {
                    string fileName = Path.GetFileName(fileUpload.FileName);
                    string folder = Server.MapPath("~/Content/images/products");
                    if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                    fileUpload.SaveAs(Path.Combine(folder, fileName));
                    product.ImageUrl = fileName;
                }
                else if (!string.IsNullOrWhiteSpace(product.ImageUrl))
                {
                    product.ImageUrl = product.ImageUrl.Trim();
                }
                else
                {
                    product.ImageUrl = "default.jpg";
                }

                product.CreatedAt = DateTime.Now;
                product.Stock = 0;
                db.Products.Add(product);
                db.SaveChanges();

                var defaultSize = db.ProductSizes.FirstOrDefault(s => s.Code == "Freesize") ?? db.ProductSizes.FirstOrDefault();
                var defaultColor = db.ProductColors.FirstOrDefault(c => c.Code == "BLACK") ?? db.ProductColors.FirstOrDefault();
                var initialVariant = new ProductVariant
                {
                    ProductId = product.ProductId,
                    SizeId = defaultSize != null ? (int?)defaultSize.SizeId : null,
                    ColorId = defaultColor != null ? (int?)defaultColor.ColorId : null,
                    SKU = $"SP{product.ProductId:000}-DEF",
                    Stock = product.Stock,
                    IsActive = true,
                    CreatedAt = DateTime.Now
                };
                db.ProductVariants.Add(initialVariant);
                db.SaveChanges();

                var staff = SessionHelper.GetCurrentUser(Session);

                TempData["Success"] = "Thêm sản phẩm thành công. Hãy cấu hình biến thể và lập Phiếu nhập kho để nhập hàng.";
                return RedirectToAction("Variants", new { id = product.ProductId });
            }

            ViewBag.CategoryId = new SelectList(db.Categories.OrderBy(c => c.Name), "CategoryId", "Name", product.CategoryId);
            return View(product);
        }

        // GET: Admin/Product/Edit/5
        public ActionResult Edit(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            var product = db.Products.Find(id);
            if (product == null) return HttpNotFound();

            ViewBag.CategoryId = new SelectList(db.Categories.OrderBy(c => c.Name), "CategoryId", "Name", product.CategoryId);
            return View(product);
        }

        // POST: Admin/Product/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit(Product product, HttpPostedFileBase fileUpload)
        {
            if (string.IsNullOrWhiteSpace(product.Name))
                ModelState.AddModelError("Name", "Vui lòng nhập tên sản phẩm.");

            if (product.Price <= 0)
                ModelState.AddModelError("Price", "Giá sản phẩm phải lớn hơn 0.");

            if (product.CostPrice < 0)
                ModelState.AddModelError("CostPrice", "Giá vốn không được âm.");
            if (product.CostPrice > product.Price)
                ModelState.AddModelError("CostPrice", "Giá vốn không nên lớn hơn giá niêm yết.");

            // Không nhập cứng giá khuyến mãi ở bảng sản phẩm — sẽ chạy theo Chiến dịch khuyến mãi
            product.DiscountPrice = null;

            if (product.Stock < 0)
                ModelState.AddModelError("Stock", "Số lượng tồn kho không được âm.");

            if (ModelState.IsValid)
            {
                var existing = db.Products.Find(product.ProductId);
                if (existing == null) return HttpNotFound();

                if (fileUpload != null && fileUpload.ContentLength > 0)
                {
                    string fileName = Path.GetFileName(fileUpload.FileName);
                    string folder = Server.MapPath("~/Content/images/products");
                    if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                    fileUpload.SaveAs(Path.Combine(folder, fileName));
                    existing.ImageUrl = fileName;
                }
                else if (!string.IsNullOrWhiteSpace(product.ImageUrl))
                {
                    existing.ImageUrl = product.ImageUrl.Trim();
                }

                existing.Name = product.Name;
                existing.Description = product.Description;
                existing.Price = product.Price;
                existing.CostPrice = product.CostPrice;
                existing.Gender = product.Gender;
                existing.IsNew = product.IsNew;
                existing.IsFeatured = product.IsFeatured;
                existing.Sizes = product.Sizes;
                existing.Colors = product.Colors;
                bool hasVariants = db.ProductVariants.Any(v => v.ProductId == existing.ProductId);
                if (hasVariants)
                {
                    existing.Stock = db.ProductVariants
                        .Where(v => v.ProductId == existing.ProductId && v.IsActive)
                        .Sum(v => (int?)v.Stock) ?? 0;
                }
                existing.IsActive = product.IsActive;
                existing.CategoryId = product.CategoryId;

                db.SaveChanges();
                TempData["Success"] = "Cập nhật sản phẩm thành công.";
                return RedirectToAction("Index");
            }

            ViewBag.CategoryId = new SelectList(db.Categories.OrderBy(c => c.Name), "CategoryId", "Name", product.CategoryId);
            return View(product);
        }

        // GET: Admin/Product/Delete/5
        public ActionResult Delete(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            var product = db.Products.Include(p => p.Category).FirstOrDefault(p => p.ProductId == id);
            if (product == null) return HttpNotFound();
            return View(product);
        }

        // POST: Admin/Product/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public ActionResult DeleteConfirmed(int id)
        {
            var product = db.Products
                .Include(p => p.ProductStyles)
                .Include(p => p.ProductVariants)
                .Include(p => p.InventoryLogs)
                .Include(p => p.Favorites)
                .FirstOrDefault(p => p.ProductId == id);

            if (product == null) return HttpNotFound();

            if (db.OrderDetails.Any(d => d.ProductId == id))
            {
                TempData["Error"] = "Không thể xóa sản phẩm đã có trong đơn hàng.";
                return RedirectToAction("Index");
            }

            if (db.ImportReceiptDetails.Any(d => d.ProductId == id))
            {
                TempData["Error"] = "Không thể xóa sản phẩm đã có trong phiếu nhập kho. Hãy ẩn sản phẩm thay vì xóa.";
                return RedirectToAction("Index");
            }

            product.ProductStyles.Clear();
            db.Favorites.RemoveRange(product.Favorites.ToList());
            db.InventoryLogs.RemoveRange(product.InventoryLogs.ToList());
            db.ProductVariants.RemoveRange(product.ProductVariants.ToList());
            db.Products.Remove(product);
            db.SaveChanges();

            TempData["Success"] = "Đã xóa sản phẩm.";
            return RedirectToAction("Index");
        }

        // GET: Admin/Product/Variants/5
        public ActionResult Variants(int id)
        {
            var product = db.Products
                .Include(p => p.Category)
                .Include("ProductVariants.ProductSize")
                .Include("ProductVariants.ProductColor")
                .FirstOrDefault(p => p.ProductId == id);

            if (product == null) return HttpNotFound();

            ViewBag.Sizes = db.ProductSizes.Where(s => s.IsActive).OrderBy(s => s.SortOrder).ToList();
            ViewBag.Colors = db.ProductColors.Where(c => c.IsActive).OrderBy(c => c.Name).ToList();
            ViewBag.Logs = db.InventoryLogs
                .Where(l => l.ProductId == id)
                .OrderByDescending(l => l.CreatedAt)
                .Take(25)
                .ToList();

            return View(product);
        }

        // POST: Admin/Product/UpdateVariantStock
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult UpdateVariantStock(int variantId, decimal? price, bool isActive = true)
        {
            var variant = db.ProductVariants.Include(v => v.Product).FirstOrDefault(v => v.VariantId == variantId);
            if (variant == null) return HttpNotFound();

            if (price.HasValue && price.Value <= 0)
            {
                TempData["Error"] = "Giá riêng biến thể phải lớn hơn 0 (hoặc để trống để dùng giá chung).";
                return RedirectToAction("Variants", new { id = variant.ProductId });
            }

            variant.Price = price;
            variant.IsActive = isActive;
            db.SaveChanges();

            variant.Product.Stock = db.ProductVariants
                .Where(v => v.ProductId == variant.ProductId && v.IsActive)
                .Sum(v => (int?)v.Stock) ?? 0;
            db.SaveChanges();

            TempData["Success"] = $"Đã cập nhật giá / trạng thái biến thể SKU '{variant.SKU}'.";
            return RedirectToAction("Variants", new { id = variant.ProductId });
        }

        // POST: Admin/Product/UpdateAllVariants (Lưu hàng loạt giá riêng & trạng thái bằng 1 nút)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult UpdateAllVariants(int productId, int[] variantIds, string[] prices, bool[] isActives)
        {
            var product = db.Products.Find(productId);
            if (product == null) return HttpNotFound();

            if (variantIds == null || variantIds.Length == 0)
            {
                TempData["Error"] = "Không có biến thể nào để cập nhật.";
                return RedirectToAction("Variants", new { id = productId });
            }

            int count = variantIds.Length;
            for (int i = 0; i < count; i++)
            {
                int vId = variantIds[i];
                var variant = db.ProductVariants.FirstOrDefault(v => v.VariantId == vId && v.ProductId == productId);
                if (variant == null) continue;

                string rawPrice = (prices != null && i < prices.Length) ? (prices[i] ?? "").Trim() : "";
                decimal? parsedPrice = null;

                if (!string.IsNullOrEmpty(rawPrice))
                {
                    decimal pVal;
                    if (!decimal.TryParse(rawPrice, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out pVal) || pVal <= 0)
                    {
                        TempData["Error"] = $"Giá riêng của biến thể SKU '{variant.SKU}' không hợp lệ (phải lớn hơn 0 hoặc để trống).";
                        return RedirectToAction("Variants", new { id = productId });
                    }
                    parsedPrice = pVal;
                }

                bool activeVal = (isActives != null && i < isActives.Length) ? isActives[i] : true;

                variant.Price = parsedPrice;
                variant.IsActive = activeVal;
            }

            db.SaveChanges();

            // Đồng bộ lại tổng tồn kho sản phẩm theo các biến thể đang bán
            product.Stock = db.ProductVariants
                .Where(v => v.ProductId == productId && v.IsActive)
                .Sum(v => (int?)v.Stock) ?? 0;
            db.SaveChanges();

            TempData["Success"] = "Đã lưu toàn bộ thay đổi của các biến thể thành công!";
            return RedirectToAction("Variants", new { id = productId });
        }

        // POST: Admin/Product/CreateVariant
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult CreateVariant(int productId, int? sizeId, int? colorId, string sku, decimal? price)
        {
            var product = db.Products.Find(productId);
            if (product == null) return HttpNotFound();

            if (price.HasValue && price.Value <= 0)
            {
                TempData["Error"] = "Giá riêng biến thể phải lớn hơn 0.";
                return RedirectToAction("Variants", new { id = productId });
            }

            if (db.ProductVariants.Any(v => v.ProductId == productId && v.SizeId == sizeId && v.ColorId == colorId))
            {
                TempData["Error"] = "Biến thể với Size và Màu sắc này đã tồn tại.";
                return RedirectToAction("Variants", new { id = productId });
            }

            if (string.IsNullOrWhiteSpace(sku))
            {
                var sObj = sizeId.HasValue ? db.ProductSizes.Find(sizeId.Value) : null;
                var cObj = colorId.HasValue ? db.ProductColors.Find(colorId.Value) : null;
                string sCode = sObj != null ? sObj.Code : "FS";
                string cCode = cObj != null ? cObj.Code : "COL";
                sku = $"SP{productId:000}-{sCode}-{cCode}";
            }

            if (db.ProductVariants.Any(v => v.ProductId == productId && v.SKU == sku.Trim()))
            {
                TempData["Error"] = $"Mã SKU '{sku}' đã tồn tại cho sản phẩm này.";
                return RedirectToAction("Variants", new { id = productId });
            }

            // Nghiệp vụ kho: Biến thể mới luôn có tồn kho = 0, muốn tăng tồn phải lập Phiếu nhập kho
            var variant = new ProductVariant
            {
                ProductId = productId,
                SizeId = sizeId,
                ColorId = colorId,
                SKU = sku.Trim(),
                Stock = 0,
                Price = price,
                IsActive = true,
                CreatedAt = DateTime.Now
            };

            db.ProductVariants.Add(variant);
            db.SaveChanges();

            product.Stock = db.ProductVariants
                .Where(v => v.ProductId == productId && v.IsActive)
                .Sum(v => (int?)v.Stock) ?? 0;
            db.SaveChanges();

            TempData["Success"] = $"Đã thêm biến thể '{variant.SKU}' (tồn kho: 0). Vui lòng lập Phiếu nhập kho để nhập hàng.";
            return RedirectToAction("Variants", new { id = productId });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}
