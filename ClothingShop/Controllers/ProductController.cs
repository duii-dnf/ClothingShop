using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Web.Mvc;
using ClothingShop.Models;
using ClothingShop.Services;

namespace ClothingShop.Controllers
{
    public class ProductController : Controller
    {
        private ClothingShopDBEntities db = new ClothingShopDBEntities();

        public ActionResult Search(string keyword, int? page = null)
        {
            return RedirectToAction("Index", new { keyword = keyword, page = page });
        }

        public ActionResult Index(
            int? parentCategoryId = null,
            int? categoryId = null,
            string keyword = null,
            string searchString = null,
            string sort = null,
            string filter = null,
            string gender = null,
            decimal? minPrice = null,
            decimal? maxPrice = null,
            bool? onSale = null,
            bool? isNew = null,
            int? page = null)
        {
            string term = !string.IsNullOrWhiteSpace(keyword) ? keyword.Trim() : (searchString ?? string.Empty).Trim();
            string cleanGender = !string.IsNullOrWhiteSpace(gender) ? gender.Trim() : null;
            string currentSort = ProductSorting.Normalize(sort);

            var allCategories = db.Categories.Where(c => c.IsActive).OrderBy(c => c.CategoryId).ToList();
            var query = db.Products.Include(p => p.Category).Where(p => p.IsActive);

            if (!string.IsNullOrEmpty(filter))
            {
                filter = filter.Trim().ToLowerInvariant();
                if (filter == "sale" || filter == "deal") onSale = true;
                else if (filter == "new") isNew = true;
                else if (filter == "bestseller" || filter == "hot" || filter == "featured")
                    query = query.Where(p => p.IsFeatured);
            }

            Category activeCategory = null;
            int? resolvedParentId = parentCategoryId;
            int? effectiveCategoryId = categoryId ?? parentCategoryId;

            if (effectiveCategoryId.HasValue)
            {
                activeCategory = allCategories.FirstOrDefault(c => c.CategoryId == effectiveCategoryId.Value);
                if (activeCategory != null)
                {
                    resolvedParentId = activeCategory.ParentId ?? activeCategory.CategoryId;
                }

                var catIds = allCategories
                    .Where(c => c.CategoryId == effectiveCategoryId.Value || c.ParentId == effectiveCategoryId.Value)
                    .Select(c => c.CategoryId)
                    .ToList();
                query = query.Where(p => catIds.Contains(p.CategoryId));
            }

            if (!string.IsNullOrEmpty(term))
                query = query.Where(p => p.Name.Contains(term) || (p.Description != null && p.Description.Contains(term)));

            if (!string.IsNullOrEmpty(cleanGender))
                query = query.Where(p => p.Gender == cleanGender);

            if (onSale == true)
            {
                DateTime now = DateTime.Now;
                var activePromoIds = db.ProductPromotionItems
                    .Where(i => i.ProductPromotion.IsActive
                             && i.ProductPromotion.StartDate <= now
                             && i.ProductPromotion.EndDate >= now
                             && (!i.PromoLimit.HasValue || i.SoldPromoCount < i.PromoLimit.Value))
                    .Select(i => i.ProductId)
                    .Distinct()
                    .ToList();

                query = query.Where(p => activePromoIds.Contains(p.ProductId));
            }

            if (isNew == true)
                query = query.Where(p => p.IsNew);

            int pageSize = 12;
            int pageNumber = (page.HasValue && page.Value > 0) ? page.Value : 1;
            int totalItems;
            int totalPages;
            List<Product> products;

            // Nếu lọc theo khoảng giá hoặc sắp xếp theo giá -> tính giá khuyến mãi động trước khi lọc/sắp xếp
            if (minPrice.HasValue || maxPrice.HasValue || currentSort == "price_asc" || currentSort == "price_desc")
            {
                var candidates = query.ToList();
                PricingService.ApplyDynamicPricesForDisplay(db, candidates);

                IEnumerable<Product> filtered = candidates;
                if (minPrice.HasValue)
                    filtered = filtered.Where(p => (p.DiscountPrice ?? p.Price) >= minPrice.Value);
                if (maxPrice.HasValue)
                    filtered = filtered.Where(p => (p.DiscountPrice ?? p.Price) <= maxPrice.Value);

                if (currentSort == "price_asc")
                    filtered = filtered.OrderBy(p => p.DiscountPrice ?? p.Price).ThenByDescending(p => p.ProductId);
                else if (currentSort == "price_desc")
                    filtered = filtered.OrderByDescending(p => p.DiscountPrice ?? p.Price).ThenByDescending(p => p.ProductId);
                else if (currentSort == "name_asc")
                    filtered = filtered.OrderBy(p => p.Name);
                else if (currentSort == "name_desc")
                    filtered = filtered.OrderByDescending(p => p.Name);
                else
                    filtered = filtered.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.ProductId);

                var finalList = filtered.ToList();
                totalItems = finalList.Count;
                totalPages = (int)Math.Ceiling((double)totalItems / pageSize);
                if (totalPages > 0 && pageNumber > totalPages) pageNumber = totalPages;

                products = finalList.Skip((pageNumber - 1) * pageSize).Take(pageSize).ToList();
            }
            else
            {
                query = ProductSorting.Apply(query, currentSort);
                totalItems = query.Count();
                totalPages = (int)Math.Ceiling((double)totalItems / pageSize);
                if (totalPages > 0 && pageNumber > totalPages) pageNumber = totalPages;

                products = query.Skip((pageNumber - 1) * pageSize).Take(pageSize).ToList();
                PricingService.ApplyDynamicPricesForDisplay(db, products);
            }

