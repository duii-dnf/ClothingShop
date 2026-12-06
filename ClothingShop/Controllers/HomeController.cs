using System;
using System.Data.Entity;
using System.Linq;
using System.Web.Mvc;
using ClothingShop.Models;
using ClothingShop.Services;
using ClothingShop.ViewModels;

namespace ClothingShop.Controllers
{
    public class HomeController : Controller
    {
        private ClothingShopDBEntities db = new ClothingShopDBEntities();

        public ActionResult Index(string sort = null)
        {
            var vm = new HomeViewModel { Sort = ProductSorting.Normalize(sort) };
            DateTime now = DateTime.Now;

            // 1. Danh mục nổi bật: cố định 4 danh mục gốc
            var cats = db.Categories.Where(c => c.IsActive).ToList();
            foreach (var parent in cats.Where(c => c.ParentId == null).OrderBy(c => c.CategoryId).Take(4))
            {
                var ids = cats.Where(c => c.ParentId == parent.CategoryId).Select(c => c.CategoryId).ToList();
                ids.Add(parent.CategoryId);

                var image = db.Products
                    .Where(p => p.IsActive && ids.Contains(p.CategoryId))
                    .OrderByDescending(p => p.CreatedAt)
                    .Select(p => p.ImageUrl)
                    .FirstOrDefault();

                vm.Categories.Add(new HomeCategoryTile { Id = parent.CategoryId, Name = parent.Name, ImageUrl = image });
            }

            // 2. Hàng mới lên kệ (8 SP)
            vm.NewProducts = db.Products
                .Include(p => p.Category)
                .Where(p => p.IsActive)
                .OrderByDescending(p => p.IsNew)
                .ThenByDescending(p => p.CreatedAt)
                .Take(8)
                .ToList();

            // 3. Được giới trẻ săn đón (8 SP, loại trừ đơn đã hủy)
            var topSoldIds = db.OrderDetails
                .Where(d => d.Order.Status != OrderStatus.Cancelled)
                .GroupBy(d => d.ProductId)
                .OrderByDescending(g => g.Sum(x => x.Quantity))
                .Select(g => g.Key)
                .Take(8)
                .ToList();

            var bestSellers = db.Products
                .Include(p => p.Category)
                .Where(p => p.IsActive && topSoldIds.Contains(p.ProductId))
                .ToList()
                .OrderBy(p => topSoldIds.IndexOf(p.ProductId))
                .ToList();

            if (bestSellers.Count < 8)
            {
                var existingIds = bestSellers.Select(p => p.ProductId).ToList();
                bestSellers.AddRange(db.Products
                    .Include(p => p.Category)
                    .Where(p => p.IsActive && !existingIds.Contains(p.ProductId))
                    .OrderByDescending(p => p.IsFeatured)
                    .ThenByDescending(p => p.CreatedAt)
                    .Take(8 - bestSellers.Count)
                    .ToList());
            }
            vm.BestSellerProducts = bestSellers.Take(8).ToList();

            // 4. Đang giảm giá cực hời: lấy sản phẩm thuộc chiến dịch đang chạy & còn suất (8 SP)
            var activePromoProductIds = db.ProductPromotionItems
                .Where(i => i.ProductPromotion.IsActive
                         && i.ProductPromotion.StartDate <= now
                         && i.ProductPromotion.EndDate >= now
                         && (!i.PromoLimit.HasValue || i.SoldPromoCount < i.PromoLimit.Value))
                .Select(i => i.ProductId)
                .Distinct()
                .ToList();

            vm.SaleProducts = db.Products
                .Include(p => p.Category)
                .Where(p => p.IsActive && activePromoProductIds.Contains(p.ProductId))
                .OrderByDescending(p => p.CreatedAt)
                .Take(8)
                .ToList();

            // Áp dụng Pricing Engine động cho tất cả sản phẩm hiển thị trên trang chủ
            var allDisplayed = vm.NewProducts
                .Concat(vm.BestSellerProducts)
                .Concat(vm.SaleProducts)
                .GroupBy(p => p.ProductId)
                .Select(g => g.First())
                .ToList();
            PricingService.ApplyDynamicPricesForDisplay(db, allDisplayed);

            return View(vm);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}