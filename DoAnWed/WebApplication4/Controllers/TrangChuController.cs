using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Data.Entity;
using System.Data.Entity.Core;
using System.Linq;
using System.Web.Mvc;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    public class TrangChuController : Controller
    {
        private readonly QuanLyMuaBanTraSuaEntities db =
            new QuanLyMuaBanTraSuaEntities();

        // ==================== HIỂN THỊ TRANG CHỦ ====================
        [HttpGet]
        public ActionResult Index()
        {
            List<categories> dsCategories;
            List<products> dsProducts;
            List<StoreBanner> banners;
            Dictionary<int, FlashSaleOffer> uuDai;
            DateTime? lanBatDauTiepTheo;
            DateTime bayGio = DateTime.UtcNow;

            try
            {
                // Lấy toàn bộ danh mục đang hoạt động
                dsCategories = db.categories
                    .AsNoTracking()
                    .Where(c => c.status)
                    .OrderBy(c => c.id)
                    .ToList();

                // Lấy toàn bộ sản phẩm đang bán, bao gồm topping
                dsProducts = db.products
                    .AsNoTracking()
                    .Include(p => p.categories)
                    .Where(p =>
                        p.status &&
                        p.categories != null &&
                        p.categories.status)
                    .OrderBy(p => p.id)
                    .ToList();

                banners = StorefrontService.LayDanhSachBanner(db);
                uuDai = StorefrontService.LayUuDaiDangChay(db, bayGio);
                lanBatDauTiepTheo = StorefrontService.LayLanBatDauTiepTheo(db, bayGio);
            }
            catch (Exception ex)
                when (ex is EntityException || ex is DbException)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());

                // Không sử dụng dữ liệu mẫu khi Database bị lỗi
                return new HttpStatusCodeResult(
                    503,
                    "Khong the ket noi co so du lieu.");
            }

            var statsMap = ProductReviewService.GetProductStatsMap(db, dsProducts.Select(p => p.id));

            // ==================== SẢN PHẨM NỔI BẬT ====================
            var dsBanChay = dsProducts
                .OrderByDescending(p => statsMap.TryGetValue(p.id, out var st) ? st.SoldCount : 0)
                .ThenByDescending(p => p.is_featured)
                .ThenBy(p => p.id)
                .Take(4)
                .ToList();

            // ==================== SẢN PHẨM MỚI NHẤT ====================
            var dsSanPhamMoi = dsProducts
                .OrderByDescending(p => p.id)
                .Take(8)
                .ToList();

            // ==================== TRUYỀN DỮ LIỆU SANG VIEW ====================
            ViewBag.ProductStats = statsMap;
            var uuDaiHienThi = dsProducts.Where(p => uuDai.ContainsKey(p.id)).ToDictionary(p => p.id, p => uuDai[p.id]);
            DateTime? sapKetThuc = uuDaiHienThi.Values.Select(x => (DateTime?)x.EndsUtc).Min();
            ViewBag.FlashSaleOffers = uuDaiHienThi;
            var viewModel = new TrangChuViewModel
            {
                SanPhamBanChay = dsBanChay,
                SanPhamMoi = dsSanPhamMoi,
                TatCaSanPham = dsProducts,
                DanhMucNoiBat = dsCategories,
                ProductStats = statsMap,
                Banners = banners,
                UuDaiDangChay = uuDaiHienThi,
                DongHoUtc = bayGio,
                DoiFlashSaleLucUtc = new[] { sapKetThuc, lanBatDauTiepTheo }.Min()
            };

            return View(viewModel);
        }

        // Trả ảnh banner đã tải lên; banner dùng URL bên ngoài tải trực tiếp từ trình duyệt.
        [HttpGet]
        public ActionResult AnhBanner(int id)
        {
            StorefrontService.DamBaoCoBang(db);
            var anh = db.Database.SqlQuery<BannerUpload>(@"SELECT image_data AS Data, content_type AS ContentType
                FROM dbo.store_banners WHERE id = @p0 AND image_data IS NOT NULL", id).SingleOrDefault();
            if (anh == null) return HttpNotFound();
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return File(anh.Data, anh.ContentType);
        }

        // ==================== GIẢI PHÓNG KẾT NỐI ====================
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                db.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
