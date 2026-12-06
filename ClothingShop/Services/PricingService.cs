using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using ClothingShop.Models;

namespace ClothingShop.Services
{
    public class ProductPriceResult
    {
        public decimal OriginalPrice { get; set; }
        public decimal FinalPrice { get; set; }
        public bool HasPromotion { get; set; }
        public int? PromotionId { get; set; }
        public int? PromotionItemId { get; set; }
        public string PromotionName { get; set; }
        public string DiscountType { get; set; }
        public decimal DiscountValue { get; set; }
        public bool AllowWithCoupon { get; set; }
        public int? RemainingPromoSlots { get; set; }
    }

    public static class PricingService
    {
        /// <summary>
        /// Tính giá sau giảm từ giá gốc và kiểu giảm (Percent / FixedAmount / FixedPrice)
        /// </summary>
        public static decimal CalculateSalePrice(decimal basePrice, string discountType, decimal discountValue)
        {
            if (basePrice <= 0) return 0m;

            switch (discountType)
            {
                case "Percent":
                    if (discountValue <= 0) return basePrice;
                    if (discountValue >= 100) return 0m;
                    return Math.Round((basePrice * (100m - discountValue) / 100m) / 1000m, 0) * 1000m;

                case "FixedAmount":
                    return Math.Max(0m, basePrice - discountValue);

                case "FixedPrice":
                    return Math.Max(0m, Math.Min(basePrice, discountValue));

                default:
                    return basePrice;
            }
        }

        /// <summary>
        /// Lấy tất cả suất khuyến mãi đang hiệu lực tại thời điểm hiện tại cho danh sách ProductId
        /// </summary>
        public static Dictionary<int, ProductPriceResult> GetActivePriceMap(ClothingShopDBEntities db, IEnumerable<Product> products)
        {
            var result = new Dictionary<int, ProductPriceResult>();
            var prodList = products != null ? products.ToList() : new List<Product>();
            if (!prodList.Any()) return result;

            DateTime now = DateTime.Now;
            var productIds = prodList.Select(p => p.ProductId).Distinct().ToList();

            var activeItems = db.ProductPromotionItems
                .Include(i => i.ProductPromotion)
                .Where(i => productIds.Contains(i.ProductId)
                         && i.ProductPromotion.IsActive
                         && i.ProductPromotion.StartDate <= now
                         && i.ProductPromotion.EndDate >= now
                         && (!i.PromoLimit.HasValue || i.SoldPromoCount < i.PromoLimit.Value))
                .ToList()
                .GroupBy(i => i.ProductId)
                .ToDictionary(g => g.Key, g => g.ToList());

            foreach (var p in prodList)
            {
                result[p.ProductId] = ResolveFromCandidates(
                    p.Price,
                    activeItems.ContainsKey(p.ProductId) ? activeItems[p.ProductId] : null);
            }

            return result;
        }

        /// <summary>
        /// Tính giá bán thực tế cho 1 sản phẩm (hỗ trợ cả biến thể có giá riêng)
        /// </summary>
        public static ProductPriceResult ResolvePrice(ClothingShopDBEntities db, Product product, ProductVariant variant = null)
        {
            if (product == null)
                return new ProductPriceResult { AllowWithCoupon = true };

            decimal basePrice = (variant != null && variant.Price.HasValue && variant.Price.Value > 0)
                ? variant.Price.Value
                : product.Price;

            DateTime now = DateTime.Now;
            var candidates = db.ProductPromotionItems
                .Include(i => i.ProductPromotion)
                .Where(i => i.ProductId == product.ProductId
                         && i.ProductPromotion.IsActive
                         && i.ProductPromotion.StartDate <= now
                         && i.ProductPromotion.EndDate >= now
                         && (!i.PromoLimit.HasValue || i.SoldPromoCount < i.PromoLimit.Value))
                .ToList();

            return ResolveFromCandidates(basePrice, candidates);
        }

