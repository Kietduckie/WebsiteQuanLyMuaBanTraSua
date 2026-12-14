using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Web.Mvc;
using WebApplication4.Helpers;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    public class ThongKeController : AdminBaseController
    {
        // Hiển thị tổng quan, biểu đồ và bảng doanh thu theo khoảng ngày đang chọn.
        [HttpGet]
        [ActionName("Index")]
        public ActionResult TongQuan(string tuNgay, string denNgay, string nhom)
        {
            DateTime bayGio = DateTime.Now;
            var vm = TaoBaoCao(tuNgay, denNgay, nhom, bayGio, out var donCoDoanhThu);
            if (vm.HasError) return View("Index", vm);

            DateTime dauTuan = LayDauTuan(bayGio);
            var tong = LayDonCoDoanhThu(bayGio).GroupBy(o => 1).Select(g => new
            {
                TatCa = g.Sum(o => o.Total),
                TrongTuan = g.Sum(o => o.GhiNhanLuc >= dauTuan ? o.Total : 0m)
            }).SingleOrDefault();
            vm.DoanhThuTatCa = tong?.TatCa ?? 0m;
            vm.DoanhThuTuanNay = tong?.TrongTuan ?? 0m;
            vm.DauTuan = dauTuan;

            // Xác định thời điểm kết thúc tuần trước khi truy vấn SQL
            DateTime cuoiTuan = dauTuan.AddDays(7);

            // Biểu đồ tuần hiện tại: đủ 7 ngày, theo ngày ghi nhận doanh thu.
            var doanhThuTheoNgay = LayDonCoDoanhThu(bayGio)
                .Where(o => o.GhiNhanLuc >= dauTuan &&
                            o.GhiNhanLuc < cuoiTuan)
                .ToList().GroupBy(o => o.GhiNhanLuc.Value.Date).ToDictionary(g => g.Key, g => g.Sum(o => o.Total));
            var cacNgayTuan = Enumerable.Range(0, 7).Select(i => dauTuan.AddDays(i)).ToArray();
            ViewBag.BieuDoTuanNhan = cacNgayTuan.Select(d => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)).ToArray();
            ViewBag.BieuDoTuanTien = cacNgayTuan.Select(d => doanhThuTheoNgay.ContainsKey(d) ? doanhThuTheoNgay[d] : 0m).ToArray();

            DateTime start = vm.TuNgay.Value;
            DateTime end = vm.DenNgay.Value.AddDays(1);
            var donDaDat = db.orders.AsNoTracking()
                .Where(o => o.created_at >= start && o.created_at < end)
                .Select(o => new {
                    o.id,
                    o.receiver_name,
                    o.created_at,
                    o.total,
                    status = (o.status ?? "").Trim().ToLower()
                })
                .ToList();
            var donHoanThanh = donDaDat.Where(o => o.status == "completed").ToList();
            vm.TongSoDon = donDaDat.Count;
            vm.SoDonHoanThanh = donHoanThanh.Count;
            ViewBag.SoDonDaHuy = donDaDat.Count(o => o.status == "cancelled" || o.status == "canceled");
            ViewBag.SoDonDangXuLy = donDaDat.Count(o => o.status == "processing" || o.status == "confirmed"
                || o.status == "accepted" || o.status == "shipping");
            ViewBag.SoDonKhac = vm.TongSoDon - vm.SoDonHoanThanh - (int)ViewBag.SoDonDaHuy - (int)ViewBag.SoDonDangXuLy;
            ViewBag.GiaTriDonTrungBinh = donHoanThanh.Count == 0 ? 0m : donHoanThanh.Average(o => o.total);
            ViewBag.TyLeHoanThanh = vm.TongSoDon == 0 ? 0d : (double)vm.SoDonHoanThanh / vm.TongSoDon * 100;
            ViewBag.DonHangGanDay = db.orders.AsNoTracking()
                .Include(o => o.order_status_histories)
                .Where(o => o.created_at >= start && o.created_at < end)
                .OrderByDescending(o => o.created_at).ThenByDescending(o => o.id)
                .Take(5).ToList()
                .Select(o => Tuple.Create(o.id, o.receiver_name, o.created_at, o.total,
                    (o.status ?? "").Trim().ToLowerInvariant(), SePayService.GetPaymentDisplayStatus(o))).ToList();

            NapXepHang(donCoDoanhThu, start, end, bayGio);
            return View("Index", vm);
        }

        // Tải báo cáo UTF-8 theo cùng kỳ và cùng kiểu gộp với bảng doanh thu.
        [HttpGet]
        public ActionResult XuatBaoCao(string tuNgay, string denNgay, string nhom)
        {
            var vm = TaoBaoCao(tuNgay, denNgay, nhom, DateTime.Now, out _);
            if (vm.HasError) return View("Index", vm);

            string khoangTu = vm.TuNgay.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            string khoangDen = vm.DenNgay.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            string kieuGop = vm.Nhom == "tuan" ? "Tuần" : vm.Nhom == "thang" ? "Tháng" : "Ngày";
            var csv = new StringBuilder("Kỳ,Đơn ghi nhận doanh thu,Doanh thu VND,Từ ngày,Đến ngày,Gộp theo\r\n");
            foreach (var row in vm.CacKy)
            {
                csv.Append(row.Ky).Append(',').Append(row.SoDon)
                    .Append(',').Append(row.DoanhThu.ToString(CultureInfo.InvariantCulture))
                    .Append(',').Append(khoangTu).Append(',').Append(khoangDen).Append(',').AppendLine(kieuGop);
            }
            csv.Append("Tổng cộng,").Append(vm.SoDonGhiNhan)
                .Append(',').Append(vm.TongDoanhThu.ToString(CultureInfo.InvariantCulture))
                .Append(',').Append(khoangTu).Append(',').Append(khoangDen).Append(',').AppendLine(kieuGop);
            var utf8 = new UTF8Encoding(true);
            string tenTep = $"doanh-thu-{vm.TuNgay.Value:dd-MM-yyyy}_{vm.DenNgay.Value:dd-MM-yyyy}.csv";
            return File(utf8.GetPreamble().Concat(utf8.GetBytes(csv.ToString())).ToArray(), "text/csv", tenTep);
        }

        // Mở bản in báo cáo doanh thu A4 theo lựa chọn hiện tại.
        [HttpGet]
        public ActionResult InDoanhThu(string tuNgay, string denNgay, string nhom)
        {
            var vm = TaoBaoCao(tuNgay, denNgay, nhom, DateTime.Now, out var donCoDoanhThu);
            if (vm.HasError) return View("Index", vm);
            ViewBag.ChiTietDoanhThu = donCoDoanhThu
                .OrderBy(o => o.GhiNhanLuc).ThenBy(o => o.Id)
                .Select(o => Tuple.Create(o.Id, o.ReceiverName, o.GhiNhanLuc,
                    o.PaymentMethod, o.Total)).ToList();
            Response.Cache.SetNoStore();
            return View("InDoanhThu", vm);
        }

        // Mở hóa đơn dựa trên giá, món và tùy chọn đã lưu lúc khách đặt.
        [HttpGet]
        public ActionResult InHoaDon(int? id)
        {
            if (!id.HasValue) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            var don = db.orders.AsNoTracking().Include(o => o.order_items.Select(i => i.order_item_toppings))
                .FirstOrDefault(o => o.id == id.Value);
            if (don == null) return HttpNotFound();

            Response.Cache.SetNoStore();
            return View("InHoaDon", don);
        }

        // Kiểm tra khoảng ngày và tổng hợp doanh thu theo ngày, tuần hoặc tháng.
        private ThongKeDoanhThuViewModel TaoBaoCao(string tuNgay, string denNgay, string nhom, DateTime bayGio,
            out List<DonTinhDoanhThu> donCoDoanhThu)
        {
            var vm = new ThongKeDoanhThuViewModel
            {
                Nhom = nhom == "tuan" || nhom == "thang" ? nhom : "ngay",
                TuNgayInput = tuNgay,
                DenNgayInput = denNgay
            };
            donCoDoanhThu = new List<DonTinhDoanhThu>();
            DateTime start = bayGio.Date.AddDays(-29);
            DateTime end = bayGio.Date;

            bool coTuNgay = !string.IsNullOrWhiteSpace(tuNgay);
            bool coDenNgay = !string.IsNullOrWhiteSpace(denNgay);
            if ((coTuNgay && !DateInputHelper.TryParseDate(tuNgay, out start)) ||
                (coDenNgay && !DateInputHelper.TryParseDate(denNgay, out end)))
            {
                vm.HasError = true;
                vm.ErrorMessage = "Định dạng ngày không hợp lệ. Vui lòng chọn lại.";
                return vm;
            }
            if (!coTuNgay && coDenNgay) start = end.AddDays(-Math.Min(29, end.Date.Subtract(DateTime.MinValue.Date).Days));
            if (coTuNgay && !coDenNgay) end = start;
            vm.TuNgayInput = start.ToString(DateInputHelper.DinhDangNgay, CultureInfo.InvariantCulture);
            vm.DenNgayInput = end.ToString(DateInputHelper.DinhDangNgay, CultureInfo.InvariantCulture);
            vm.TuNgay = start.Date;
            vm.DenNgay = end.Date;

            if (start.Date > end.Date || end.Date == DateTime.MaxValue.Date || start.Year < 1753)
            {
                vm.HasError = true;
                vm.ErrorMessage = "Vui lòng chọn khoảng ngày hợp lệ với ngày kết thúc từ ngày bắt đầu trở đi.";
                return vm;
            }

            DateTime endExclusive = end.Date.AddDays(1);
            donCoDoanhThu = LayDonCoDoanhThu(bayGio)
                .Where(o => o.GhiNhanLuc >= start.Date && o.GhiNhanLuc < endExclusive).ToList();
            vm.CacKy = donCoDoanhThu.GroupBy(o => LayDauKy(o.GhiNhanLuc.Value, vm.Nhom))
                .OrderBy(g => g.Key)
                .Select(g => new DongDoanhThu
                {
                    Ky = HienThiKy(g.Key, vm.Nhom, start.Date, end.Date),
                    SoDon = g.Count(),
                    DoanhThu = g.Sum(o => o.Total)
                }).ToList();
            vm.SoDonGhiNhan = donCoDoanhThu.Count;
            vm.TongDoanhThu = donCoDoanhThu.Sum(o => o.Total);
            return vm;
        }

        // Lấy thời điểm ghi nhận từ xác nhận của khách với COD, hoặc lúc hoàn thành với đơn đã chuyển khoản.
        private IQueryable<DonTinhDoanhThu> LayDonCoDoanhThu(DateTime bayGio)
        {
            return db.orders.AsNoTracking()
                .Where(o => o.status.Trim().ToLower() == "completed")
                .Select(o => new
                {
                    Order = o,
                    IsCod = (o.payment_method ?? "").Trim().ToUpper() == "COD",
                    Payment = (o.payment_status ?? "").Trim().ToLower()
                })
                .Where(x => x.IsCod
                    ? x.Payment != "refunded" && x.Payment != "cancelled" && x.Payment != "canceled"
                    : x.Payment == "paid")
                .Select(x => new DonTinhDoanhThu
                {
                    Id = x.Order.id,
                    UserId = x.Order.user_id,
                    ReceiverName = x.Order.receiver_name,
                    PaymentMethod = x.Order.payment_method,
                    Total = x.Order.total,
                    GhiNhanLuc = x.IsCod
                        ? x.Order.order_status_histories.Where(h => h.changed_by == x.Order.user_id &&
                            h.note == OrderPaymentHelper.ReceiptNote && h.old_status == "completed" && h.new_status == "completed")
                            .Min(h => (DateTime?)h.changed_at)
                        : (x.Order.order_status_histories.Where(h => h.new_status == "completed" && h.old_status != "completed")
                            .Min(h => (DateTime?)h.changed_at))
                })
                .Where(x => x.GhiNhanLuc.HasValue && x.GhiNhanLuc <= bayGio);
        }

        // Tính bảng xếp hạng từ đúng các đơn đã ghi nhận doanh thu trong kỳ.
        private void NapXepHang(List<DonTinhDoanhThu> don, DateTime start, DateTime end, DateTime bayGio)
        {
            var topKhach = don.GroupBy(o => o.UserId)
                .Select(g => new { Id = g.Key, Sum = g.Sum(o => o.Total), Count = g.Count(), Name = g.OrderByDescending(o => o.Id).First().ReceiverName })
                .OrderByDescending(x => x.Sum).ThenBy(x => x.Id).Take(3).ToList();
            var khachIds = topKhach.Select(x => x.Id).ToArray();
            var tenKhach = db.users.Where(u => khachIds.Contains(u.id)).ToDictionary(u => u.id, u => u.name);
            ViewBag.TopKhachHang = topKhach.Select(x => Tuple.Create(
                x.Id, tenKhach.TryGetValue(x.Id, out var ten) ? ten : x.Name, x.Count, x.Sum)).ToList();

            var donTrongKy = LayDonCoDoanhThu(bayGio)
                .Where(o => o.GhiNhanLuc >= start && o.GhiNhanLuc < end);
            var monDaBan = (from mon in db.order_items
                            join tinh in donTrongKy on mon.order_id equals tinh.Id
                            group mon by mon.product_id into g
                            select new { Id = g.Key, SoLuong = g.Sum(x => x.quantity), Ten = g.Max(x => x.product_name_snapshot) })
                            .ToList();
            var topMon = monDaBan.OrderByDescending(x => x.SoLuong).ThenBy(x => x.Id).Take(3).ToList();
            var monIds = topMon.Select(x => x.Id).ToArray();
            var monHienTai = db.products.Where(p => monIds.Contains(p.id))
                .Select(p => new { p.id, p.name, p.image }).ToDictionary(p => p.id);
            ViewBag.TongMonDaBan = monDaBan.Sum(x => x.SoLuong);
            ViewBag.TopMonBanChay = topMon.Select(x => monHienTai.TryGetValue(x.Id, out var mon)
                ? Tuple.Create(x.Id, mon.name, x.SoLuong, mon.image)
                : Tuple.Create(x.Id, x.Ten, x.SoLuong, "")).ToList();
        }

        // Mỗi tuần bắt đầu vào thứ Hai theo giờ đang dùng để lưu lịch sử đơn.
        private static DateTime LayDauTuan(DateTime ngay)
        {
            return ngay.Date.AddDays(-(((int)ngay.DayOfWeek + 6) % 7));
        }

        // Xác định ngày bắt đầu của nhóm báo cáo chứa giao dịch.
        private static DateTime LayDauKy(DateTime ngay, string nhom)
        {
            if (nhom == "tuan") return LayDauTuan(ngay);
            if (nhom == "thang") return new DateTime(ngay.Year, ngay.Month, 1);
            return ngay.Date;
        }

        // Định dạng cùng một nhãn kỳ cho biểu đồ, báo cáo tải xuống và bản in.
        private static string HienThiKy(DateTime ngay, string nhom, DateTime tuNgay, DateTime denNgay)
        {
            string dauKy = ngay.ToString(DateInputHelper.DinhDangNgay, CultureInfo.InvariantCulture);
            if (nhom == "ngay") return dauKy;
            int soNgayTrongKy = nhom == "tuan" ? 7 : DateTime.DaysInMonth(ngay.Year, ngay.Month);
            DateTime dau = ngay < tuNgay ? tuNgay : ngay;
            DateTime cuoi = ngay.AddDays(Math.Min(soNgayTrongKy - 1, (denNgay - ngay).Days));
            return dau.ToString(DateInputHelper.DinhDangNgay, CultureInfo.InvariantCulture) + " – "
                + cuoi.ToString(DateInputHelper.DinhDangNgay, CultureInfo.InvariantCulture);
        }

        private class DonTinhDoanhThu
        {
            public int Id { get; set; }
            public int UserId { get; set; }
            public string ReceiverName { get; set; }
            public string PaymentMethod { get; set; }
            public decimal Total { get; set; }
            public DateTime? GhiNhanLuc { get; set; }
        }
    }
}
