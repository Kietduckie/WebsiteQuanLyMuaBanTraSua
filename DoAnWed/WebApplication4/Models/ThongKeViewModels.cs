using System;
using System.Collections.Generic;

namespace WebApplication4.Models
{
    public class ThongKeDoanhThuTheoNgayItem
    {
        public DateTime Ngay { get; set; }
        public int SoDon { get; set; }
        public int SoDonHoanThanh { get; set; }
        public decimal DoanhThu { get; set; }
    }

    public class ThongKeDoanhThuViewModel
    {
        public string TuNgayInput { get; set; }
        public string DenNgayInput { get; set; }
        public DateTime? TuNgay { get; set; }
        public DateTime? DenNgay { get; set; }
        public int TongSoDon { get; set; }
        public int SoDonHoanThanh { get; set; }
        public decimal TongDoanhThu { get; set; }
        public bool HasError { get; set; }
        public string ErrorMessage { get; set; }
        public List<ThongKeDoanhThuTheoNgayItem> DoanhThuTheoNgay { get; set; } = new List<ThongKeDoanhThuTheoNgayItem>();
    }
}
