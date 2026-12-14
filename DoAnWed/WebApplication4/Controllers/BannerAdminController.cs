using System;
using System.Data;
using System.Data.SqlClient;
using System.IO;
using System.Web;
using System.Web.Mvc;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    public class BannerAdminController : AdminBaseController
    {
        private const int MaxImageBytes = 5 * 1024 * 1024;

        // Hiển thị các banner đang xuất hiện trên trang chủ.
        [HttpGet]
        [ActionName("Index")]
        public ActionResult DanhSach()
        {
            return View(StorefrontService.LayDanhSachBanner(db));
        }

        // Kiểm tra và lưu một ảnh tải lên hoặc một URL ảnh.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ThemBanner(HttpPostedFileBase image, string imageUrl, string altText)
        {
            imageUrl = (imageUrl ?? "").Trim();
            altText = (altText ?? "").Trim();
            bool hasUpload = image != null && image.ContentLength > 0;
            if ((hasUpload && imageUrl.Length > 0) || (!hasUpload && imageUrl.Length == 0))
                return BaoLoi("Chọn một ảnh tải lên hoặc nhập một URL ảnh.");
            if (altText.Length > 160)
                return BaoLoi("Mô tả ảnh tối đa 160 ký tự.");

            byte[] data = null;
            string mime = null;
            if (hasUpload)
            {
                if (image.ContentLength > MaxImageBytes)
                    return BaoLoi("Ảnh tối đa 5 MB.");
                using (var buffer = new MemoryStream())
                {
                    image.InputStream.CopyTo(buffer);
                    data = buffer.ToArray();
                }
                mime = NhanDangAnh(data);
                if (mime == null)
                    return BaoLoi("Chọn ảnh JPG, PNG, GIF hoặc WebP hợp lệ.");
            }
            else
            {
                if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
                    string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length > 0 || uri.AbsoluteUri.Length > 2048)
                    return BaoLoi("Nhập URL ảnh hợp lệ bắt đầu bằng https:// hoặc http://.");
                imageUrl = uri.AbsoluteUri;
            }

            StorefrontService.DamBaoCoBang(db);
            db.Database.ExecuteSqlCommand(@"INSERT dbo.store_banners (alt_text, image_url, image_data, content_type)
                VALUES (@alt, @url, @data, @mime)",
                new SqlParameter("@alt", altText.Length == 0 ? "Banner MilkTea Store" : altText),
                new SqlParameter("@url", SqlDbType.NVarChar, 2048) { Value = hasUpload ? (object)DBNull.Value : imageUrl },
                new SqlParameter("@data", SqlDbType.VarBinary, -1) { Value = (object)data ?? DBNull.Value },
                new SqlParameter("@mime", SqlDbType.VarChar, 32) { Value = (object)mime ?? DBNull.Value });
            TempData["BannerSuccess"] = "Đã thêm banner lên trang chủ.";
            return RedirectToAction("Index");
        }

        // Xóa banner khỏi danh sách trang chủ cùng với ảnh lưu trong cơ sở dữ liệu.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult XoaBanner(int id)
        {
            StorefrontService.DamBaoCoBang(db);
            if (db.Database.ExecuteSqlCommand("DELETE dbo.store_banners WHERE id = @p0", id) == 0)
                return HttpNotFound();
            TempData["BannerSuccess"] = "Đã xóa banner.";
            return RedirectToAction("Index");
        }

        // Trở về màn quản lý và báo lỗi khi dữ liệu banner chưa hợp lệ.
        private ActionResult BaoLoi(string message)
        {
            TempData["BannerError"] = message;
            return RedirectToAction("Index");
        }

        // Xác định loại ảnh từ chữ ký tệp để chỉ phục vụ các định dạng ảnh hỗ trợ.
        private static string NhanDangAnh(byte[] data)
        {
            if (data.Length < 16) return null;
            if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) return "image/jpeg";
            if (data[0] == 0x89 && KhopChuKyAnh(data, 1, "PNG\r\n\x1a\n")) return "image/png";
            if (KhopChuKyAnh(data, 0, "GIF87a") || KhopChuKyAnh(data, 0, "GIF89a")) return "image/gif";
            if (KhopChuKyAnh(data, 0, "RIFF") && KhopChuKyAnh(data, 8, "WEBP")) return "image/webp";
            return null;
        }

        // Đối chiếu dấu hiệu nhận dạng của định dạng ảnh tại vị trí đã biết.
        private static bool KhopChuKyAnh(byte[] data, int offset, string signature)
        {
            for (int i = 0; i < signature.Length; i++)
            {
                if (data[offset + i] != signature[i]) return false;
            }
            return true;
        }
    }
}
