using System;
using System.Globalization;

namespace WebApplication4.Helpers
{
    public static class DateInputHelper
    {
        public const string DinhDangNgay = "dd'/'MM'/'yyyy";
        public const string DinhDangNgayGio = DinhDangNgay + " HH:mm";

        private static readonly string[] SupportedFormats =
        {
            "yyyy-MM-dd",
            "dd/MM/yyyy",
            "d/M/yyyy",
            "dd-MM-yyyy",
            "d-M-yyyy"
        };

        private static readonly string[] DinhDangNgayGioHoTro =
        {
            DinhDangNgayGio,
            "d'/'M'/'yyyy H:mm",
            "yyyy-MM-dd'T'HH:mm"
        };

        public static bool TryParseDate(string input, out DateTime result)
        {
            result = default(DateTime);
            if (string.IsNullOrWhiteSpace(input)) return false;

            string trimmed = input.Trim();
            if (DateTime.TryParseExact(
                trimmed,
                SupportedFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out result))
            {
                result = result.Date;
                return true;
            }

            if (DateTime.TryParse(trimmed, CultureInfo.GetCultureInfo("vi-VN"), DateTimeStyles.None, out result))
            {
                result = result.Date;
                return true;
            }

            return false;
        }

        // Đọc giờ người dùng nhập và mốc ISO từ các biểu mẫu đã mở trước khi cập nhật.
        public static bool ThuDocNgayGio(string input, out DateTime result)
        {
            return DateTime.TryParseExact(input?.Trim(), DinhDangNgayGioHoTro, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out result);
        }
    }
}
