// Gắn bộ lọc món, bảng xem giá và tùy chọn thời gian vào biểu mẫu Flash Sale.
(function khoiTaoTrangFlashSale() {
    "use strict";

    const form = document.getElementById("flashSaleForm");
    if (!form) return;

    const loai = form.elements.DiscountType;
    const mucGiam = form.elements.DiscountValue;
    const batDau = form.elements.StartsAt;
    const batDauNgay = document.getElementById("StartNow");
    const timMon = document.getElementById("saleProductSearch");
    const mon = Array.from(form.querySelectorAll("[data-sale-product]"));
    const bangGia = document.getElementById("salePricePreview");
    const tienVnd = new Intl.NumberFormat("vi-VN", { style: "currency", currency: "VND" });

    // Bỏ dấu để tìm được tên món dù admin gõ tiếng Việt không dấu.
    function chuanHoaTuKhoa(value) {
        return value.toLocaleLowerCase("vi-VN").normalize("NFD").replace(/[\u0300-\u036f]/g, "").replace(/đ/g, "d").trim();
    }

    // Lọc danh sách hiển thị và giữ nguyên lựa chọn của admin.
    function locDanhSachMon() {
        const tuKhoa = chuanHoaTuKhoa(timMon.value);
        let coKetQua = false;
        mon.forEach(item => {
            const checkbox = item.querySelector("input");
            item.hidden = !chuanHoaTuKhoa(checkbox.dataset.name + " " + checkbox.dataset.category).includes(tuKhoa);
            if (!item.hidden) coKetQua = true;
        });
        document.getElementById("saleProductEmpty").hidden = coKetQua;
    }

    // Đặt giới hạn cho mức giảm rồi dựng bảng giá của toàn bộ món đã chọn.
    function capNhatGiaXemTruoc() {
        const theoPhanTram = loai.value === "percent";
        mucGiam.min = theoPhanTram ? "0.01" : "1";
        mucGiam.step = theoPhanTram ? "0.01" : "1";
        if (theoPhanTram) mucGiam.max = "100";
        else mucGiam.removeAttribute("max");

        const giam = mucGiam.validity.valid ? Number(mucGiam.value) : 0;
        bangGia.textContent = "";
        mon.forEach(item => {
            const checkbox = item.querySelector("input");
            if (!checkbox.checked) return;

            const gia = Number(checkbox.dataset.price);
            const giaGiam = theoPhanTram
                ? Math.floor((Math.round(gia * 100) * (10000 - Math.round(giam * 100)) + 500000) / 1000000)
                : Math.round(gia - giam);
            const dong = document.createElement("li");
            const ten = document.createElement("strong");
            const giaCu = document.createElement("del");
            const giaMoi = document.createElement("strong");
            const capGia = document.createElement("span");
            ten.textContent = checkbox.dataset.name;
            giaCu.textContent = tienVnd.format(gia);
            giaMoi.textContent = giam > 0 ? tienVnd.format(Math.max(0, Math.min(gia, giaGiam))) : "—";
            giaMoi.className = "mt-admin-money";
            capGia.append(giaCu, giaMoi);
            dong.append(ten, capGia);
            bangGia.append(dong);
        });
        document.getElementById("salePreviewEmpty").hidden = bangGia.children.length > 0;
    }

    // Dùng đồng hồ máy chủ khi admin chọn bắt đầu ngay.
    function capNhatCachBatDau() {
        batDau.disabled = batDauNgay.checked;
        batDau.required = !batDauNgay.checked;
    }

    timMon.addEventListener("input", locDanhSachMon);
    form.addEventListener("change", capNhatGiaXemTruoc);
    mucGiam.addEventListener("input", capNhatGiaXemTruoc);
    batDauNgay.addEventListener("change", capNhatCachBatDau);
    capNhatCachBatDau();
    capNhatGiaXemTruoc();
})();
