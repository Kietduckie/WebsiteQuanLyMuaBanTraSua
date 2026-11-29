using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web;
using System.Web.Hosting;
using System.Web.Mvc;

namespace WebApplication4.Helpers
{
    public static class ProductImageHelper
    {
        public const string DefaultImageVirtualPath = "~/Images/default-tea.png";
        public const int MaxImageBytes = 5 * 1024 * 1024; // 5 MB

        private static readonly HashSet<string> AllowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".gif", ".webp"
        };

        private static readonly HashSet<string> AllowedMimeTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "image/jpeg", "image/pjpeg", "image/png", "image/x-png", "image/gif", "image/webp"
        };

        /// <summary>
        /// Ưu tiên ảnh lưu trong DB nếu hợp lệ và tồn tại trên đĩa (hoặc URL tuyệt đối),
        /// chỉ dùng ảnh mặc định khi DB không có ảnh hoặc file không tồn tại.
        /// </summary>
        public static string ResolveUrl(UrlHelper url, string dbImage)
        {
            if (url == null)
            {
                return "/Images/default-tea.png";
            }

            if (!string.IsNullOrWhiteSpace(dbImage))
            {
                string trimmed = dbImage.Trim();

                if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    return trimmed;
                }

                // Kiểm tra đường dẫn tương đối ứng dụng trước
                string appRelative = ToAppRelativePath(trimmed);
                if (FileExistsAtVirtualPath(appRelative))
                {
                    return url.Content(appRelative);
                }

                // Fallback kiểm tra theo tên file trong ~/Images/ (hỗ trợ trường hợp DB chỉ lưu tên file hoặc /images/...)
                string fileName = Path.GetFileName(trimmed);
                if (!string.IsNullOrWhiteSpace(fileName))
                {
                    string inImagesFolder = "~/Images/" + fileName;
                    if (FileExistsAtVirtualPath(inImagesFolder))
                    {
                        return url.Content(inImagesFolder);
                    }
                }
            }

            if (FileExistsAtVirtualPath(DefaultImageVirtualPath))
            {
                return url.Content(DefaultImageVirtualPath);
            }

            return url.Content("~/Images/TraSuaTruyenThong.jpg");
        }

        private static string ToAppRelativePath(string path)
        {
            if (path.StartsWith("~/")) return path;
            if (path.StartsWith("/")) return "~" + path;
            return "~/Images/" + path;
        }

        private static bool FileExistsAtVirtualPath(string virtualPath)
        {
            if (string.IsNullOrWhiteSpace(virtualPath)) return false;
            string physical = HostingEnvironment.MapPath(virtualPath);
            return !string.IsNullOrEmpty(physical) && File.Exists(physical);
        }

        public static bool TrySaveUploadedImage(
            HttpPostedFileBase file,
            HttpServerUtilityBase server,
            string productNameHint,
            out string savedDbPath,
            out string errorMessage)
        {
            savedDbPath = null;
            errorMessage = null;

            if (file == null || file.ContentLength == 0)
            {
                return true;
            }

            if (file.ContentLength > MaxImageBytes)
            {
                errorMessage = "Kích thước ảnh vượt quá giới hạn cho phép (tối đa 5 MB).";
                return false;
            }

            string ext = Path.GetExtension(file.FileName ?? string.Empty).ToLowerInvariant();
            if (string.IsNullOrEmpty(ext) || !AllowedExtensions.Contains(ext))
            {
                errorMessage = "Định dạng ảnh không hợp lệ. Chỉ chấp nhận JPG, JPEG, PNG, GIF hoặc WEBP.";
                return false;
            }

            string contentType = (file.ContentType ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(contentType) && !AllowedMimeTypes.Contains(contentType))
            {
                errorMessage = "Loại tệp tải lên không phải hình ảnh hợp lệ.";
                return false;
            }

            if (!HasValidImageMagicBytes(file.InputStream, ext))
            {
                errorMessage = "Nội dung tệp không khớp định dạng ảnh hợp lệ.";
                return false;
            }

            string imagesDir = server.MapPath("~/Images");
            if (string.IsNullOrEmpty(imagesDir))
            {
                errorMessage = "Không xác định được thư mục lưu ảnh.";
                return false;
            }

            if (!Directory.Exists(imagesDir))
            {
                Directory.CreateDirectory(imagesDir);
            }

            string safeSlug = BuildSafeSlug(productNameHint);
            string uniqueSuffix = Guid.NewGuid().ToString("N").Substring(0, 8);
            string fileName = string.IsNullOrEmpty(safeSlug)
                ? $"sp_{uniqueSuffix}{ext}"
                : $"sp_{safeSlug}_{uniqueSuffix}{ext}";

            // Đảm bảo đường dẫn lưu DB luôn nằm trong giới hạn NVARCHAR(255)
            if (("/Images/" + fileName).Length > 250)
            {
                fileName = $"sp_{uniqueSuffix}{ext}";
            }

            string fullPath = Path.Combine(imagesDir, fileName);
            file.InputStream.Position = 0;
            file.SaveAs(fullPath);

            savedDbPath = "/Images/" + fileName;
            return true;
        }

        private static bool HasValidImageMagicBytes(Stream stream, string ext)
        {
            if (stream == null || !stream.CanRead) return false;

            long originalPos = stream.CanSeek ? stream.Position : 0;
            try
            {
                if (stream.CanSeek) stream.Position = 0;
                byte[] header = new byte[12];
                int read = stream.Read(header, 0, header.Length);
                if (read < 4) return false;

                switch (ext)
                {
                    case ".jpg":
                    case ".jpeg":
                        return header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;

                    case ".png":
                        return read >= 8 &&
                               header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
                               header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A;

                    case ".gif":
                        return header[0] == 0x47 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x38;

                    case ".webp":
                        return read >= 12 &&
                               header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46 &&
                               header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50;

                    default:
                        return false;
                }
            }
            finally
            {
                if (stream.CanSeek) stream.Position = originalPos;
            }
        }

        private static string BuildSafeSlug(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;

            string normalized = input.Trim().ToLowerInvariant()
                .Replace('đ', 'd')
                .Normalize(NormalizationForm.FormD);

            var sb = new StringBuilder();
            bool lastDash = false;
            foreach (char c in normalized)
            {
                var cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
                if (cat == System.Globalization.UnicodeCategory.NonSpacingMark) continue;

                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    sb.Append(c);
                    lastDash = false;
                }
                else if (!lastDash && sb.Length > 0)
                {
                    sb.Append('-');
                    lastDash = true;
                }

                if (sb.Length >= 40) break;
            }

            return sb.ToString().Trim('-');
        }
    }
}