        /// <summary>
        /// Dùng cho các action GET hiển thị danh sách sản phẩm (Trang chủ, Cửa hàng):
        /// Gán giá khuyến mãi động từ chiến dịch đang chạy vào DiscountPrice trên bộ nhớ (không SaveChanges)
        /// </summary>
        public static void ApplyDynamicPricesForDisplay(ClothingShopDBEntities db, IEnumerable<Product> products)
        {
            var prodList = products != null ? products.ToList() : new List<Product>();
            if (!prodList.Any()) return;

            var priceMap = GetActivePriceMap(db, prodList);
            foreach (var p in prodList)
            {
                ProductPriceResult info;
                if (priceMap.TryGetValue(p.ProductId, out info) && info.HasPromotion)
                {
                    p.DiscountPrice = info.FinalPrice;
                }
                else
                {
                    p.DiscountPrice = null;
                }
            }
        }

        /// <summary>
        /// Trừ suất khuyến mãi khi khách đặt hàng thành công
        /// </summary>
        public static void ConsumePromoSlot(ClothingShopDBEntities db, int productId, int quantity)
        {
            if (quantity <= 0) return;

            var product = db.Products.Find(productId);
            if (product == null) return;

            var best = ResolvePrice(db, product, null);
            if (!best.HasPromotion || !best.PromotionItemId.HasValue) return;

            var item = db.ProductPromotionItems.Find(best.PromotionItemId.Value);
            if (item == null) return;

            item.SoldPromoCount += quantity;
            if (item.PromoLimit.HasValue && item.SoldPromoCount > item.PromoLimit.Value)
            {
                item.SoldPromoCount = item.PromoLimit.Value;
            }
        }

        /// <summary>
        /// Hoàn lại suất khuyến mãi khi đơn bị hủy trước khi giao
        /// </summary>
        public static void RefundPromoSlot(ClothingShopDBEntities db, int productId, int quantity)
        {
            if (quantity <= 0) return;

            DateTime now = DateTime.Now;
            var item = db.ProductPromotionItems
                .Include(i => i.ProductPromotion)
                .Where(i => i.ProductId == productId
                         && i.SoldPromoCount > 0
                         && i.ProductPromotion.StartDate <= now
                         && i.ProductPromotion.EndDate >= now)
                .OrderBy(i => i.ProductPromotion.Priority)
                .FirstOrDefault();

            if (item != null)
            {
                item.SoldPromoCount = Math.Max(0, item.SoldPromoCount - quantity);
            }
        }

        private static ProductPriceResult ResolveFromCandidates(decimal basePrice, List<ProductPromotionItem> candidates)
        {
            var normal = new ProductPriceResult
            {
                OriginalPrice = basePrice,
                FinalPrice = basePrice,
                HasPromotion = false,
                AllowWithCoupon = true
            };

            if (candidates == null || !candidates.Any()) return normal;

            // Xử lý trùng lặp: chọn giá thấp nhất (có lợi nhất cho khách), nếu bằng nhau lấy theo Priority nhỏ hơn
            ProductPriceResult best = null;
            int bestPriority = int.MaxValue;

            foreach (var item in candidates)
            {
                decimal salePrice = CalculateSalePrice(basePrice, item.DiscountType, item.DiscountValue);
                if (salePrice >= basePrice) continue;

                int priority = item.ProductPromotion != null ? item.ProductPromotion.Priority : 999;

                if (best == null || salePrice < best.FinalPrice || (salePrice == best.FinalPrice && priority < bestPriority))
                {
                    bestPriority = priority;
                    best = new ProductPriceResult
                    {
                        OriginalPrice = basePrice,
                        FinalPrice = salePrice,
                        HasPromotion = true,
                        PromotionId = item.PromotionId,
                        PromotionItemId = item.ItemId,
                        PromotionName = item.ProductPromotion != null ? item.ProductPromotion.Name : "Khuyến mãi",
                        DiscountType = item.DiscountType,
                        DiscountValue = item.DiscountValue,
                        AllowWithCoupon = item.ProductPromotion == null || item.ProductPromotion.AllowWithCoupon,
                        RemainingPromoSlots = item.PromoLimit.HasValue
                            ? (int?)Math.Max(0, item.PromoLimit.Value - item.SoldPromoCount)
                            : null
                    };
                }
            }

            return best ?? normal;
        }
    }
}