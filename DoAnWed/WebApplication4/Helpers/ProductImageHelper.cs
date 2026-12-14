using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web;
using System.Web.Hosting;
using System.Web.Mvc;
using System.Globalization;

namespace WebApplication4.Helpers
{
    public static class ProductImageHelper
    {
        // ==================== CẤU HÌNH HÌNH ẢNH ====================
        public const string DefaultImageVirtualPath = "~/Images/default-tea.png";
        public const int MaxImageBytes = 5 * 1024 * 1024;

        private static readonly HashSet<string> AllowedExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".gif", ".webp"
        };

        // ==================== LẤY ĐƯỜNG DẪN HIỂN THỊ ẢNH ====================
        public static string ResolveUrl(UrlHelper url, string dbImage)
        {
            if (url == null)
            {
                return "/Images/default-tea.png";
            }

            if (!string.IsNullOrWhiteSpace(dbImage))
            {
                string trimmed = dbImage.Trim();

                // Hỗ trợ ảnh được lưu bằng URL bên ngoài
                if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    return trimmed;
                }

                // Kiểm tra đường dẫn ảnh trong ứng dụng
                string appRelative = ToAppRelativePath(trimmed);

                if (FileExistsAtVirtualPath(appRelative))
                {
                    return url.Content(appRelative);
                }

                // Tìm ảnh theo tên tệp trong thư mục Images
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

            // Sử dụng ảnh mặc định nếu không tìm thấy ảnh
            if (FileExistsAtVirtualPath(DefaultImageVirtualPath))
            {
                return url.Content(DefaultImageVirtualPath);
            }

            return url.Content("~/Images/TraSuaTruyenThong.jpg");
        }

