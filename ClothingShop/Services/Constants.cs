using System;
using System.Collections.Generic;
using System.Linq;
using System.Web;

namespace ClothingShop.Models
{
    public static class AppRoles
    {
        public const string Admin = "Admin";
        public const string Staff = "Staff";
        public const string Customer = "Customer";
    }

    public static class OrderStatus
    {
        public const string Pending = "Pending";       // Chờ xác nhận
        public const string Confirmed = "Confirmed";   // Đã xác nhận
        public const string Shipping = "Shipping";     // Đang giao
        public const string Completed = "Completed";   // Hoàn thành (tính doanh thu)
        public const string Cancelled = "Cancelled";   // Đã hủy

        public static readonly string[] All = new[]
        {
            Pending, Confirmed, Shipping, Completed, Cancelled
        };
    }

    public static class PaymentMethods
    {
        public const string COD = "COD";
        public const string BankTransfer = "Chuyển khoản";
    }

    public static class ImportReceiptStatus
    {
        public const string Pending = "Pending";
        public const string Approved = "Approved";
        public const string Rejected = "Rejected";

        public static readonly string[] All = new[] { Pending, Approved, Rejected };
    }

    public static class PayableStatuses
    {
        public const string Unpaid = "Unpaid";
        public const string Partial = "Partial";
        public const string Paid = "Paid";
    }
}