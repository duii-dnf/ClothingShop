using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Web.Mvc;
using ClothingShop.Models;
using ClothingShop.ViewModels;
using Newtonsoft.Json;

namespace ClothingShop.Areas.Admin.Controllers
{
    public class InventoryReportController : AdminBaseController
    {
        private readonly ClothingShopDBEntities db = new ClothingShopDBEntities();

        // GET: Admin/InventoryReport
        // Thống kê tồn kho: Tồn đầu kỳ, Tồn giữa kỳ, Nhập/Xuất trong kỳ, Tồn cuối kỳ (có phân trang 10 SP/trang)
        public ActionResult Index(DateTime? fromDate, DateTime? toDate, int? categoryId = null, string keyword = null, string stockStatus = null, int page = 1)
        {
            const int pageSize = 10;
            if (page < 1) page = 1;

            DateTime endDate = (toDate ?? DateTime.Today).Date;
            DateTime startDate = (fromDate ?? new DateTime(endDate.Year, endDate.Month, 1)).Date;
            if (startDate > endDate)
            {
                DateTime tmp = startDate;
                startDate = endDate;
                endDate = tmp;
            }

            int totalDays = (endDate - startDate).Days;
            DateTime midDate = startDate.AddDays(totalDays / 2);

            DateTime startInclusive = startDate;
            DateTime midExclusive = midDate.AddDays(1);
            DateTime endExclusive = endDate.AddDays(1);

            var allCategories = db.Categories.Where(c => c.IsActive).OrderBy(c => c.CategoryId).ToList();

            var productQuery = db.Products
                .Include(p => p.Category)
                .Where(p => p.IsActive);

            if (categoryId.HasValue)
            {
                var catIds = allCategories
                    .Where(c => c.CategoryId == categoryId.Value || c.ParentId == categoryId.Value)
                    .Select(c => c.CategoryId)
                    .ToList();
                productQuery = productQuery.Where(p => catIds.Contains(p.CategoryId));
            }

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string kw = keyword.Trim();
                productQuery = productQuery.Where(p => p.Name.Contains(kw));
                ViewBag.Keyword = kw;
            }

            var products = productQuery.OrderBy(p => p.ProductId).ToList();
            var productIds = products.Select(p => p.ProductId).ToList();

            var logsFromStart = db.InventoryLogs
                .Where(l => productIds.Contains(l.ProductId) && l.CreatedAt >= startInclusive)
                .ToList()
                .GroupBy(l => l.ProductId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var rows = new List<InventoryReportItemVM>();

            foreach (var p in products)
            {
                var pLogs = logsFromStart.ContainsKey(p.ProductId)
                    ? logsFromStart[p.ProductId]
                    : new List<InventoryLog>();

                int netAfterEnd = pLogs
                    .Where(l => l.CreatedAt >= endExclusive)
                    .Sum(l => l.QuantityChange);

                int closingStock = Math.Max(0, p.Stock - netAfterEnd);

                var periodLogs = pLogs
                    .Where(l => l.CreatedAt >= startInclusive && l.CreatedAt < endExclusive)
                    .ToList();

                int importInPeriod = periodLogs
                    .Where(l => l.QuantityChange > 0)
                    .Sum(l => l.QuantityChange);

                int exportInPeriod = periodLogs
                    .Where(l => l.QuantityChange < 0)
                    .Sum(l => -l.QuantityChange);

                int openingStock = Math.Max(0, closingStock - (importInPeriod - exportInPeriod));

                int netUpToMid = periodLogs
                    .Where(l => l.CreatedAt < midExclusive)
                    .Sum(l => l.QuantityChange);

                int midStock = Math.Max(0, openingStock + netUpToMid);

                decimal effectivePrice = (p.DiscountPrice.HasValue && p.DiscountPrice.Value < p.Price)
                    ? p.DiscountPrice.Value
                    : p.Price;

                rows.Add(new InventoryReportItemVM
                {
                    ProductId = p.ProductId,
                    ProductName = p.Name,
                    CategoryName = p.Category != null ? p.Category.Name : "-",
                    UnitPrice = effectivePrice,
                    OpeningStock = openingStock,
                    ImportInPeriod = importInPeriod,
                    ExportInPeriod = exportInPeriod,
                    MidStock = midStock,
                    ClosingStock = closingStock,
                    CurrentStock = p.Stock
                });
            }

            if (!string.IsNullOrWhiteSpace(stockStatus))
            {
                if (stockStatus == "out")
                    rows = rows.Where(r => r.ClosingStock <= 0).ToList();
                else if (stockStatus == "low")
                    rows = rows.Where(r => r.ClosingStock > 0 && r.ClosingStock <= 5).ToList();
                else if (stockStatus == "ok")
                    rows = rows.Where(r => r.ClosingStock > 5).ToList();
            }

            // Tổng hợp KPI toàn kho (tính trên toàn bộ danh sách đã lọc, trước khi phân trang)
            ViewBag.FromDate = startDate;
            ViewBag.MidDate = midDate;
            ViewBag.ToDate = endDate;
            ViewBag.CategoryId = categoryId;
            ViewBag.StockStatus = stockStatus;
            ViewBag.Categories = allCategories;

            ViewBag.TotalOpening = rows.Sum(r => r.OpeningStock);
            ViewBag.TotalMid = rows.Sum(r => r.MidStock);
            ViewBag.TotalClosing = rows.Sum(r => r.ClosingStock);
            ViewBag.TotalImport = rows.Sum(r => r.ImportInPeriod);
            ViewBag.TotalExport = rows.Sum(r => r.ExportInPeriod);
            ViewBag.TotalClosingValue = rows.Sum(r => r.ClosingValue);
            ViewBag.OutOfStockCount = rows.Count(r => r.ClosingStock <= 0);
            ViewBag.LowStockCount = rows.Count(r => r.ClosingStock > 0 && r.ClosingStock <= 5);

            // Biểu đồ Top 8 sản phẩm có tồn cuối cao nhất
            var chartRows = rows.OrderByDescending(r => r.ClosingStock).Take(8).ToList();
            ViewBag.ChartNamesJson = JsonConvert.SerializeObject(chartRows.Select(r => r.ProductName.Length > 22 ? r.ProductName.Substring(0, 22) + "..." : r.ProductName).ToList());
            ViewBag.ChartOpeningJson = JsonConvert.SerializeObject(chartRows.Select(r => r.OpeningStock).ToList());
            ViewBag.ChartMidJson = JsonConvert.SerializeObject(chartRows.Select(r => r.MidStock).ToList());
            ViewBag.ChartClosingJson = JsonConvert.SerializeObject(chartRows.Select(r => r.ClosingStock).ToList());

            // Phân trang (10 SP/trang)
            int totalCount = rows.Count;
            int totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
            if (totalPages < 1) totalPages = 1;
            if (page > totalPages) page = totalPages;

            ViewBag.CurrentPage = page;
            ViewBag.TotalPages = totalPages;
            ViewBag.TotalCount = totalCount;
            ViewBag.PageSize = pageSize;

            var pagedRows = rows
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            return View(pagedRows);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}