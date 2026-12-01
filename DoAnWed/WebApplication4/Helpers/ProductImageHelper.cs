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
            if (!string.IsNullOrEmpty(physical) && File.Exists(physical))
            {
                return true;
            }
            try
            {
                string appDomainBase = AppDomain.CurrentDomain.BaseDirectory;
                if (!string.IsNullOrEmpty(appDomainBase))
                {
                    string cleanRel = virtualPath.TrimStart('~', '/').Replace('/', Path.DirectorySeparatorChar);
                    string localPath = Path.Combine(appDomainBase, cleanRel);
                    if (File.Exists(localPath)) return true;
                }
            }
            catch {}
            return false;
        }

        /// <summary>
        /// Kiểm tra xem ảnh sản phẩm trong DB có tồn tại thực sự trên đĩa hoặc là URL hợp lệ hay không.
        /// Trả về false nếu rỗng, chỉ trỏ ảnh mặc định hoặc file không tồn tại.
        /// </summary>
        public static bool HasValidImage(string dbImage)
        {
            if (string.IsNullOrWhiteSpace(dbImage)) return false;
            string trimmed = dbImage.Trim();

            if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (trimmed.IndexOf("default-tea.png", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            string appRelative = ToAppRelativePath(trimmed);
            if (FileExistsAtVirtualPath(appRelative))
            {
                return true;
            }

            string fileName = Path.GetFileName(trimmed);
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                string inImagesFolder = "~/Images/" + fileName;
                if (FileExistsAtVirtualPath(inImagesFolder))
                {
                    return true;
                }
            }

            return false;
        }

        public class ProductPlaceholderDetails
        {
            public string ProductName { get; set; }
            public string CategoryName { get; set; }
            public string RatioAndOrientation { get; set; }
            public string Composition { get; set; }
            public string Background { get; set; }
        }

        public static ProductPlaceholderDetails GetPlaceholderDetails(string productName, string categoryName = null, bool isDetailView = false)
        {
            string name = string.IsNullOrWhiteSpace(productName) ? "Thức uống MilkTea Store" : productName.Trim();
            string lowerName = name.ToLowerInvariant();
            string lowerCat = (categoryName ?? string.Empty).ToLowerInvariant();

            string ratioAndOrientation = isDetailView
                ? "Tỷ lệ 1:1 (khung vuông cận cảnh)"
                : "Tỷ lệ 4:3 (khung ngang trực diện)";

            string composition;
            if (lowerName.Contains("cà phê") || lowerName.Contains("cafe") || lowerCat.Contains("cà phê") || lowerCat.Contains("cafe"))
            {
                composition = "Ly cà phê đậm đà với sắc nâu cánh gián sánh mịn, phân tầng sữa và cà phê tinh tế, bọt crema bồng bềnh.";
            }
            else if (lowerName.Contains("trái cây") || lowerName.Contains("hoa quả") || lowerCat.Contains("trái cây") || lowerCat.Contains("hoa quả")
                     || lowerName.Contains("đào") || lowerName.Contains("cam") || lowerName.Contains("vải") || lowerName.Contains("chanh") || lowerName.Contains("dâu") || lowerName.Contains("tắc"))
            {
                composition = "Ly trà trái cây thanh mát, màu sắc trong trẻo tự nhiên, lát trái cây tươi mọng nước và lá bạc hà trang trí trên miệng ly.";
            }
            else if (lowerName.Contains("đá xay") || lowerCat.Contains("đá xay") || lowerName.Contains("smoothie"))
            {
                composition = "Ly đá xay bông mịn vun cao, phủ lớp kem tươi whipping béo ngậy, rưới xốt đậm vị và rắc topping phủ trên đỉnh.";
            }
            else if (lowerName.Contains("topping") || lowerCat.Contains("topping") || lowerName.Contains("trân châu") || lowerName.Contains("pudding") || lowerName.Contains("thạch"))
            {
                composition = "Chén sứ nhỏ đựng topping dẻo dai óng ánh, hạt trân châu/thạch tròn đều, sáng bóng dưới ánh đèn studio.";
            }
            else
            {
                composition = "Ly trà sữa phân tầng tự nhiên giữa trà đậm vị và sữa tươi thanh khiết, lớp trân châu dẻo mềm lắng dưới đáy, đá viên nổi nhẹ.";
            }

            string background = "Nền be sáng (#FFFDF8) hoặc mặt bàn gỗ tự nhiên tối giản, ánh sáng studio mềm mại làm nổi bật thức uống.";

            return new ProductPlaceholderDetails
            {
                ProductName = name,
                CategoryName = categoryName,
                RatioAndOrientation = ratioAndOrientation,
                Composition = composition,
                Background = background
            };
        }

        /// <summary>
        /// Tạo khung placeholder mô tả bằng tiếng Việt chuẩn cho ảnh sản phẩm bị thiếu:
        /// Tên sản phẩm, tỷ lệ/khung hình, bố cục và hậu cảnh mà không cần tải ảnh ngoài.
        /// </summary>
        public static MvcHtmlString RenderPlaceholder(string productName, string categoryName = null, bool isDetailView = false)
        {
            var details = GetPlaceholderDetails(productName, categoryName, isDetailView);
            var sb = new StringBuilder();

            string encName = HttpUtility.HtmlEncode(details.ProductName);
            string encRatio = HttpUtility.HtmlEncode(details.RatioAndOrientation);
            string encComp = HttpUtility.HtmlEncode(details.Composition);
            string encBg = HttpUtility.HtmlEncode(details.Background);

            if (isDetailView)
            {
                sb.Append("<div class=\"product-placeholder-frame dt-placeholder-frame\" style=\"width:100%;height:100%;display:flex;flex-direction:column;justify-content:center;align-items:center;padding:24px 20px;background:#FAF7F0;border:2px dashed var(--border);border-radius:12px;text-align:center;box-sizing:border-box;\">");
                sb.Append("<div class=\"font-weight-bold mb-3\" style=\"font-size:1.1rem;color:var(--heading);\">Sản phẩm: ").Append(encName).Append("</div>");
                sb.Append("<div class=\"text-muted mb-2\" style=\"font-size:0.88rem;line-height:1.5;\"><strong>Tỷ lệ &amp; Định dạng:</strong> ").Append(encRatio).Append("</div>");
                sb.Append("<div class=\"text-muted mb-2\" style=\"font-size:0.88rem;line-height:1.5;max-width:92%;\"><strong>Bố cục ảnh:</strong> ").Append(encComp).Append("</div>");
                sb.Append("<div class=\"text-muted\" style=\"font-size:0.85rem;line-height:1.5;max-width:92%;\"><strong>Hậu cảnh:</strong> ").Append(encBg).Append("</div>");
                sb.Append("</div>");
            }
            else
            {
                sb.Append("<div class=\"product-placeholder-frame\" style=\"width:100%;height:100%;display:flex;flex-direction:column;justify-content:center;align-items:center;padding:10px 12px;background:#FFFDF8;border:1px dashed var(--border);border-radius:10px;text-align:center;box-sizing:border-box;\">");
                sb.Append("<div class=\"font-weight-bold mb-1\" style=\"font-size:0.85rem;color:var(--heading);overflow:hidden;text-overflow:ellipsis;display:-webkit-box;-webkit-line-clamp:1;-webkit-box-orient:vertical;width:100%;\">Món: ").Append(encName).Append("</div>");
                sb.Append("<div class=\"text-muted mb-1\" style=\"font-size:0.75rem;line-height:1.35;\"><strong>Tỷ lệ:</strong> ").Append(encRatio).Append("</div>");
                sb.Append("<div class=\"text-muted mb-1\" style=\"font-size:0.73rem;line-height:1.35;overflow:hidden;text-overflow:ellipsis;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;\"><strong>Bố cục:</strong> ").Append(encComp).Append("</div>");
                sb.Append("<div class=\"text-muted\" style=\"font-size:0.72rem;line-height:1.3;overflow:hidden;text-overflow:ellipsis;display:-webkit-box;-webkit-line-clamp:1;-webkit-box-orient:vertical;\"><strong>Hậu cảnh:</strong> ").Append(encBg).Append("</div>");
                sb.Append("</div>");
            }

            return MvcHtmlString.Create(sb.ToString());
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
