using System;

namespace ClothingShop.ViewModels
{
    public class InventoryReportItemVM
    {
        public int ProductId { get; set; }
        public string ProductName { get; set; }
        public string CategoryName { get; set; }
        public decimal UnitPrice { get; set; }

        /// <summary>Tồn đầu kỳ (tại 00:00 ngày bắt đầu).</summary>
        public int OpeningStock { get; set; }

        /// <summary>Tổng số lượng nhập / hoàn kho trong kỳ (+).</summary>
        public int ImportInPeriod { get; set; }

        /// <summary>Tổng số lượng xuất bán / giảm kho trong kỳ (-).</summary>
        public int ExportInPeriod { get; set; }

        /// <summary>Tồn giữa kỳ (tại đúng mốc ngày giữa khoảng thời gian thống kê).</summary>
        public int MidStock { get; set; }

        /// <summary>Tồn cuối kỳ (tại 23:59:59 ngày kết thúc).</summary>
        public int ClosingStock { get; set; }

        /// <summary>Tồn kho thực tế hiện tại trong hệ thống.</summary>
        public int CurrentStock { get; set; }

        public decimal ClosingValue => ClosingStock * UnitPrice;
    }
}
