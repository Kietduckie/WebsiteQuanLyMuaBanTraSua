using System;
using System.ComponentModel;
using System.Globalization;
using System.Web.Mvc;

namespace WebApplication4.Helpers
{
    /// <summary>
    /// ModelBinder xử lý số thập phân linh hoạt giữa InvariantCulture (từ input type="number")
    /// và vi-VN (dấu phẩy), tránh lỗi culture="vi-VN" hiểu nhầm dấu chấm thập phân thành phân cách hàng nghìn.
    /// </summary>
    public class FlexibleDecimalViewModelBinder : DefaultModelBinder
    {
        protected override void BindProperty(
            ControllerContext controllerContext,
            ModelBindingContext bindingContext,
            PropertyDescriptor propertyDescriptor)
        {
            if (propertyDescriptor.PropertyType == typeof(decimal) ||
                propertyDescriptor.PropertyType == typeof(decimal?))
            {
                string fullName = CreateSubPropertyName(bindingContext.ModelName, propertyDescriptor.Name);
                var valueResult = bindingContext.ValueProvider.GetValue(fullName);
                bool isNullable = Nullable.GetUnderlyingType(propertyDescriptor.PropertyType) != null;

                if (valueResult == null || string.IsNullOrWhiteSpace(valueResult.AttemptedValue))
                {
                    if (isNullable)
                    {
                        SetProperty(controllerContext, bindingContext, propertyDescriptor, null);
                        return;
                    }
                }
                else
                {
                    bindingContext.ModelState.SetModelValue(fullName, valueResult);
                    if (FlexibleDecimalModelBinder.TryParseFlexibleDecimal(valueResult.AttemptedValue, out decimal parsed))
                    {
                        SetProperty(controllerContext, bindingContext, propertyDescriptor, parsed);
                        return;
                    }

                    bindingContext.ModelState.AddModelError(fullName, "Giá trị số không hợp lệ.");
                    SetProperty(controllerContext, bindingContext, propertyDescriptor, isNullable ? (object)null : 0m);
                    return;
                }
            }

            base.BindProperty(controllerContext, bindingContext, propertyDescriptor);
        }
    }

    public static class FlexibleDecimalModelBinder
    {
        public static bool TryParseFlexibleDecimal(string raw, out decimal result)
        {
            result = 0m;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string cleaned = raw.Trim().Replace(" ", "");

            // Nếu chỉ có dấu chấm (vd: "35000.50") -> ưu tiên InvariantCulture trước
            if (cleaned.Contains(".") && !cleaned.Contains(","))
            {
                int firstDot = cleaned.IndexOf('.');
                int lastDot = cleaned.LastIndexOf('.');
                if (firstDot == lastDot)
                {
                    if (decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out result))
                        return true;
                }
            }

            // Nếu chỉ có dấu phẩy (vd: "35000,50") -> parse theo vi-VN
            if (cleaned.Contains(",") && !cleaned.Contains("."))
            {
                int firstComma = cleaned.IndexOf(',');
                int lastComma = cleaned.LastIndexOf(',');
                if (firstComma == lastComma)
                {
                    if (decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.GetCultureInfo("vi-VN"), out result))
                        return true;
                }
            }

            if (decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out result))
                return true;

            return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.GetCultureInfo("vi-VN"), out result);
        }
    }
}
