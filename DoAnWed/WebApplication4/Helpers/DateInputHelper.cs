using System;
using System.Globalization;

namespace WebApplication4.Helpers
{
    public static class DateInputHelper
    {
        private static readonly string[] SupportedFormats =
        {
            "yyyy-MM-dd",
            "dd/MM/yyyy",
            "d/M/yyyy",
            "dd-MM-yyyy",
            "d-M-yyyy"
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
    }
}