        // ==================== CHUẨN HÓA ĐƯỜNG DẪN ====================
        private static string ToAppRelativePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return DefaultImageVirtualPath;
            }

            path = path.Trim().Replace('\\', '/');

            if (path.StartsWith("~/"))
            {
                return path;
            }

            if (path.StartsWith("/"))
            {
                return "~" + path;
            }

            if (path.StartsWith("Images/", StringComparison.OrdinalIgnoreCase))
            {
                return "~/" + path;
            }

            return "~/Images/" + path;
        }

        // ==================== KIỂM TRA ẢNH CÓ TỒN TẠI ====================
        private static bool FileExistsAtVirtualPath(string virtualPath)
        {
            if (string.IsNullOrWhiteSpace(virtualPath))
            {
                return false;
            }

            try
            {
                string physicalPath = HostingEnvironment.MapPath(virtualPath);

                if (!string.IsNullOrWhiteSpace(physicalPath) &&
                    File.Exists(physicalPath))
                {
                    return true;
                }

                // Kiểm tra bổ sung theo thư mục ứng dụng
                string appDomainBase = AppDomain.CurrentDomain.BaseDirectory;

                if (!string.IsNullOrWhiteSpace(appDomainBase))
                {
                    string cleanPath = virtualPath
                        .TrimStart('~', '/')
                        .Replace('/', Path.DirectorySeparatorChar);

                    string localPath = Path.Combine(appDomainBase, cleanPath);

                    if (File.Exists(localPath))
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());
            }

            return false;
        }

        // ==================== KIỂM TRA ẢNH SẢN PHẨM HỢP LỆ ====================
        public static bool HasValidImage(string dbImage)
        {
            if (string.IsNullOrWhiteSpace(dbImage))
            {
                return false;
            }

            string trimmed = dbImage.Trim();

            // Chấp nhận đường dẫn ảnh trực tuyến
            if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Ảnh mặc định không được tính là ảnh riêng của sản phẩm
            if (trimmed.IndexOf(
                "default-tea.png",
                StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            // Kiểm tra đường dẫn chính
            string appRelative = ToAppRelativePath(trimmed);

            if (FileExistsAtVirtualPath(appRelative))
            {
                return true;
            }

            // Kiểm tra ảnh theo tên tệp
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

        // ==================== THÔNG TIN PLACEHOLDER ====================
        public class ProductPlaceholderDetails
        {
            public string ProductName { get; set; }
            public string CategoryName { get; set; }
            public string RatioAndOrientation { get; set; }
            public string Composition { get; set; }
            public string Background { get; set; }
        }

        // ==================== TẠO MÔ TẢ ẢNH THAY THẾ ====================
        public static ProductPlaceholderDetails GetPlaceholderDetails(
            string productName,
            string categoryName = null,
            bool isDetailView = false)
        {
            string name = string.IsNullOrWhiteSpace(productName)
                ? "Thức uống MilkTea Store"
                : productName.Trim();

            string lowerName = name.ToLowerInvariant();
            string lowerCat = (categoryName ?? string.Empty).ToLowerInvariant();

            string ratioAndOrientation = isDetailView
                ? "Tỷ lệ 1:1 (khung vuông cận cảnh)"
                : "Tỷ lệ 4:3 (khung ngang trực diện)";

            string composition;

            // Cà phê
            if (lowerName.Contains("cà phê") ||
                lowerName.Contains("cafe") ||
                lowerCat.Contains("cà phê") ||
                lowerCat.Contains("cafe"))
            {
                composition = "Ly cà phê đậm đà với sắc nâu cánh gián sánh mịn, phân tầng sữa và cà phê tinh tế, bọt crema bồng bềnh.";
            }

            // Soda
            else if (lowerName.Contains("soda") ||
                     lowerCat.Contains("soda"))
            {
                composition = "Ly soda trong trẻo với đá viên, bọt khí, lát trái cây tươi và lá bạc hà trang trí.";
            }

            // Trà trái cây
            else if (lowerName.Contains("trái cây") ||
                     lowerName.Contains("hoa quả") ||
                     lowerCat.Contains("trái cây") ||
                     lowerCat.Contains("hoa quả") ||
                     lowerName.Contains("đào") ||
                     lowerName.Contains("cam") ||
                     lowerName.Contains("vải") ||
                     lowerName.Contains("chanh") ||
                     lowerName.Contains("dâu") ||
                     lowerName.Contains("tắc"))
            {
                composition = "Ly trà trái cây thanh mát, màu sắc trong trẻo tự nhiên, lát trái cây tươi mọng nước và lá bạc hà trang trí trên miệng ly.";
            }

            // Đá xay
            else if (lowerName.Contains("đá xay") ||
                     lowerCat.Contains("đá xay") ||
                     lowerName.Contains("smoothie"))
            {
                composition = "Ly đá xay bông mịn vun cao, phủ lớp kem tươi whipping béo ngậy, rưới xốt đậm vị và rắc topping phủ trên đỉnh.";
            }

            // Topping
            else if (lowerName.Contains("topping") ||
                     lowerCat.Contains("topping") ||
                     lowerName.Contains("trân châu") ||
                     lowerName.Contains("pudding") ||
                     lowerName.Contains("thạch"))
            {
                composition = "Chén sứ nhỏ đựng topping dẻo dai óng ánh, hạt trân châu hoặc thạch tròn đều, sáng bóng dưới ánh đèn studio.";
            }

            // Trà sữa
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

        // ==================== HIỂN THỊ PLACEHOLDER ====================
        public static MvcHtmlString RenderPlaceholder(
            string productName,
            string categoryName = null,
            bool isDetailView = false)
        {
            var details = GetPlaceholderDetails(
                productName,
                categoryName,
                isDetailView
            );

            var sb = new StringBuilder();

            string encName = HttpUtility.HtmlEncode(details.ProductName);
            string encRatio = HttpUtility.HtmlEncode(details.RatioAndOrientation);
            string encComp = HttpUtility.HtmlEncode(details.Composition);
            string encBg = HttpUtility.HtmlEncode(details.Background);

            // Placeholder tại trang chi tiết sản phẩm
            if (isDetailView)
            {
                sb.Append("<div class=\"product-placeholder-frame dt-placeholder-frame\" ");
                sb.Append("style=\"width:100%;height:100%;display:flex;flex-direction:column;");
                sb.Append("justify-content:center;align-items:center;padding:24px 20px;");
                sb.Append("background:#FAF7F0;border:2px dashed var(--border);");
                sb.Append("border-radius:12px;text-align:center;box-sizing:border-box;\">");

                sb.Append("<div class=\"font-weight-bold mb-3\" ");
                sb.Append("style=\"font-size:1.1rem;color:var(--heading);\">");
                sb.Append("Sản phẩm: ").Append(encName).Append("</div>");

                sb.Append("<div class=\"text-muted mb-2\" ");
                sb.Append("style=\"font-size:0.88rem;line-height:1.5;\">");
                sb.Append("<strong>Tỷ lệ &amp; Định dạng:</strong> ");
                sb.Append(encRatio).Append("</div>");

                sb.Append("<div class=\"text-muted mb-2\" ");
                sb.Append("style=\"font-size:0.88rem;line-height:1.5;max-width:92%;\">");
                sb.Append("<strong>Bố cục ảnh:</strong> ");
                sb.Append(encComp).Append("</div>");

                sb.Append("<div class=\"text-muted\" ");
                sb.Append("style=\"font-size:0.85rem;line-height:1.5;max-width:92%;\">");
                sb.Append("<strong>Hậu cảnh:</strong> ");
                sb.Append(encBg).Append("</div>");

                sb.Append("</div>");
            }

            // Placeholder tại danh sách sản phẩm
            else
            {
                sb.Append("<div class=\"product-placeholder-frame\" ");
                sb.Append("style=\"width:100%;height:100%;display:flex;");
                sb.Append("flex-direction:column;justify-content:center;align-items:center;");
                sb.Append("padding:10px 12px;background:#FFFDF8;");
                sb.Append("border:1px dashed var(--border);border-radius:10px;");
                sb.Append("text-align:center;box-sizing:border-box;\">");

                sb.Append("<div class=\"font-weight-bold mb-1\" ");
                sb.Append("style=\"font-size:0.85rem;color:var(--heading);");
                sb.Append("overflow:hidden;text-overflow:ellipsis;display:-webkit-box;");
                sb.Append("-webkit-box-orient:vertical;-webkit-line-clamp:1;width:100%;\">");
                sb.Append("Món: ").Append(encName).Append("</div>");

                sb.Append("<div class=\"text-muted mb-1\" ");
                sb.Append("style=\"font-size:0.75rem;line-height:1.35;\">");
                sb.Append("<strong>Tỷ lệ:</strong> ");
                sb.Append(encRatio).Append("</div>");

                sb.Append("<div class=\"text-muted mb-1\" ");
                sb.Append("style=\"font-size:0.73rem;line-height:1.35;");
                sb.Append("overflow:hidden;text-overflow:ellipsis;display:-webkit-box;");
                sb.Append("-webkit-box-orient:vertical;-webkit-line-clamp:2;\">");
                sb.Append("<strong>Bố cục:</strong> ");
                sb.Append(encComp).Append("</div>");

                sb.Append("<div class=\"text-muted\" ");
                sb.Append("style=\"font-size:0.72rem;line-height:1.3;");
                sb.Append("overflow:hidden;text-overflow:ellipsis;display:-webkit-box;");
                sb.Append("-webkit-box-orient:vertical;-webkit-line-clamp:1;\">");
                sb.Append("<strong>Hậu cảnh:</strong> ");
                sb.Append(encBg).Append("</div>");

                sb.Append("</div>");
            }

            return MvcHtmlString.Create(sb.ToString());
        }

        // ==================== KIỂM TRA VÀ LƯU ẢNH TẢI LÊN ====================
        public static bool TrySaveUploadedImage(
            HttpPostedFileBase file,
            HttpServerUtilityBase server,
            string productNameHint,
            out string savedDbPath,
            out string errorMessage)
        {
            savedDbPath = null;
            errorMessage = null;

            // Không bắt buộc chọn ảnh
            if (file == null || file.ContentLength == 0)
            {
                return true;
            }

            // Kiểm tra dung lượng tối đa 5 MB
            if (file.ContentLength > MaxImageBytes)
            {
                errorMessage = "Dung lượng ảnh không được vượt quá 5 MB.";
                return false;
            }

            if (server == null)
            {
                errorMessage = "Không xác định được máy chủ lưu ảnh.";
                return false;
            }

            try
            {
                // Kiểm tra phần mở rộng của tệp tải lên
                string originalExtension = Path.GetExtension(
                    file.FileName ?? string.Empty
                ).ToLowerInvariant();

                if (!AllowedExtensions.Contains(originalExtension))
                {
                    errorMessage = "Chỉ chấp nhận ảnh JPG, JPEG, PNG, GIF hoặc WEBP.";
                    return false;
                }

                // ==================== ĐỌC DỮ LIỆU ẢNH ====================
                Stream inputStream = file.InputStream;

                if (inputStream == null || !inputStream.CanRead)
                {
                    errorMessage = "Không thể đọc dữ liệu ảnh.";
                    return false;
                }

                // Đưa vị trí đọc về đầu tệp
                if (inputStream.CanSeek)
                {
                    inputStream.Position = 0;
                }

                byte[] imageBytes;

                // Đọc đầy đủ dữ liệu thay vì chỉ gọi Stream.Read một lần
                using (var memoryStream = new MemoryStream())
                {
                    byte[] buffer = new byte[8192];
                    int bytesRead;
                    long totalBytes = 0;

                    while ((bytesRead = inputStream.Read(
                        buffer, 0, buffer.Length)) > 0)
                    {
                        totalBytes += bytesRead;

                        if (totalBytes > MaxImageBytes)
                        {
                            errorMessage = "Dung lượng ảnh vượt quá 5 MB.";
                            return false;
                        }

                        memoryStream.Write(buffer, 0, bytesRead);
                    }

                    imageBytes = memoryStream.ToArray();
                }

                if (imageBytes.Length == 0)
                {
                    errorMessage = "Tệp ảnh không có dữ liệu.";
                    return false;
                }

                if (imageBytes.Length != file.ContentLength)
                {
                    errorMessage = "Dữ liệu ảnh tải lên không đầy đủ. Vui lòng chọn lại ảnh.";
                    return false;
                }

                // ==================== NHẬN DIỆN ĐỊNH DẠNG THẬT ====================
                string detectedExtension = DetectImageExtension(imageBytes);

                if (string.IsNullOrWhiteSpace(detectedExtension))
                {
                    string header = BitConverter.ToString(
                        imageBytes,
                        0,
                        Math.Min(12, imageBytes.Length)
                    );

                    System.Diagnostics.Trace.TraceWarning(
                        "Không nhận diện được ảnh. Extension: {0}, Header: {1}",
                        originalExtension,
                        header
                    );

                    errorMessage = "Không nhận diện được định dạng ảnh hợp lệ. " +
                                   "Vui lòng sử dụng ảnh JPG, PNG, GIF hoặc WEBP.";

                    return false;
                }

                // Kiểm tra cấu trúc cơ bản của ảnh
                if (!ValidateImageStructure(imageBytes, detectedExtension))
                {
                    errorMessage = "Tệp ảnh có thể đã bị hỏng hoặc thiếu dữ liệu.";
                    return false;
                }

                // Ghi nhận nếu phần mở rộng ban đầu khác định dạng thực tế
                string normalizedOriginal = originalExtension == ".jpeg"
                    ? ".jpg"
                    : originalExtension;

                if (!string.Equals(
                    normalizedOriginal,
                    detectedExtension,
                    StringComparison.OrdinalIgnoreCase))
                {
                    System.Diagnostics.Trace.TraceInformation(
                        "Điều chỉnh định dạng ảnh từ {0} thành {1}.",
                        originalExtension,
                        detectedExtension
                    );
                }

                // ==================== XÁC ĐỊNH THƯ MỤC LƯU ====================
                string imagesDir = server.MapPath("~/Images");

                if (string.IsNullOrWhiteSpace(imagesDir))
                {
                    errorMessage = "Không xác định được thư mục lưu ảnh.";
                    return false;
                }

                // Tạo thư mục Images nếu chưa tồn tại
                Directory.CreateDirectory(imagesDir);

                // ==================== TẠO TÊN ẢNH AN TOÀN ====================
                string safeSlug = BuildSafeSlug(productNameHint);
                string uniqueSuffix = Guid.NewGuid().ToString("N");

                // Sử dụng định dạng thật thay cho phần mở rộng ban đầu
                string fileName = string.IsNullOrWhiteSpace(safeSlug)
                    ? "sp_" + uniqueSuffix + detectedExtension
                    : "sp_" + safeSlug + "_" + uniqueSuffix + detectedExtension;

                // Đảm bảo đường dẫn không vượt giới hạn cột image
                if (("/Images/" + fileName).Length > 250)
                {
                    fileName = "sp_" + uniqueSuffix + detectedExtension;
                }

                string fullPath = Path.Combine(imagesDir, fileName);

                // ==================== LƯU ẢNH XUỐNG THƯ MỤC ====================
                using (var outputStream = new FileStream(
                    fullPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None))
                {
                    outputStream.Write(imageBytes, 0, imageBytes.Length);
                }

                // Kiểm tra ảnh đã được lưu thành công
                if (!File.Exists(fullPath))
                {
                    errorMessage = "Không thể lưu ảnh vào thư mục Images.";
                    return false;
                }

                // Đường dẫn sẽ được lưu vào cột image trong Database
                savedDbPath = "/Images/" + fileName;

                return true;
            }
            catch (UnauthorizedAccessException ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());
                errorMessage = "Ứng dụng không có quyền ghi ảnh vào thư mục Images.";
                return false;
            }
            catch (IOException ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());
                errorMessage = "Không thể đọc hoặc lưu tệp ảnh. Vui lòng thử lại.";
                return false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());
                errorMessage = "Đã xảy ra lỗi khi xử lý ảnh sản phẩm.";
                return false;
            }
        }

        // ==================== NHẬN DIỆN ĐỊNH DẠNG ẢNH ====================
        private static string DetectImageExtension(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 4)
            {
                return null;
            }

            // JPG / JPEG
            if (bytes[0] == 0xFF &&
                bytes[1] == 0xD8 &&
                bytes[2] == 0xFF)
            {
                return ".jpg";
            }

            // PNG
            if (bytes.Length >= 8 &&
                bytes[0] == 0x89 &&
                bytes[1] == 0x50 &&
                bytes[2] == 0x4E &&
                bytes[3] == 0x47 &&
                bytes[4] == 0x0D &&
                bytes[5] == 0x0A &&
                bytes[6] == 0x1A &&
                bytes[7] == 0x0A)
            {
                return ".png";
            }

            // GIF87a hoặc GIF89a
            if (bytes.Length >= 6 &&
                bytes[0] == 0x47 &&
                bytes[1] == 0x49 &&
                bytes[2] == 0x46 &&
                bytes[3] == 0x38 &&
                (bytes[4] == 0x37 || bytes[4] == 0x39) &&
                bytes[5] == 0x61)
            {
                return ".gif";
            }

            // WEBP
            if (bytes.Length >= 12 &&
                bytes[0] == 0x52 &&
                bytes[1] == 0x49 &&
                bytes[2] == 0x46 &&
                bytes[3] == 0x46 &&
                bytes[8] == 0x57 &&
                bytes[9] == 0x45 &&
                bytes[10] == 0x42 &&
                bytes[11] == 0x50)
            {
                return ".webp";
            }

            return null;
        }

        // ==================== KIỂM TRA CẤU TRÚC CƠ BẢN CỦA ẢNH ====================
        private static bool ValidateImageStructure(
            byte[] bytes,
            string extension)
        {
            if (bytes == null || bytes.Length == 0)
            {
                return false;
            }

            // Kiểm tra chữ ký ảnh trước
            string detectedExtension = DetectImageExtension(bytes);

            if (!string.Equals(
                extension,
                detectedExtension,
                StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            switch (extension)
            {
                // ==================== JPEG ====================
                case ".jpg":
                case ".jpeg":
                    if (bytes.Length < 4)
                    {
                        return false;
                    }

                    // Kiểm tra dấu bắt đầu JPEG
                    if (bytes[0] != 0xFF || bytes[1] != 0xD8)
                    {
                        return false;
                    }

                    // Tìm dấu kết thúc JPEG
                    for (int i = bytes.Length - 2; i >= 2; i--)
                    {
                        if (bytes[i] == 0xFF &&
                            bytes[i + 1] == 0xD9)
                        {
                            return true;
                        }
                    }

                    return false;

                // ==================== PNG ====================
                case ".png":
                    if (bytes.Length < 33)
                    {
                        return false;
                    }

                    // Kiểm tra khối IHDR đầu tiên
                    return bytes[8] == 0x00 &&
                           bytes[9] == 0x00 &&
                           bytes[10] == 0x00 &&
                           bytes[11] == 0x0D &&
                           bytes[12] == 0x49 &&
                           bytes[13] == 0x48 &&
                           bytes[14] == 0x44 &&
                           bytes[15] == 0x52;

                // ==================== GIF ====================
                case ".gif":
                    return bytes.Length >= 14 &&
                           bytes[bytes.Length - 1] == 0x3B;

                // ==================== WEBP ====================
                case ".webp":
                    if (bytes.Length < 20)
                    {
                        return false;
                    }

                    string chunkType = Encoding.ASCII.GetString(
                        bytes,
                        12,
                        4
                    );

                    return chunkType == "VP8 " ||
                           chunkType == "VP8L" ||
                           chunkType == "VP8X";

                default:
                    return false;
            }
        }

        // ==================== CHUYỂN TÊN SẢN PHẨM THÀNH TÊN FILE ====================
        private static string BuildSafeSlug(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return string.Empty;
            }

            // Chuyển tiếng Việt có dấu thành không dấu
            string normalized = input
                .Trim()
                .ToLowerInvariant()
                .Replace('đ', 'd')
                .Normalize(NormalizationForm.FormD);

            var sb = new StringBuilder();
            bool lastDash = false;

            foreach (char c in normalized)
            {
                var category = CharUnicodeInfo.GetUnicodeCategory(c);

                if (category == UnicodeCategory.NonSpacingMark)
                {
                    continue;
                }

                // Chỉ cho phép chữ cái tiếng Anh và chữ số
                if ((c >= 'a' && c <= 'z') ||
                    (c >= '0' && c <= '9'))
                {
                    sb.Append(c);
                    lastDash = false;
                }

                // Thay các ký tự khác bằng dấu gạch ngang
                else if (!lastDash && sb.Length > 0)
                {
                    sb.Append('-');
                    lastDash = true;
                }

                // Giới hạn độ dài tên tệp
                if (sb.Length >= 40)
                {
                    break;
                }
            }

            return sb.ToString().Trim('-');
        }
    }
}