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
    [AdminAuthorize(Roles = AppRoles.Admin)]
    public class PromotionController : AdminBaseController
    {
        private readonly ClothingShopDBEntities db = new ClothingShopDBEntities();

        private string GetState(ProductPromotion p, DateTime now)
        {
            if (!p.IsActive) return "stopped";
            if (now > p.EndDate) return "expired";
            if (now < p.StartDate) return "upcoming";
            return "running";
        }

        private bool IsEnded(string state) => state == "stopped" || state == "expired";

        // GET: Admin/Promotion (Phân trang 10 chiến dịch/trang)
        public ActionResult Index(string keyword, string status, int page = 1)
        {
            const int pageSize = 10;
            if (page < 1) page = 1;
            DateTime now = DateTime.Now;

            var all = db.ProductPromotions.Include(p => p.ProductPromotionItems).ToList();
            ViewBag.TotalCountAll = all.Count;
            ViewBag.RunningCount = all.Count(p => GetState(p, now) == "running");
            ViewBag.UpcomingCount = all.Count(p => GetState(p, now) == "upcoming");
            ViewBag.EndedCount = all.Count(p => IsEnded(GetState(p, now)));

            var filtered = all.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string kw = keyword.Trim().ToLower();
                filtered = filtered.Where(p => p.Name.ToLower().Contains(kw)
                    || (p.Description != null && p.Description.ToLower().Contains(kw)));
                ViewBag.Keyword = keyword.Trim();
            }

            if (status == "running")
                filtered = filtered.Where(p => GetState(p, now) == "running");
            else if (status == "upcoming")
                filtered = filtered.Where(p => GetState(p, now) == "upcoming");
            else if (status == "ended")
                filtered = filtered.Where(p => IsEnded(GetState(p, now)));

            var ordered = filtered
                .OrderByDescending(p => GetState(p, now) == "running")
                .ThenByDescending(p => GetState(p, now) == "upcoming")
                .ThenBy(p => p.Priority)
                .ThenByDescending(p => p.PromotionId)
                .ToList();

            int totalCount = ordered.Count;
            int totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
            if (totalPages < 1) totalPages = 1;
            if (page > totalPages) page = totalPages;

            ViewBag.Status = status;
            ViewBag.CurrentPage = page;
            ViewBag.TotalPages = totalPages;
            ViewBag.TotalCount = totalCount;
            ViewBag.PageSize = pageSize;

            return View(ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList());
        }

        // GET: Admin/Promotion/Create (Hỗ trợ Nhân bản từ chiến dịch cũ)
        public ActionResult Create(int? duplicateFromId = null)
        {
            var model = new ProductPromotion
            {
                StartDate = DateTime.Now,
                EndDate = DateTime.Now.AddDays(7),
                Priority = 1,
                AllowWithCoupon = true,
                IsActive = true
            };

            if (duplicateFromId.HasValue)
            {
                var src = db.ProductPromotions.Find(duplicateFromId.Value);
                if (src != null)
                {
                    model.Name = src.Name + " (Đợt mới)";
                    model.Description = src.Description;
                    model.Priority = src.Priority;
                    model.AllowWithCoupon = src.AllowWithCoupon;
                    ViewBag.DuplicateFromId = src.PromotionId;
                    ViewBag.DuplicatedFromName = src.Name;
                }
            }

            return View(model);
        }

        // POST: Admin/Promotion/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create(
            [Bind(Include = "Name,Description,StartDate,EndDate,Priority,AllowWithCoupon,IsActive")] ProductPromotion model,
            int? duplicateFromId = null)
        {
            if (string.IsNullOrWhiteSpace(model.Name))
                ModelState.AddModelError("Name", "Vui lòng nhập tên chương trình khuyến mãi.");

            if (model.EndDate <= model.StartDate)
                ModelState.AddModelError("EndDate", "Thời gian kết thúc phải sau thời gian bắt đầu.");

            if (model.Priority < 1) model.Priority = 1;

            if (ModelState.IsValid)
            {
                model.Name = model.Name.Trim();
                model.Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim();
                model.CreatedAt = DateTime.Now;

                db.ProductPromotions.Add(model);
                db.SaveChanges();

                // Nếu nhân bản từ chiến dịch cũ -> copy luôn danh sách sản phẩm & mức giảm (reset SoldPromoCount = 0)
                if (duplicateFromId.HasValue)
                {
                    var oldItems = db.ProductPromotionItems
                        .Where(i => i.PromotionId == duplicateFromId.Value)
                        .ToList();

                    foreach (var oi in oldItems)
                    {
                        db.ProductPromotionItems.Add(new ProductPromotionItem
                        {
                            PromotionId = model.PromotionId,
                            ProductId = oi.ProductId,
                            DiscountType = oi.DiscountType,
                            DiscountValue = oi.DiscountValue,
                            PromoLimit = oi.PromoLimit,
                            SoldPromoCount = 0,
                            CreatedAt = DateTime.Now
                        });
                    }
                    db.SaveChanges();
                }

                TempData["Success"] = $"Đã tạo chiến dịch \"{model.Name}\". Hãy chọn sản phẩm & mức giảm áp dụng.";
                return RedirectToAction("ManageItems", new { id = model.PromotionId });
            }

            ViewBag.DuplicateFromId = duplicateFromId;
            return View(model);
        }

        // GET: Admin/Promotion/Edit/5
        public ActionResult Edit(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            var promo = db.ProductPromotions.Find(id);
            if (promo == null) return HttpNotFound();

            string state = GetState(promo, DateTime.Now);
            if (IsEnded(state))
            {
                TempData["Error"] = "Chiến dịch đã kết thúc, không thể chỉnh sửa. Hãy dùng nút Nhân bản.";
                return RedirectToAction("Index");
            }

            ViewBag.IsRunningMode = (state == "running");
            return View(promo);
        }

        // POST: Admin/Promotion/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit([Bind(Include = "PromotionId,Name,Description,StartDate,EndDate,Priority,AllowWithCoupon,IsActive")] ProductPromotion model)
        {
            var existing = db.ProductPromotions.Find(model.PromotionId);
            if (existing == null) return HttpNotFound();

            string state = GetState(existing, DateTime.Now);
            if (IsEnded(state))
            {
                TempData["Error"] = "Chiến dịch đã kết thúc, không thể chỉnh sửa.";
                return RedirectToAction("Index");
            }

            bool isRunning = (state == "running");
            ViewBag.IsRunningMode = isRunning;

            if (string.IsNullOrWhiteSpace(model.Name))
                ModelState.AddModelError("Name", "Vui lòng nhập tên chương trình.");

            DateTime effectiveStart = isRunning ? existing.StartDate : model.StartDate;
            if (model.EndDate <= effectiveStart)
                ModelState.AddModelError("EndDate", "Thời gian kết thúc phải sau thời gian bắt đầu.");

            if (ModelState.IsValid)
            {
                existing.Name = model.Name.Trim();
                existing.Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim();
                existing.EndDate = model.EndDate;
                existing.Priority = Math.Max(1, model.Priority);
                existing.AllowWithCoupon = model.AllowWithCoupon;

                if (!isRunning)
                {
                    existing.StartDate = model.StartDate;
                    existing.IsActive = model.IsActive;
                }

                db.SaveChanges();
                TempData["Success"] = $"Đã cập nhật chiến dịch \"{existing.Name}\".";
                return RedirectToAction("Index");
            }

            if (isRunning) model.StartDate = existing.StartDate;
            return View(model);
        }

        // GET: Admin/Promotion/ManageItems/5 (Gán sản phẩm & mức giảm)
        public ActionResult ManageItems(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);

            var promo = db.ProductPromotions
                .Include("ProductPromotionItems.Product.Category")
                .FirstOrDefault(p => p.PromotionId == id);

            if (promo == null) return HttpNotFound();

            DateTime now = DateTime.Now;
            string state = GetState(promo, now);
            ViewBag.PromoState = state;
            ViewBag.IsRunning = (state == "running");
            ViewBag.IsEnded = IsEnded(state);

            var existingProductIds = promo.ProductPromotionItems.Select(i => i.ProductId).ToList();

            ViewBag.AvailableProducts = db.Products
                .Include(p => p.Category)
                .Where(p => p.IsActive && !existingProductIds.Contains(p.ProductId))
                .OrderBy(p => p.Name)
                .ToList();

            ViewBag.Categories = db.Categories
                .Where(c => c.IsActive)
                .OrderBy(c => c.ParentId ?? c.CategoryId)
                .ThenBy(c => c.CategoryId)
                .ToList();

            return View(promo);
        }

        // POST: Admin/Promotion/AddItem (Thêm 1 SP hoặc hàng loạt theo Danh mục — cho phép cả khi đang chạy)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult AddItem(
            int promotionId,
            int? productId,
            int? categoryId,
            string discountType,
            decimal discountValue,
            int? promoLimit,
            bool allowBelowCost = false)
        {
            var promo = db.ProductPromotions.Include(p => p.ProductPromotionItems).FirstOrDefault(p => p.PromotionId == promotionId);
            if (promo == null) return HttpNotFound();

            if (IsEnded(GetState(promo, DateTime.Now)))
            {
                TempData["Error"] = "Chiến dịch đã kết thúc, không thể thêm sản phẩm.";
                return RedirectToAction("ManageItems", new { id = promotionId });
            }

            if (discountType != "Percent" && discountType != "FixedAmount" && discountType != "FixedPrice")
            {
                TempData["Error"] = "Kiểu giảm giá không hợp lệ.";
                return RedirectToAction("ManageItems", new { id = promotionId });
            }

            if (discountValue <= 0 || (discountType == "Percent" && discountValue >= 100))
            {
                TempData["Error"] = discountType == "Percent"
                    ? "Phần trăm giảm phải từ 1% đến 99%."
                    : "Giá trị giảm / đồng giá phải lớn hơn 0.";
                return RedirectToAction("ManageItems", new { id = promotionId });
            }

            if (promoLimit.HasValue && promoLimit.Value < 1)
            {
                TempData["Error"] = "Giới hạn suất khuyến mãi phải lớn hơn 0 (hoặc để trống nếu không giới hạn).";
                return RedirectToAction("ManageItems", new { id = promotionId });
            }

            var targetProducts = new List<Product>();
            var existingIds = promo.ProductPromotionItems.Select(i => i.ProductId).ToHashSet();

            if (productId.HasValue && productId.Value > 0)
            {
                var p = db.Products.FirstOrDefault(x => x.ProductId == productId.Value && x.IsActive);
                if (p != null && !existingIds.Contains(p.ProductId)) targetProducts.Add(p);
            }
            else if (categoryId.HasValue && categoryId.Value > 0)
            {
                var catIds = db.Categories
                    .Where(c => c.CategoryId == categoryId.Value || c.ParentId == categoryId.Value)
                    .Select(c => c.CategoryId)
                    .ToList();

                targetProducts = db.Products
                    .Where(p => p.IsActive && catIds.Contains(p.CategoryId) && !existingIds.Contains(p.ProductId))
                    .ToList();
            }

            if (!targetProducts.Any())
            {
                TempData["Error"] = "Vui lòng chọn sản phẩm hoặc danh mục có sản phẩm chưa nằm trong chiến dịch.";
                return RedirectToAction("ManageItems", new { id = promotionId });
            }

            // Ràng buộc cảnh báo bán lỗ (Giá sau giảm < Giá vốn)
            var belowCostWarnings = new List<string>();
            foreach (var p in targetProducts)
            {
                decimal salePrice = PricingService.CalculateSalePrice(p.Price, discountType, discountValue);
                if (salePrice >= p.Price)
                {
                    TempData["Error"] = $"Sản phẩm \"{p.Name}\" có giá sau giảm ({PriceFormatter.Vnd(salePrice)}) không thấp hơn giá gốc ({PriceFormatter.Vnd(p.Price)}).";
                    return RedirectToAction("ManageItems", new { id = promotionId });
                }

                if (p.CostPrice > 0 && salePrice < p.CostPrice)
                {
                    belowCostWarnings.Add($"{p.Name} (Giá sale {PriceFormatter.Vnd(salePrice)} < Giá vốn {PriceFormatter.Vnd(p.CostPrice)})");
                }
            }

            if (belowCostWarnings.Any() && !allowBelowCost)
            {
                TempData["Error"] = "CẢNH BÁO BÁN LỖ DƯỚI GIÁ VỐN: " + string.Join("; ", belowCostWarnings.Take(3))
                    + ". Nếu bạn cố ý xả hàng dưới giá vốn, hãy tick ô 'Xác nhận cho phép bán dưới giá vốn' rồi thử lại.";
                return RedirectToAction("ManageItems", new { id = promotionId });
            }

            foreach (var p in targetProducts)
            {
                db.ProductPromotionItems.Add(new ProductPromotionItem
                {
                    PromotionId = promotionId,
                    ProductId = p.ProductId,
                    DiscountType = discountType,
                    DiscountValue = discountValue,
                    PromoLimit = promoLimit,
                    SoldPromoCount = 0,
                    CreatedAt = DateTime.Now
                });
            }
            db.SaveChanges();

            TempData["Success"] = $"Đã thêm {targetProducts.Count} sản phẩm vào chiến dịch \"{promo.Name}\""
                + (belowCostWarnings.Any() ? " (Lưu ý: có sản phẩm đang bán dưới giá vốn)." : ".");
            return RedirectToAction("ManageItems", new { id = promotionId });
        }

        // POST: Admin/Promotion/UpdateItemLimit (Khi đang chạy: chỉ cho điều chỉnh giới hạn suất, khóa sửa mức giảm)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult UpdateItemLimit(int itemId, int? promoLimit)
        {
            var item = db.ProductPromotionItems.Include(i => i.ProductPromotion).FirstOrDefault(i => i.ItemId == itemId);
            if (item == null) return HttpNotFound();

            if (promoLimit.HasValue && promoLimit.Value < item.SoldPromoCount)
            {
                TempData["Error"] = $"Giới hạn suất mới phải >= số suất đã bán ({item.SoldPromoCount}).";
                return RedirectToAction("ManageItems", new { id = item.PromotionId });
            }

            item.PromoLimit = promoLimit;
            db.SaveChanges();

            TempData["Success"] = "Đã cập nhật giới hạn suất khuyến mãi.";
            return RedirectToAction("ManageItems", new { id = item.PromotionId });
        }

        // POST: Admin/Promotion/RemoveItem (Chỉ cho gỡ nếu chưa bán suất nào)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult RemoveItem(int itemId)
        {
            var item = db.ProductPromotionItems.Include(i => i.ProductPromotion).FirstOrDefault(i => i.ItemId == itemId);
            if (item == null) return HttpNotFound();

            int promoId = item.PromotionId;
            if (item.SoldPromoCount > 0)
            {
                TempData["Error"] = $"Sản phẩm đã bán {item.SoldPromoCount} suất khuyến mãi nên không thể gỡ. Hãy đặt Giới hạn suất = {item.SoldPromoCount} để dừng giảm giá cho món này.";
                return RedirectToAction("ManageItems", new { id = promoId });
            }

            db.ProductPromotionItems.Remove(item);
            db.SaveChanges();

            TempData["Success"] = "Đã gỡ sản phẩm khỏi chiến dịch.";
            return RedirectToAction("ManageItems", new { id = promoId });
        }

        // POST: Admin/Promotion/StopEarly/5 (Kết thúc sớm)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult StopEarly(int id)
        {
            var promo = db.ProductPromotions.Find(id);
            if (promo == null) return HttpNotFound();

            promo.IsActive = false;
            db.SaveChanges();

            TempData["Success"] = $"Đã ngừng áp dụng chiến dịch \"{promo.Name}\". Các sản phẩm sẽ tự quay về giá gốc.";
            return RedirectToAction("Index");
        }

        // POST: Admin/Promotion/Delete/5 (Chỉ cho xóa nếu tổng suất đã bán = 0)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Delete(int id)
        {
            var promo = db.ProductPromotions.Include(p => p.ProductPromotionItems).FirstOrDefault(p => p.PromotionId == id);
            if (promo == null) return HttpNotFound();

            if (promo.ProductPromotionItems.Any(i => i.SoldPromoCount > 0))
            {
                TempData["Error"] = "Chiến dịch đã có sản phẩm bán ra suất khuyến mãi nên không thể xóa. Hãy dùng nút Ngừng áp dụng.";
                return RedirectToAction("Index");
            }

            db.ProductPromotions.Remove(promo);
            db.SaveChanges();

            TempData["Success"] = $"Đã xóa chiến dịch \"{promo.Name}\".";
            return RedirectToAction("Index");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}