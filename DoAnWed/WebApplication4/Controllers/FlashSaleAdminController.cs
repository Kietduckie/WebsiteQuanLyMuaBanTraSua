using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Entity;
using System.Data.SqlClient;
using System.Globalization;
using System.Linq;
using System.Web.Mvc;
using WebApplication4.Helpers;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    public class FlashSaleAdminController : AdminBaseController
    {
        [HttpGet]
        [ActionName("Index")]
        public ActionResult DanhSach()
        {
            var firstStart = DoiSangGioCuaHang(DateTime.UtcNow).AddMinutes(1);
            return HienTrangQuanLy(new FlashSaleAdminViewModel
            {
                StartsAt = firstStart.ToString(DateInputHelper.DinhDangNgayGio, CultureInfo.InvariantCulture),
                EndsAt = firstStart.AddHours(1).ToString(DateInputHelper.DinhDangNgayGio, CultureInfo.InvariantCulture)
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult TaoFlashSale(FlashSaleAdminViewModel model)
        {
            string name = (model.Name ?? "").Trim();
            if (name.Length > 120)
                ModelState.AddModelError("", "Tên chương trình tối đa 120 ký tự.");
            bool validDiscount = decimal.TryParse(model.DiscountValue?.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out decimal value) && value > 0 && value == decimal.Round(value, 2);
            if (!validDiscount ||
                !((model.DiscountType == "percent" && value <= 100) ||
                  (model.DiscountType == "amount" && value == decimal.Truncate(value) && value < 100000000000000000m)))
                ModelState.AddModelError("", "Nhập tỷ lệ lớn hơn 0 và tối đa 100%, hoặc số tiền nguyên lớn hơn 0 VND.");
            var ids = (model.ProductIds ?? new int[0]).Distinct().ToArray();
            if (ids.Length == 0)
                ModelState.AddModelError("", "Chọn ít nhất một món áp dụng Flash Sale.");
            DateTime startsUtc = DateTime.UtcNow;
            if (!model.StartNow && !ThuDocGioCuaHang(model.StartsAt, out startsUtc))
                ModelState.AddModelError("", "Chọn thời gian bắt đầu hợp lệ.");
            if (!ThuDocGioCuaHang(model.EndsAt, out DateTime endsUtc))
                ModelState.AddModelError("", "Chọn thời gian kết thúc hợp lệ.");
            if (!ModelState.IsValid) return HienTrangQuanLy(model);

            StorefrontService.DamBaoCoBang(db);
            using (var transaction = db.Database.BeginTransaction())
            {
                VoucherService.AcquireTransactionAppLock(db, "FlashSaleSchedule");
                var now = DateTime.UtcNow;
                if (model.StartNow) startsUtc = now;
                if (startsUtc < now)
                    ModelState.AddModelError("", "Thời gian bắt đầu phải từ thời điểm hiện tại trở đi.");
                if (endsUtc <= startsUtc)
                    ModelState.AddModelError("", "Thời gian kết thúc phải sau thời gian bắt đầu.");
                var products = db.products.AsNoTracking().Where(p => ids.Contains(p.id))
                    .Select(p => new { p.id, p.name, p.price }).ToList();
                if (products.Count != ids.Length)
                    ModelState.AddModelError("", "Có món không còn trong cửa hàng. Vui lòng kiểm tra lại danh sách.");
                if (ModelState.IsValid)
                {
                    // Khóa tất cả món có chương trình chưa kết thúc, kể cả lịch tương lai không trùng giờ.
                    var conflicts = LayMonBiKhoa(now);
                    var conflictingNames = products.Where(p => conflicts.Contains(p.id)).Select(p => p.name).ToList();
                    if (conflictingNames.Count > 0)
                        ModelState.AddModelError("", string.Join(", ", conflictingNames) + " đang Flash Sale hoặc đã lên lịch. Vui lòng hủy hoặc chờ kết thúc chương trình cũ.");
                }
                if (ModelState.IsValid)
                {
                    int saleId = db.Database.SqlQuery<int>(@"INSERT dbo.flash_sales (name, discount_type, discount_value, starts_utc, ends_utc)
                        OUTPUT INSERTED.id VALUES (@name, @type, @discount, @starts, @ends)",
                        new SqlParameter("@name", name.Length == 0 ? "Flash Sale" : name),
                        new SqlParameter("@type", model.DiscountType), new SqlParameter("@discount", value),
                        TaoThamSoThoiGian("@starts", startsUtc), TaoThamSoThoiGian("@ends", endsUtc)).Single();
                    foreach (var product in products)
                    {
                        db.Database.ExecuteSqlCommand(@"INSERT dbo.flash_sale_products (sale_id, product_id, product_name, original_price)
                            VALUES (@p0, @p1, @p2, @p3)", saleId, product.id, product.name, product.price);
                    }
                    transaction.Commit();
                    TempData["FlashSaleSuccess"] = "Đã lưu chương trình Flash Sale.";
                    return RedirectToAction("Index");
                }
            }
            return HienTrangQuanLy(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult HuyFlashSale(int id, bool xacNhan = false)
        {
            if (id <= 0 || !xacNhan)
            {
                TempData["FlashSaleError"] = "Yêu cầu hủy chưa được xác nhận.";
                return RedirectToAction("Index");
            }
            StorefrontService.DamBaoCoBang(db);
            try
            {
                using (var transaction = db.Database.BeginTransaction())
                {
                    VoucherService.AcquireTransactionAppLock(db, "FlashSaleSchedule");
                    var now = DateTime.UtcNow;
                    var sale = db.Database.SqlQuery<SaleTime>(@"SELECT starts_utc AS StartsUtc, ends_utc AS EndsUtc
                        FROM dbo.flash_sales WHERE id = @id", new SqlParameter("@id", id)).SingleOrDefault();
                    if (sale == null || sale.EndsUtc <= now)
                    {
                        TempData["FlashSaleError"] = "Chương trình không tồn tại hoặc đã kết thúc.";
                        return RedirectToAction("Index");
                    }
                    if (sale.StartsUtc >= now)
                    {
                        // Lịch chưa chạy: gỡ lịch và liên kết món, không xóa sản phẩm hoặc đơn hàng.
                        db.Database.ExecuteSqlCommand("DELETE FROM dbo.flash_sale_products WHERE sale_id = @id", new SqlParameter("@id", id));
                        db.Database.ExecuteSqlCommand("DELETE FROM dbo.flash_sales WHERE id = @id", new SqlParameter("@id", id));
                    }
                    else
                    {
                        // Chương trình đang chạy: kết thúc sớm, giữ lại lịch sử đã diễn ra.
                        db.Database.ExecuteSqlCommand(@"UPDATE dbo.flash_sales SET ends_utc = @now
                            WHERE id = @id AND starts_utc < @now AND ends_utc > @now",
                            TaoThamSoThoiGian("@now", now), new SqlParameter("@id", id));
                    }
                    transaction.Commit();
                    TempData["FlashSaleSuccess"] = "Đã hủy Flash Sale. Các món không còn lịch khác chưa kết thúc có thể được chọn lại.";
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError("HuyFlashSale: " + ex.GetType().Name);
                TempData["FlashSaleError"] = "Không thể hủy chương trình. Vui lòng thử lại.";
            }
            return RedirectToAction("Index");
        }

        private sealed class SaleTime
        {
            public DateTime StartsUtc { get; set; }
            public DateTime EndsUtc { get; set; }
        }

        private HashSet<int> LayMonBiKhoa(DateTime now)
        {
            return new HashSet<int>(db.Database.SqlQuery<int>(@"SELECT DISTINCT sp.product_id
                FROM dbo.flash_sale_products sp INNER JOIN dbo.flash_sales s ON s.id = sp.sale_id
                WHERE s.ends_utc > @now", TaoThamSoThoiGian("@now", now)).ToList());
        }

        private static DateTime DoiSangGioCuaHang(DateTime utc)
        {
            return utc.Add(StorefrontService.StoreOffset);
        }

        private ActionResult HienTrangQuanLy(FlashSaleAdminViewModel model)
        {
            StorefrontService.DamBaoCoBang(db);
            model.Products = db.products.AsNoTracking().Include(p => p.categories).OrderBy(p => p.name).ToList();
            model.History = StorefrontService.LayLichSu(db);
            model.ServerUtc = DateTime.UtcNow;
            ViewBag.LockedProductIds = LayMonBiKhoa(model.ServerUtc);
            ViewBag.ActiveProductIds = new HashSet<int>(db.Database.SqlQuery<int>(@"SELECT DISTINCT sp.product_id
                FROM dbo.flash_sale_products sp INNER JOIN dbo.flash_sales s ON s.id = sp.sale_id
                WHERE s.starts_utc <= @now AND s.ends_utc > @now", TaoThamSoThoiGian("@now", model.ServerUtc)).ToList());
            return View("Index", model);
        }

        private static SqlParameter TaoThamSoThoiGian(string name, DateTime utc)
        {
            return new SqlParameter(name, SqlDbType.DateTime2) { Value = utc };
        }

        private static bool ThuDocGioCuaHang(string value, out DateTime utc)
        {
            utc = default(DateTime);
            if (!DateInputHelper.ThuDocNgayGio(value, out DateTime local) || local < DateTime.MinValue.Add(StorefrontService.StoreOffset))
                return false;
            utc = new DateTimeOffset(local, StorefrontService.StoreOffset).UtcDateTime;
            return true;
        }
    }
}
