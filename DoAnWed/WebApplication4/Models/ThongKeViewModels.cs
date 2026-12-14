using System;
using System.Collections.Generic;

namespace WebApplication4.Models
{
    public class DongDoanhThu
    {
        public string Ky { get; set; }
        public int SoDon { get; set; }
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
        public int SoDonGhiNhan { get; set; }
        public decimal DoanhThuTatCa { get; set; }
        public decimal DoanhThuTuanNay { get; set; }
        public DateTime DauTuan { get; set; }
        public string Nhom { get; set; }
        public bool HasError { get; set; }
        public string ErrorMessage { get; set; }
        public List<DongDoanhThu> CacKy { get; set; } = new List<DongDoanhThu>();
    }
}
