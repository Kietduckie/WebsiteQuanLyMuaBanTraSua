// Đồng bộ ô ngày của cửa hàng với bộ chọn lịch của trình duyệt.
window.LichNgay = (function khoiTaoLichNgay() {
    "use strict";

    // Chuyển ngày nhập thành ISO để kiểm tra và so sánh theo đúng thứ tự thời gian.
    function docNgay(value, coGio = false) {
        const mau = coGio
            ? /^(\d{1,2})\/(\d{1,2})\/(\d{4})\s+(\d{1,2}):(\d{2})$/
            : /^(\d{1,2})\/(\d{1,2})\/(\d{4})$/;
        const daCat = value.trim();
        const laIso = /^\d{4}-\d{2}-\d{2}(?:T\d{2}:\d{2})?$/.test(daCat);
        const khop = mau.exec(laIso ? hienThiNgay(daCat) : daCat);
        if (!khop) return "";

        const [, ngay, thang, nam, gio, phut] = khop;
        const ngayKiemTra = new Date(0);
        ngayKiemTra.setUTCFullYear(Number(nam), Number(thang) - 1, Number(ngay));
        if (Number(nam) < 1 || ngayKiemTra.getUTCFullYear() !== Number(nam)
            || ngayKiemTra.getUTCMonth() + 1 !== Number(thang) || ngayKiemTra.getUTCDate() !== Number(ngay)
            || (coGio && (Number(gio) > 23 || Number(phut) > 59))) return "";

        const iso = nam + "-" + thang.padStart(2, "0") + "-" + ngay.padStart(2, "0");
        return coGio ? iso + "T" + gio.padStart(2, "0") + ":" + phut : iso;
    }

    // Đổi giá trị ISO của lịch thành ngày hoặc ngày giờ hiển thị trong ô nhập.
    function hienThiNgay(iso) {
        if (!iso) return "";
        const [ngayIso, gio] = iso.split("T");
        const [nam, thang, ngay] = ngayIso.split("-");
        return ngay + "/" + thang + "/" + nam + (gio ? " " + gio : "");
    }

    // Cập nhật ngày được phép chọn khi khoảng lọc đơn hàng thay đổi.
    function capNhatGioiHan(oNhap, min, max) {
        const lich = oNhap.closest(".lich-ngay").querySelector(".lich-ngay-native");
        lich.min = min;
        lich.max = max;
        if (!lich.validity.valid) lich.value = "";
    }

    // Gắn lịch, phản hồi nhập sai và giữ ô nhập hoạt động trên trình duyệt chỉ hỗ trợ gõ ngày.
    function ganLich(nhom) {
        const oNhap = nhom.querySelector("[data-nhap-ngay]");
        const lich = nhom.querySelector(".lich-ngay-native");
        const nut = nhom.querySelector(".lich-ngay-nut");
        const coGio = oNhap.dataset.nhapNgay === "ngay-gio";

        // Chỉ đặt giá trị cho lịch khi ngày nằm trong khoảng được chọn.
        function dongBoGiaTriLich() {
            const iso = docNgay(oNhap.value, coGio);
            lich.value = iso && (!lich.min || iso >= lich.min) && (!lich.max || iso <= lich.max) ? iso : "";
            return iso;
        }

        // Báo lỗi định dạng trên ô nhập hiển thị cho người dùng.
        function dongBoLich() {
            const iso = dongBoGiaTriLich();
            oNhap.setCustomValidity(oNhap.value.trim() && !iso
                ? "Nhập ngày hợp lệ theo định dạng " + oNhap.placeholder + "." : "");
        }

        // Thêm số 0 còn thiếu khi người dùng rời ô ngày hợp lệ.
        function chuanHoaNgay() {
            const iso = docNgay(oNhap.value, coGio);
            if (iso) oNhap.value = hienThiNgay(iso);
        }

        // Chép ngày đã chọn từ lịch vào ô gửi đi và chạy kiểm tra của biểu mẫu.
        function chonNgay() {
            oNhap.value = hienThiNgay(lich.value);
            oNhap.dispatchEvent(new Event("input", { bubbles: true }));
            oNhap.dispatchEvent(new Event("change", { bubbles: true }));
        }

        // Gọi lịch trực tiếp từ thao tác của người dùng để trình duyệt cho phép mở.
        function moLich() {
            if (oNhap.disabled) return;
            dongBoGiaTriLich();
            try {
                lich.showPicker();
            } catch (error) {
                oNhap.focus();
            }
        }

        oNhap.addEventListener("input", dongBoLich);
        oNhap.addEventListener("blur", chuanHoaNgay);
        chuanHoaNgay();
        dongBoLich();
        if (typeof lich.showPicker === "function" && lich.type !== "text") {
            nhom.classList.add("co-nut-lich");
            nut.hidden = false;
            lich.addEventListener("change", chonNgay);
            nut.addEventListener("click", moLich);
        }
    }

    document.querySelectorAll(".lich-ngay").forEach(ganLich);
    return { docNgay, hienThiNgay, capNhatGioiHan };
})();
