using System;
using System.Linq;
using System.Web.Mvc;
using WebApplication4.Helpers;
using WebApplication4.Models;

namespace WebApplication4.Controllers
{
    public class ThongKeController : AdminBaseController
    {
        // GET: ThongKe
        public ActionResult Index(string tuNgay, string denNgay)
        {
            var defaultEnd = DateTime.Today;
            var defaultStart = defaultEnd.AddDays(-30);
            var vm = new ThongKeDoanhThuViewModel();

            DateTime parsedStart = defaultStart;
            DateTime parsedEnd = defaultEnd;

            bool hasTuNgayParam = !string.IsNullOrWhiteSpace(tuNgay);
            bool hasDenNgayParam = !string.IsNullOrWhiteSpace(denNgay);

            // ==================== XỬ LÝ KHOẢNG THỜI GIAN ====================
            if (!hasTuNgayParam && !hasDenNgayParam)
            {
                parsedStart = defaultStart;
                parsedEnd = defaultEnd;
                vm.TuNgayInput = parsedStart.ToString("yyyy-MM-dd");
                vm.DenNgayInput = parsedEnd.ToString("yyyy-MM-dd");
            }
            else
            {
                bool validStart = hasTuNgayParam &&
                    DateInputHelper.TryParseDate(tuNgay, out parsedStart);
                bool validEnd = hasDenNgayParam &&
                    DateInputHelper.TryParseDate(denNgay, out parsedEnd);

                if (!hasTuNgayParam)
                {
                    parsedStart = validEnd
                        ? parsedEnd.AddDays(-30)
                        : defaultStart;
                    validStart = true;
                }

                if (!hasDenNgayParam)
                {
                    parsedEnd = validStart
                        ? parsedStart
                        : defaultEnd;
                    validEnd = true;
                }

                vm.TuNgayInput = validStart
                    ? parsedStart.ToString("yyyy-MM-dd")
                    : (tuNgay ?? string.Empty);

                vm.DenNgayInput = validEnd
                    ? parsedEnd.ToString("yyyy-MM-dd")
                    : (denNgay ?? string.Empty);

                if (!validStart || !validEnd)
                {
                    vm.HasError = true;
                    vm.ErrorMessage = "Định dạng ngày không hợp lệ. Vui lòng chọn lại.";
                    return View(vm);
                }
            }

            vm.TuNgay = parsedStart;
            vm.DenNgay = parsedEnd;

            if (parsedStart > parsedEnd)
            {
                vm.HasError = true;
                vm.ErrorMessage = "Từ ngày không được lớn hơn đến ngày.";
                return View(vm);
            }

            if (parsedEnd.Date == DateTime.MaxValue.Date)
            {
                vm.HasError = true;
                vm.ErrorMessage = "Ngày kết thúc không hợp lệ.";
                return View(vm);
            }

            DateTime startInclusive = parsedStart.Date;
            DateTime endExclusive = parsedEnd.Date.AddDays(1);

            // ==================== LẤY ĐƠN HÀNG TRONG KỲ ====================
            var ordersQuery = db.orders.Where(o =>
                o.created_at >= startInclusive &&
                o.created_at < endExclusive);

            var ordersInRange = ordersQuery
                .Select(o => new
                {
                    o.id,
                    o.user_id,
                    o.receiver_name,
                    o.phone,
                    o.created_at,
                    o.status,
                    o.payment_status,
                    o.payment_method,
                    o.discount_amount,
                    o.total
                })
                .ToList();

            // Chuẩn hóa cách kiểm tra trạng thái
            var completedOrders = ordersInRange
                .Where(o => string.Equals(
                    o.status,
                    "completed",
                    StringComparison.OrdinalIgnoreCase))
                .ToList();

            var paidOrders = completedOrders
                .Where(o => string.Equals(
                    o.payment_status,
                    "paid",
                    StringComparison.OrdinalIgnoreCase))
                .ToList();

            // ==================== THỐNG KÊ TỔNG QUAN ====================
            vm.TongSoDon = ordersInRange.Count;
            vm.SoDonHoanThanh = completedOrders.Count;
            vm.TongDoanhThu = paidOrders.Sum(o => o.total);

            int soDonDaHuy = ordersInRange.Count(o =>
                string.Equals(o.status, "cancelled",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(o.status, "canceled",
                    StringComparison.OrdinalIgnoreCase));

            int soDonDangXuLy = ordersInRange.Count(o =>
                string.Equals(o.status, "processing",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(o.status, "confirmed",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(o.status, "accepted",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(o.status, "shipping",
                    StringComparison.OrdinalIgnoreCase));

            int soDonKhac = vm.TongSoDon -
                vm.SoDonHoanThanh -
                soDonDaHuy -
                soDonDangXuLy;

            int tongKhachHang = paidOrders
                .Select(o => o.user_id)
                .Distinct()
                .Count();

            decimal giaTriDonTrungBinh = paidOrders.Count > 0
                ? vm.TongDoanhThu / paidOrders.Count
                : 0m;

            double tyLeHoanThanh = vm.TongSoDon > 0
                ? (double)vm.SoDonHoanThanh / vm.TongSoDon * 100
                : 0;

            decimal tongGiamGia = paidOrders
                .Sum(o => o.discount_amount);

            ViewBag.TongKhachHang = tongKhachHang;
            ViewBag.SoDonDaHuy = soDonDaHuy;
            ViewBag.SoDonDangXuLy = soDonDangXuLy;
            ViewBag.SoDonKhac = soDonKhac;
            ViewBag.GiaTriDonTrungBinh = giaTriDonTrungBinh;
            ViewBag.TyLeHoanThanh = tyLeHoanThanh;
            ViewBag.TongGiamGia = tongGiamGia;
            ViewBag.SoDonDaThanhToan = paidOrders.Count;

            // ==================== TOP 3 KHÁCH HÀNG CHI TIÊU ====================
            var topCustomerStats = paidOrders
                .GroupBy(o => o.user_id)
                .Select(g => new
                {
                    UserId = g.Key,
                    SoDon = g.Count(),
                    TongChiTieu = g.Sum(o => o.total),
                    TenNguoiNhan = g.OrderByDescending(o => o.created_at)
                        .Select(o => o.receiver_name)
                        .FirstOrDefault()
                })
                .OrderByDescending(x => x.TongChiTieu)
                .ThenBy(x => x.UserId)
                .Take(3)
                .ToList();

            var topCustomerIds = topCustomerStats
                .Select(x => x.UserId)
                .ToList();

            var customerNames = db.users
                .Where(u => topCustomerIds.Contains(u.id))
                .Select(u => new
                {
                    u.id,
                    u.name
                })
                .ToList()
                .ToDictionary(u => u.id, u => u.name);

            // Dùng SelectListItem mở rộng qua kiểu dữ liệu Tuple
            ViewBag.TopKhachHang = topCustomerStats
                .Select(x => Tuple.Create(
                    x.UserId,
                    customerNames.ContainsKey(x.UserId)
                        ? customerNames[x.UserId]
                        : (x.TenNguoiNhan ?? "Khách hàng"),
                    x.SoDon,
                    x.TongChiTieu))
                .ToList();

            // ==================== LẤY CHI TIẾT ĐƠN ĐÃ THANH TOÁN ====================
            var soldItems = (
                from item in db.order_items
                join order in ordersQuery
                    on item.order_id equals order.id
                where order.status.ToLower() == "completed"
                    && order.payment_status.ToLower() == "paid"
                select new
                {
                    item.product_id,
                    item.product_name_snapshot,
                    item.quantity,
                    item.line_total,
                    order.created_at,
                    ItemId = item.id
                }
            ).ToList();

            ViewBag.TongMonDaBan = soldItems.Sum(x => x.quantity);

            // ==================== TOP 3 MÓN BÁN CHẠY ====================
            var topProductStats = soldItems
                .GroupBy(x => x.product_id)
                .Select(g => new
                {
                    ProductId = g.Key,
                    TenMon = g.OrderByDescending(x => x.created_at)
                        .ThenByDescending(x => x.ItemId)
                        .Select(x => x.product_name_snapshot)
                        .FirstOrDefault(),
                    SoLuongBan = g.Sum(x => x.quantity)
                })
                .OrderByDescending(x => x.SoLuongBan)
                .ThenBy(x => x.ProductId)
                .Take(3)
                .ToList();

            var topProductIds = topProductStats
                .Select(x => x.ProductId)
                .ToList();

            var productInfo = db.products
                .Where(p => topProductIds.Contains(p.id))
                .Select(p => new
                {
                    p.id,
                    p.name,
                    p.image
                })
                .ToList()
                .ToDictionary(p => p.id);

            ViewBag.TopMonBanChay = topProductStats
                .Select(x => Tuple.Create(
                    x.ProductId,
                    productInfo.ContainsKey(x.ProductId)
                        ? productInfo[x.ProductId].name
                        : x.TenMon,
                    x.SoLuongBan,
                    productInfo.ContainsKey(x.ProductId)
                        ? productInfo[x.ProductId].image
                        : ""))
                .ToList();

            // ==================== ĐƠN HÀNG GẦN ĐÂY ====================
            ViewBag.DonHangGanDay = ordersInRange
                .OrderByDescending(o => o.created_at)
                .ThenByDescending(o => o.id)
                .Take(5)
                .Select(o => Tuple.Create(
                    o.id,
                    o.receiver_name,
                    o.created_at,
                    o.total,
                    o.status,
                    o.payment_status))
                .ToList();

            // ==================== DOANH THU THEO NGÀY ====================
            vm.DoanhThuTheoNgay = ordersInRange
                .GroupBy(o => o.created_at.Date)
                .OrderBy(g => g.Key)
                .Select(g => new ThongKeDoanhThuTheoNgayItem
                {
                    Ngay = g.Key,
                    SoDon = g.Count(),
                    SoDonHoanThanh = g.Count(o =>
                        string.Equals(
                            o.status,
                            "completed",
                            StringComparison.OrdinalIgnoreCase)),

                    DoanhThu = g.Where(o =>
                        string.Equals(
                            o.status,
                            "completed",
                            StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(
                            o.payment_status,
                            "paid",
                            StringComparison.OrdinalIgnoreCase))
                        .Sum(o => o.total)
                })
                .ToList();

            return View(vm);
        }
    }
}