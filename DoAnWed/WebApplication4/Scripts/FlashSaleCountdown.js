// Khởi động đồng hồ Flash Sale trên trang quản lý hoặc trang chủ.
(function khoiTaoDongHoFlashSale() {
    "use strict";

    const trang = document.querySelector("[data-sale-clock]");
    if (!trang) return;

    const thoiGianMayChu = Number(trang.dataset.saleClock);
    const taiLaiLuc = Number(trang.dataset.saleReloadAt);
    const lucMoTrang = Date.now();
    const chuongTrinh = Array.from(trang.querySelectorAll("[data-sale-end]"));
    const khuVucFlashSale = trang.querySelector("[data-sale-section]");
    let dongHo;

    // Hiển thị thời gian đếm ngược, kể cả chương trình kéo dài qua nhiều ngày.
    function dinhDangDemNguoc(ms) {
        const giay = Math.ceil(ms / 1000);
        const ngay = Math.floor(giay / 86400);
        const gio = Math.floor(giay / 3600) % 24;
        const phut = Math.floor(giay / 60) % 60;
        return (ngay > 0 ? ngay + " ngày " : "") +
            [gio, phut, giay % 60].map(phan => String(phan).padStart(2, "0")).join(":");
    }

    // So sánh với đồng hồ máy chủ để làm mới giao diện đúng lúc bắt đầu hoặc kết thúc.
    function capNhatDongHo() {
        const bayGio = thoiGianMayChu + (Date.now() - lucMoTrang);
        chuongTrinh.forEach(item => {
            const batDau = Number(item.dataset.saleStart);
            const ketThuc = Number(item.dataset.saleEnd);
            const sapBatDau = bayGio < batDau;
            const daHet = bayGio >= ketThuc;
            const trangThai = item.querySelector("[data-sale-status]");
            const demNguoc = item.querySelector("[data-sale-countdown]");

            if (trangThai) {
                trangThai.textContent = daHet ? "Đã kết thúc" : sapBatDau ? "Sắp diễn ra" : "Đang diễn ra";
                trangThai.classList.toggle("is-good", !daHet && !sapBatDau);
                trangThai.classList.toggle("is-wait", sapBatDau);
            }
            if (demNguoc) {
                demNguoc.textContent = daHet ? "" : (sapBatDau ? "Bắt đầu sau " : "Kết thúc sau ") +
                    dinhDangDemNguoc((sapBatDau ? batDau : ketThuc) - bayGio);
            }
            if (daHet && item.hasAttribute("data-sale-hide")) item.hidden = true;
        });

        if (khuVucFlashSale && chuongTrinh.every(item => item.hidden)) khuVucFlashSale.hidden = true;
        if (taiLaiLuc > 0 && bayGio >= taiLaiLuc) {
            window.clearInterval(dongHo);
            window.location.reload();
        }
    }

    if (chuongTrinh.length || taiLaiLuc > 0) {
        dongHo = window.setInterval(capNhatDongHo, 1000);
        capNhatDongHo();
    }
})();
