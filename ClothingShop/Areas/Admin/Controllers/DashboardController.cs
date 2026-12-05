using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Web.Mvc;
using ClothingShop.Filters;
using ClothingShop.Models;
using Newtonsoft.Json;

namespace ClothingShop.Areas.Admin.Controllers
{
    [AdminAuthorize(Roles = AppRoles.Admin)]
    public class DashboardController : AdminBaseController
    {
        private ClothingShopDBEntities db = new ClothingShopDBEntities();

        // GET: Admin/Dashboard
        public ActionResult Index(
            string filterMode = "all",
            DateTime? selectedDate = null,
            int? selectedMonth = null,
            int? selectedYear = null,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            string status = null)
        {
            var ordersQuery = db.Orders.AsQueryable();
            var importsQuery = db.ImportReceipts.AsQueryable();

            // Chuẩn hóa chế độ lọc: all | day | month | year | range
            if (string.IsNullOrWhiteSpace(filterMode))
                filterMode = "all";

            if (filterMode == "all" && (fromDate.HasValue || toDate.HasValue))
                filterMode = "range";

            DateTime today = DateTime.Today;
            DateTime chosenDate = (selectedDate ?? today).Date;
            int chosenMonth = (selectedMonth.HasValue && selectedMonth.Value >= 1 && selectedMonth.Value <= 12)
                ? selectedMonth.Value
                : today.Month;
            int chosenYear = (selectedYear.HasValue && selectedYear.Value >= 2000 && selectedYear.Value <= 2100)
                ? selectedYear.Value
                : today.Year;

            DateTime? rangeStart = null;
            DateTime? rangeEndExclusive = null;
            string periodLabel = "Tất cả thời gian";

            switch (filterMode)
            {
                case "day":
                    rangeStart = chosenDate;
                    rangeEndExclusive = chosenDate.AddDays(1);
                    periodLabel = "Ngày " + chosenDate.ToString("dd/MM/yyyy");
                    break;

                case "month":
                    rangeStart = new DateTime(chosenYear, chosenMonth, 1);
                    rangeEndExclusive = rangeStart.Value.AddMonths(1);
                    periodLabel = $"Tháng {chosenMonth:00}/{chosenYear}";
                    break;

                case "year":
                    rangeStart = new DateTime(chosenYear, 1, 1);
                    rangeEndExclusive = new DateTime(chosenYear + 1, 1, 1);
                    periodLabel = $"Năm {chosenYear}";
                    break;

                case "range":
                    if (fromDate.HasValue)
                        rangeStart = fromDate.Value.Date;
                    if (toDate.HasValue)
                        rangeEndExclusive = toDate.Value.Date.AddDays(1);

                    if (fromDate.HasValue && toDate.HasValue)
                        periodLabel = $"Từ {fromDate.Value:dd/MM/yyyy} đến {toDate.Value:dd/MM/yyyy}";
                    else if (fromDate.HasValue)
                        periodLabel = $"Từ {fromDate.Value:dd/MM/yyyy} đến nay";
                    else if (toDate.HasValue)
                        periodLabel = $"Đến {toDate.Value:dd/MM/yyyy}";
                    break;
            }

            if (rangeStart.HasValue)
            {
                ordersQuery = ordersQuery.Where(o => o.OrderDate >= rangeStart.Value);
                importsQuery = importsQuery.Where(r => r.CreatedAt >= rangeStart.Value);
            }

            if (rangeEndExclusive.HasValue)
            {
                ordersQuery = ordersQuery.Where(o => o.OrderDate < rangeEndExclusive.Value);
                importsQuery = importsQuery.Where(r => r.CreatedAt < rangeEndExclusive.Value);
            }

            var ordersList = ordersQuery
                .Include(o => o.User)
                .Include(o => o.Coupon)
                .Include("OrderDetails.Product.Category")
                .ToList();
            var importsList = importsQuery.ToList();

            // 1. KPI cốt lõi & Tổng hợp tài chính chi tiết
            var paidCompletedOrders = ordersList
                .Where(o => o.Status == OrderStatus.Completed && o.PaymentStatus == "Paid")
                .ToList();

            decimal revenue = paidCompletedOrders.Sum(o => o.TotalAmount);
            decimal revenueSubtotal = paidCompletedOrders.Sum(o => o.Subtotal);
            decimal revenueShipping = paidCompletedOrders.Sum(o => o.ShippingFee);
            decimal revenueDiscount = paidCompletedOrders.Sum(o => o.DiscountAmount);

            decimal allActiveOrdersTotal = ordersList
                .Where(o => o.Status != OrderStatus.Cancelled)
                .Sum(o => o.TotalAmount);

            decimal refundedAmount = ordersList
                .Where(o => o.Status == OrderStatus.Cancelled && o.PaymentStatus == "Refunded")
                .Sum(o => o.TotalAmount);
            int refundedCount = ordersList
                .Count(o => o.Status == OrderStatus.Cancelled && o.PaymentStatus == "Refunded");

            int donChoXacNhan = ordersList.Count(o => o.Status == OrderStatus.Pending
                && (o.Note == null || !o.Note.Contains("[YÊU CẦU HỦY")));
            int donYeuCauHuy = ordersList.Count(o => o.Status == OrderStatus.Pending
                && o.Note != null && o.Note.Contains("[YÊU CẦU HỦY"));
            int donDaXacNhan = ordersList.Count(o => o.Status == OrderStatus.Confirmed);
            int donDangGiao = ordersList.Count(o => o.Status == OrderStatus.Shipping);
            int donHoanThanh = ordersList.Count(o => o.Status == OrderStatus.Completed);
            int donDaHuy = ordersList.Count(o => o.Status == OrderStatus.Cancelled);

            var approvedImportsInPeriod = importsList
                .Where(r => r.Status == ImportReceiptStatus.Approved)
                .ToList();

            ViewBag.TongDoanhThu = revenue;
            ViewBag.TongTienHangThucThu = revenueSubtotal;
            ViewBag.TongPhiShipThucThu = revenueShipping;
            ViewBag.TongGiamGiaThucThu = revenueDiscount;
            ViewBag.TongGiaTriDonHopLe = allActiveOrdersTotal;
            ViewBag.TongTienDaHoan = refundedAmount;
            ViewBag.DonDaHoanTien = refundedCount;
            ViewBag.TongDonHang = ordersList.Count;
            ViewBag.DonChoXacNhan = donChoXacNhan;
            ViewBag.DonYeuCauHuy = donYeuCauHuy;
            ViewBag.DonDaXacNhan = donDaXacNhan;
            ViewBag.DonDangGiao = donDangGiao;
            ViewBag.DonHoanThanh = donHoanThanh;
            ViewBag.DonDaHuy = donDaHuy;

            ViewBag.TongSanPham = db.Products.Count(p => p.IsActive);
            ViewBag.TongKhachHang = db.Users.Count(u => u.Role == AppRoles.Customer);
            ViewBag.TongNhaCungCap = db.Suppliers.Count(s => s.IsActive);

            ViewBag.PhieuNhapChoDuyet = db.ImportReceipts.Count(r => r.Status == ImportReceiptStatus.Pending);
            ViewBag.TongChiNhapHang = approvedImportsInPeriod.Sum(r => r.TotalAmount);
            ViewBag.PhieuNhapDaDuyet = approvedImportsInPeriod.Count;

            // 2. Biểu đồ Doanh thu vs Chi nhập kho (tự gộp theo 12 tháng nếu lọc theo Năm, ngược lại theo Ngày)
            if (filterMode == "year")
            {
                var labels = new List<string>();
                var revSeries = new List<decimal>();
                var impSeries = new List<decimal>();

                for (int m = 1; m <= 12; m++)
                {
                    labels.Add($"Thg {m:00}");
                    revSeries.Add(paidCompletedOrders
                        .Where(o => o.OrderDate.Month == m)
                        .Sum(o => o.TotalAmount));
                    impSeries.Add(approvedImportsInPeriod
                        .Where(r => r.CreatedAt.Month == m)
                        .Sum(r => r.TotalAmount));
                }

                ViewBag.ChartTimeTitle = $"Biểu đồ Doanh thu & Chi nhập kho theo tháng (Năm {chosenYear})";
                ViewBag.ChartDatesJson = JsonConvert.SerializeObject(labels);
                ViewBag.ChartRevenueJson = JsonConvert.SerializeObject(revSeries);
                ViewBag.ChartImportJson = JsonConvert.SerializeObject(impSeries);
            }
            else
            {
                var revenueByDate = paidCompletedOrders
                    .GroupBy(o => o.OrderDate.Date)
                    .ToDictionary(g => g.Key, g => g.Sum(x => x.TotalAmount));

                var importByDate = approvedImportsInPeriod
                    .GroupBy(r => r.CreatedAt.Date)
                    .ToDictionary(g => g.Key, g => g.Sum(x => x.TotalAmount));

                var allDates = revenueByDate.Keys
                    .Union(importByDate.Keys)
                    .OrderBy(d => d)
                    .ToList();

                if (!allDates.Any())
                {
                    allDates.Add(filterMode == "day" ? chosenDate : today);
                }

                ViewBag.ChartTimeTitle = "Biểu đồ Doanh thu & Chi nhập kho theo ngày";
                ViewBag.ChartDatesJson = JsonConvert.SerializeObject(allDates.Select(d => d.ToString("dd/MM")).ToList());
                ViewBag.ChartRevenueJson = JsonConvert.SerializeObject(allDates.Select(d => revenueByDate.ContainsKey(d) ? revenueByDate[d] : 0m).ToList());
                ViewBag.ChartImportJson = JsonConvert.SerializeObject(allDates.Select(d => importByDate.ContainsKey(d) ? importByDate[d] : 0m).ToList());
            }

            // 3. Biểu đồ tròn Tỷ lệ trạng thái đơn hàng
            ViewBag.ChartStatusLabelsJson = JsonConvert.SerializeObject(new[]
            {
                "Chờ xác nhận", "Yêu cầu hủy", "Đã xác nhận", "Đang giao", "Hoàn thành", "Đã hủy"
            });
            ViewBag.ChartStatusValuesJson = JsonConvert.SerializeObject(new[]
            {
                donChoXacNhan, donYeuCauHuy, donDaXacNhan, donDangGiao, donHoanThanh, donDaHuy
            });

            // 4. Chi tiết sản phẩm đã bán trong kỳ (tính từ đơn Hoàn thành & Đã thanh toán để khớp 100% doanh thu thực thu)
            var soldProducts = paidCompletedOrders
                .SelectMany(o => o.OrderDetails)
                .GroupBy(d => new
                {
                    d.ProductId,
                    ProductName = d.Product != null ? d.Product.Name : ("SP #" + d.ProductId),
                    CategoryName = (d.Product != null && d.Product.Category != null) ? d.Product.Category.Name : "-"
                })
                .Select(g => new SoldProductStatVM
                {
                    ProductId = g.Key.ProductId,
                    ProductName = g.Key.ProductName,
                    CategoryName = g.Key.CategoryName,
                    OrderCount = g.Select(x => x.OrderId).Distinct().Count(),
                    QuantitySold = g.Sum(x => x.Quantity),
                    Revenue = g.Sum(x => x.UnitPrice * x.Quantity)
                })
                .OrderByDescending(x => x.QuantitySold)
                .ThenByDescending(x => x.Revenue)
                .ToList();

            ViewBag.SoldProducts = soldProducts;

            var top5 = soldProducts.Take(5).ToList();
            ViewBag.ChartTopNamesJson = JsonConvert.SerializeObject(top5.Select(x => x.ProductName).ToList());
            ViewBag.ChartTopQtyJson = JsonConvert.SerializeObject(top5.Select(x => x.QuantitySold).ToList());

            // Danh sách năm có dữ liệu cho dropdown lọc Tháng / Năm
            var years = db.Orders.Select(o => o.OrderDate.Year)
                .Union(db.ImportReceipts.Select(r => r.CreatedAt.Year))
                .ToList();
            if (!years.Contains(today.Year)) years.Add(today.Year);
            if (!years.Contains(chosenYear)) years.Add(chosenYear);

            ViewBag.AvailableYears = years.Distinct().OrderByDescending(y => y).ToList();
            ViewBag.FilterMode = filterMode;
            ViewBag.SelectedDate = chosenDate;
            ViewBag.SelectedMonth = chosenMonth;
            ViewBag.SelectedYear = chosenYear;
            ViewBag.FromDate = fromDate;
            ViewBag.ToDate = toDate;
            ViewBag.StatusFilter = status;
            ViewBag.PeriodLabel = periodLabel;

            IEnumerable<Order> detailedOrders = ordersList.OrderByDescending(o => o.OrderDate);
            if (!string.IsNullOrWhiteSpace(status))
            {
                detailedOrders = detailedOrders.Where(o => o.Status == status);
            }

            return View(detailedOrders.ToList());
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }

    public class SoldProductStatVM
    {
        public int ProductId { get; set; }
        public string ProductName { get; set; }
        public string CategoryName { get; set; }
        public int OrderCount { get; set; }
        public int QuantitySold { get; set; }
        public decimal Revenue { get; set; }
    }
}