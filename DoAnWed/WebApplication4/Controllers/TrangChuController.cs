using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Data.Entity;
using System.Data.Entity.Core;
using System.Linq;
using System.Web.Mvc;
using WebApplication4.Models;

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

            // ==================== SẢN PHẨM NỔI BẬT ====================
            var dsBanChay = dsProducts
                .Where(p => p.is_featured)
                .Take(4)
                .ToList();

            // ==================== SẢN PHẨM MỚI NHẤT ====================
            var dsSanPhamMoi = dsProducts
                .OrderByDescending(p => p.id)
                .Take(8)
                .ToList();

            // ==================== TRUYỀN DỮ LIỆU SANG VIEW ====================
            var viewModel = new TrangChuViewModel
            {
                SanPhamBanChay = dsBanChay,
                SanPhamMoi = dsSanPhamMoi,
                TatCaSanPham = dsProducts,
                DanhMucNoiBat = dsCategories
            };

            return View(viewModel);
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