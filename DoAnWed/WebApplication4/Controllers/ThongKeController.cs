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

            if (!hasTuNgayParam && !hasDenNgayParam)
            {
                parsedStart = defaultStart;
                parsedEnd = defaultEnd;
                vm.TuNgayInput = parsedStart.ToString("yyyy-MM-dd");
                vm.DenNgayInput = parsedEnd.ToString("yyyy-MM-dd");
            }
            else
            {
                bool validStart = hasTuNgayParam && DateInputHelper.TryParseDate(tuNgay, out parsedStart);
                bool validEnd = hasDenNgayParam && DateInputHelper.TryParseDate(denNgay, out parsedEnd);

                if (!hasTuNgayParam)
                {
                    parsedStart = validEnd ? parsedEnd.AddDays(-30) : defaultStart;
                    validStart = true;
                }
                if (!hasDenNgayParam)
                {
                    parsedEnd = validStart ? parsedStart : defaultEnd;
                    validEnd = true;
                }

                vm.TuNgayInput = validStart ? parsedStart.ToString("yyyy-MM-dd") : (tuNgay ?? string.Empty);
                vm.DenNgayInput = validEnd ? parsedEnd.ToString("yyyy-MM-dd") : (denNgay ?? string.Empty);

                if (!validStart || !validEnd)
                {
                    vm.HasError = true;
                    vm.ErrorMessage = "Định dạng ngày lọc không hợp lệ. Vui lòng chọn lại từ ngày và đến ngày.";
                    return View(vm);
                }
            }

            if (parsedStart > parsedEnd)
            {
                vm.TuNgay = parsedStart;
                vm.DenNgay = parsedEnd;
                vm.HasError = true;
                vm.ErrorMessage = "Khoảng ngày không hợp lệ: 'Từ ngày' không được lớn hơn 'Đến ngày'.";
                return View(vm);
            }

            vm.TuNgay = parsedStart;
            vm.DenNgay = parsedEnd;

            DateTime startInclusive = parsedStart.Date;
            DateTime endExclusive = parsedEnd.Date.AddDays(1);

            var ordersInRange = db.orders
                .Where(o => o.created_at >= startInclusive && o.created_at < endExclusive)
                .Select(o => new
                {
                    o.created_at,
                    o.status,
                    o.payment_status,
                    o.total
                })
                .ToList();

            vm.TongSoDon = ordersInRange.Count;
            vm.SoDonHoanThanh = ordersInRange.Count(o => string.Equals(o.status, "completed", StringComparison.OrdinalIgnoreCase));
            vm.TongDoanhThu = ordersInRange
                .Where(o => string.Equals(o.status, "completed", StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(o.payment_status, "paid", StringComparison.OrdinalIgnoreCase))
                .Sum(o => o.total);

            vm.DoanhThuTheoNgay = ordersInRange
                .GroupBy(o => o.created_at.Date)
                .OrderBy(g => g.Key)
                .Select(g => new ThongKeDoanhThuTheoNgayItem
                {
                    Ngay = g.Key,
                    SoDon = g.Count(),
                    SoDonHoanThanh = g.Count(o => string.Equals(o.status, "completed", StringComparison.OrdinalIgnoreCase)),
                    DoanhThu = g.Where(o => string.Equals(o.status, "completed", StringComparison.OrdinalIgnoreCase) &&
                                            string.Equals(o.payment_status, "paid", StringComparison.OrdinalIgnoreCase))
                                .Sum(o => o.total)
                })
                .ToList();

            return View(vm);
        }
    }
}
