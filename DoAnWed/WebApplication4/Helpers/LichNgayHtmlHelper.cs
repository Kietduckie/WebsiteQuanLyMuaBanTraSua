using System;
using System.Web.Mvc;
using System.Web.Mvc.Html;

namespace WebApplication4.Helpers
{
    public static class LichNgayHtmlHelper
    {
        // Hiển thị ngày theo định dạng của cửa hàng và giữ lịch trình duyệt làm công cụ chọn.
        public static MvcHtmlString OChonNgay(this HtmlHelper html, string ten, string giaTri, object thuocTinh, bool coGio = false)
        {
            var thongTin = HtmlHelper.AnonymousObjectToHtmlAttributes(thuocTinh);
            thongTin["type"] = "text";
            thongTin["placeholder"] = coGio ? "dd/MM/yyyy HH:mm" : "dd/MM/yyyy";
            thongTin["maxlength"] = coGio ? 16 : 10;
            thongTin["autocomplete"] = "off";
            thongTin["data-nhap-ngay"] = coGio ? "ngay-gio" : "ngay";

            var lich = new TagBuilder("input");
            lich.MergeAttribute("type", coGio ? "datetime-local" : "date");
            lich.MergeAttribute("class", "lich-ngay-native");
            lich.MergeAttribute("aria-hidden", "true");
            lich.MergeAttribute("tabindex", "-1");
            if (thongTin.TryGetValue("min", out var min))
            {
                lich.MergeAttribute("min", Convert.ToString(min));
                thongTin.Remove("min");
            }
            if (thongTin.TryGetValue("max", out var max))
            {
                lich.MergeAttribute("max", Convert.ToString(max));
                thongTin.Remove("max");
            }

            var nut = new TagBuilder("button");
            nut.MergeAttribute("type", "button");
            nut.MergeAttribute("class", "lich-ngay-nut");
            nut.MergeAttribute("aria-label", coGio ? "Mở lịch chọn ngày giờ" : "Mở lịch chọn ngày");
            nut.MergeAttribute("hidden", "hidden");
            nut.InnerHtml = "<i class=\"fa-regular fa-calendar\" aria-hidden=\"true\"></i>";

            var nhom = new TagBuilder("span");
            nhom.AddCssClass("lich-ngay");
            nhom.InnerHtml = html.TextBox(ten, giaTri, thongTin).ToHtmlString()
                + lich.ToString(TagRenderMode.SelfClosing) + nut.ToString();
            return MvcHtmlString.Create(nhom.ToString());
        }
    }
}
