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
        public ActionResult Index(DateTime? fromDate, DateTime? toDate, string status = null)
        {
            var ordersQuery = db.Orders.AsQueryable();
            var importsQuery = db.ImportReceipts.AsQueryable();

            if (fromDate.HasValue)
            {
                ordersQuery = ordersQuery.Where(o => o.OrderDate >= fromDate.Value);
                importsQuery = importsQuery.Where(r => r.CreatedAt >= fromDate.Value);
            }

            if (toDate.HasValue)
            {
                DateTime end = toDate.Value.Date.AddDays(1);
                ordersQuery = ordersQuery.Where(o => o.OrderDate < end);
                importsQuery = importsQuery.Where(r => r.CreatedAt < end);
            }

            var ordersList = ordersQuery
                .Include(o => o.User)
                .Include(o => o.Coupon)
                .Include("OrderDetails.Product")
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
            ViewBag.TongChiNhapHang = importsList
                .Where(r => r.Status == ImportReceiptStatus.Approved)
                .Sum(r => r.TotalAmount);
            ViewBag.CongNoNCC = db.ImportReceipts
                .Where(r => r.Status == ImportReceiptStatus.Approved)
                .Sum(r => (decimal?)(r.TotalAmount - r.PaidAmount)) ?? 0m;

            // 2. Dữ liệu biểu đồ Doanh thu vs Chi nhập kho theo ngày (server-side JSON, 0 AJAX)
            var revenueByDate = ordersList
                .Where(o => o.Status == OrderStatus.Completed && o.PaymentStatus == "Paid")
                .GroupBy(o => o.OrderDate.Date)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.TotalAmount));

            var importByDate = importsList
                .Where(r => r.Status == ImportReceiptStatus.Approved)
                .GroupBy(r => r.CreatedAt.Date)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.TotalAmount));

            var allDates = revenueByDate.Keys
                .Union(importByDate.Keys)
                .OrderBy(d => d)
                .ToList();

            if (!allDates.Any())
            {
                allDates.Add(DateTime.Today);
            }

            ViewBag.ChartDatesJson = JsonConvert.SerializeObject(allDates.Select(d => d.ToString("dd/MM")).ToList());
            ViewBag.ChartRevenueJson = JsonConvert.SerializeObject(allDates.Select(d => revenueByDate.ContainsKey(d) ? revenueByDate[d] : 0m).ToList());
            ViewBag.ChartImportJson = JsonConvert.SerializeObject(allDates.Select(d => importByDate.ContainsKey(d) ? importByDate[d] : 0m).ToList());

            // 3. Dữ liệu biểu đồ tròn Tỷ lệ trạng thái đơn hàng
            ViewBag.ChartStatusLabelsJson = JsonConvert.SerializeObject(new[]
            {
                "Chờ xác nhận", "Yêu cầu hủy", "Đã xác nhận", "Đang giao", "Hoàn thành", "Đã hủy"
            });
            ViewBag.ChartStatusValuesJson = JsonConvert.SerializeObject(new[]
            {
                donChoXacNhan, donYeuCauHuy, donDaXacNhan, donDangGiao, donHoanThanh, donDaHuy
            });

            // 4. Dữ liệu biểu đồ Top 5 sản phẩm bán chạy nhất
            var validOrderIds = ordersList
                .Where(o => o.Status != OrderStatus.Cancelled)
                .Select(o => o.OrderId)
                .ToList();

            var topProducts = db.OrderDetails
                .Include(od => od.Product)
                .Where(od => validOrderIds.Contains(od.OrderId))
                .GroupBy(od => od.Product.Name)
                .Select(g => new
                {
                    Name = g.Key,
                    Qty = g.Sum(x => x.Quantity)
                })
                .OrderByDescending(x => x.Qty)
                .Take(5)
                .ToList();

            ViewBag.ChartTopNamesJson = JsonConvert.SerializeObject(topProducts.Select(x => x.Name).ToList());
            ViewBag.ChartTopQtyJson = JsonConvert.SerializeObject(topProducts.Select(x => x.Qty).ToList());

            ViewBag.FromDate = fromDate;
            ViewBag.ToDate = toDate;
            ViewBag.StatusFilter = status;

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
}