            // Đếm số sản phẩm theo từng danh mục cấp 1 (gồm cả con) và cấp 2
            var directCounts = db.Products
                .Where(p => p.IsActive)
                .GroupBy(p => p.CategoryId)
                .ToDictionary(g => g.Key, g => g.Count());

            var categoryCounts = new Dictionary<int, int>();
            foreach (var cat in allCategories)
            {
                if (cat.ParentId == null)
                {
                    int sum = directCounts.ContainsKey(cat.CategoryId) ? directCounts[cat.CategoryId] : 0;
                    foreach (var ch in allCategories.Where(c => c.ParentId == cat.CategoryId))
                    {
                        if (directCounts.ContainsKey(ch.CategoryId))
                            sum += directCounts[ch.CategoryId];
                    }
                    categoryCounts[cat.CategoryId] = sum;
                }
                else
                {
                    categoryCounts[cat.CategoryId] = directCounts.ContainsKey(cat.CategoryId) ? directCounts[cat.CategoryId] : 0;
                }
            }

            ViewBag.AllCategories = allCategories;
            ViewBag.CategoryProductCounts = categoryCounts;
            ViewBag.CurrentCategory = activeCategory;
            ViewBag.ParentCategoryId = resolvedParentId;
            ViewBag.CategoryId = categoryId;
            ViewBag.EffectiveCategoryId = effectiveCategoryId;
            ViewBag.Keyword = term;
            ViewBag.Sort = currentSort;
            ViewBag.Gender = cleanGender;
            ViewBag.MinPrice = minPrice;
            ViewBag.MaxPrice = maxPrice;
            ViewBag.OnSale = onSale == true;
            ViewBag.IsNew = isNew == true;
            ViewBag.Filter = filter;
            ViewBag.TotalItems = totalItems;
            ViewBag.TotalPages = totalPages;
            ViewBag.CurrentPage = pageNumber;

            return View(products);
        }

        public ActionResult Details(int? id)
        {
            if (!id.HasValue) return HttpNotFound();

            var product = db.Products
                .Include(p => p.Category)
                .Include("ProductVariants.ProductSize")
                .Include("ProductVariants.ProductColor")
                .Include("ProductStyles")
                .FirstOrDefault(p => p.ProductId == id.Value && p.IsActive);

            if (product == null) return HttpNotFound();

            Category parentCategory = null;
            if (product.Category != null && product.Category.ParentId.HasValue)
            {
                parentCategory = db.Categories.FirstOrDefault(c => c.CategoryId == product.Category.ParentId.Value);
            }

            var relatedProducts = db.Products
                .Include(p => p.Category)
                .Where(p => p.IsActive && p.CategoryId == product.CategoryId && p.ProductId != product.ProductId)
                .OrderByDescending(p => p.IsFeatured)
                .ThenByDescending(p => p.CreatedAt)
                .Take(4)
                .ToList();

            if (relatedProducts.Count < 4 && product.Category != null)
            {
                int rootCatId = product.Category.ParentId ?? product.CategoryId;
                var siblingIds = db.Categories
                    .Where(c => c.IsActive && (c.CategoryId == rootCatId || c.ParentId == rootCatId))
                    .Select(c => c.CategoryId)
                    .ToList();

                var excludeIds = relatedProducts.Select(r => r.ProductId).Concat(new[] { product.ProductId }).ToList();
                relatedProducts.AddRange(db.Products
                    .Include(p => p.Category)
                    .Where(p => p.IsActive && siblingIds.Contains(p.CategoryId) && !excludeIds.Contains(p.ProductId))
                    .OrderByDescending(p => p.CreatedAt)
                    .Take(4 - relatedProducts.Count)
                    .ToList());
            }

            var priceInfo = PricingService.ResolvePrice(db, product);
            product.DiscountPrice = priceInfo.HasPromotion ? (decimal?)priceInfo.FinalPrice : null;
            PricingService.ApplyDynamicPricesForDisplay(db, relatedProducts);

            ViewBag.PriceInfo = priceInfo;
            ViewBag.ParentCategory = parentCategory;
            ViewBag.RelatedProducts = relatedProducts;
            return View(product);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}