(function () {
    "use strict";

    // Dashboard tìm trong báo cáo đang mở. Các danh sách quản lý gửi GET tới Controller.
    var searchForm = document.getElementById("adminSearchForm");
    if (searchForm.dataset.searchDashboard === "true") {
        var searchInput = document.getElementById("adminSearchInput");
        var searchStatus = document.getElementById("adminSearchStatus");
        function normalize(value) {
            return value.toLowerCase().normalize("NFD")
                .replace(/[\u0300-\u036f]/g, "").replace(/đ/g, "d").replace(/\s+/g, " ").trim();
        }
        function filterDashboard() {
            var terms = normalize(searchInput.value).split(" ").filter(Boolean);
            var count = 0;
            document.querySelectorAll("#adminSearchContent table tbody tr, #adminSearchContent [data-admin-search-item]").forEach(function (row) {
                if (row.querySelector("td[colspan]") || row.closest(".modal")) {
                    return;
                }
                var content = normalize(row.dataset.adminSearch || Array.from(row.cells || []).map(function (cell) {
                    return cell.textContent;
                }).join(" ") || row.textContent);
                var matches = terms.every(function (term) { return content.includes(term); });
                row.classList.toggle("admin-search-hidden", !matches);
                if (matches && row.getClientRects().length) {
                    count++;
                }
            });
            searchStatus.hidden = !terms.length;
            searchStatus.textContent = "Tìm thấy " + count + " dòng phù hợp trong báo cáo đang mở.";
        }
        searchInput.addEventListener("input", filterDashboard);
        searchForm.addEventListener("submit", function (event) {
            event.preventDefault();
            filterDashboard();
        });
    }
    document.querySelectorAll("#sidebar-wrapper .list-group-item.active").forEach(function (link) {
        link.setAttribute("aria-current", "page");
    });

    // Dùng biểu tượng bên dưới khi ảnh từ máy chủ hoặc nguồn bên ngoài bị lỗi.
    document.querySelectorAll("[data-admin-thumb]").forEach(function (image) {
        var hideBrokenImage = function () { image.hidden = true; };
        image.addEventListener("error", hideBrokenImage);
        if (image.complete && !image.naturalWidth) {
            hideBrokenImage();
        }
    });

    // Giữ nguyên biểu mẫu POST và token. Nội dung lấy từ thuộc tính đã được Razor mã hóa.
    var dialog = document.getElementById("adminConfirmModal");
    var dialogTitle = document.getElementById("adminConfirmTitle");
    var dialogIcon = document.getElementById("adminConfirmIcon");
    var dialogSubject = document.getElementById("adminConfirmSubject");
    var dialogMessage = document.getElementById("adminConfirmMessage");
    var confirmButton = document.getElementById("adminConfirmSubmit");
    var activeForm = null;
    var approvedForm = null;
    var trigger = null;
    var submittedForms = new Map();

    function lockForm(form, button) {
        if (button) {
            button.disabled = true;
        }
        submittedForms.set(form, button);
        form.setAttribute("aria-busy", "true");
    }

    document.querySelectorAll("form[data-admin-save], form[data-admin-confirm]").forEach(function (form) {
        form.addEventListener("submit", function (event) {
            if (event.defaultPrevented) {
                return;
            }
            if (submittedForms.has(form)) {
                event.preventDefault();
                return;
            }
            var button = event.submitter || form.querySelector('button[type="submit"]');
            if (!form.hasAttribute("data-admin-confirm") || approvedForm === form) {
                lockForm(form, button);
                return;
            }
            event.preventDefault();
            var status = form.elements.newStatus;
            var action = status ? status.selectedOptions[0].dataset : form.dataset;
            if (!window.bootstrap) {
                if (window.confirm(form.dataset.subject + "\n" + action.message)) {
                    lockForm(form, button);
                    form.submit();
                }
                return;
            }
            activeForm = form;
            trigger = button;
            dialogTitle.textContent = action.title;
            dialogSubject.textContent = form.dataset.subject;
            dialogMessage.textContent = action.message;
            dialogIcon.className = action.icon;
            var isDanger = action.danger === "true";
            dialog.classList.toggle("is-danger", isDanger);
            confirmButton.classList.toggle("mt-admin-danger", isDanger);
            confirmButton.classList.toggle("mt-admin-primary", !isDanger);
            bootstrap.Modal.getOrCreateInstance(dialog).show(button);
        });
    });

    confirmButton.addEventListener("click", function () {
        if (!activeForm || submittedForms.has(activeForm)) {
            return;
        }
        approvedForm = activeForm;
        activeForm.requestSubmit();
        approvedForm = null;
        confirmButton.disabled = submittedForms.has(activeForm);
    });
    dialog.addEventListener("shown.bs.modal", function () {
        dialog.querySelector(".modal-footer [data-bs-dismiss]").focus();
    });
    dialog.addEventListener("hidden.bs.modal", function () {
        if (trigger && !trigger.disabled) {
            trigger.focus();
        }
        activeForm = null;
        trigger = null;
        confirmButton.disabled = false;
    });
    window.addEventListener("pageshow", function (event) {
        if (event.persisted) {
            submittedForms.forEach(function (button, form) {
                if (button) {
                    button.disabled = false;
                }
                form.removeAttribute("aria-busy");
            });
            submittedForms.clear();
            if (window.bootstrap && activeForm) {
                bootstrap.Modal.getInstance(dialog).hide();
            }
        }
    });

    // Nhận diện định dạng qua chữ ký tệp trước khi giải mã ảnh xem trước.
    function detectImageType(bytes) {
        var signature = Array.from(bytes);
        var header = String.fromCharCode.apply(null, signature);
        if (header.startsWith("\xFF\xD8\xFF")) {
            return "image/jpeg";
        }
        if (header.startsWith("\x89PNG\r\n\x1A\n")) {
            return "image/png";
        }
        if (/^GIF8[79]a/.test(header)) {
            return "image/gif";
        }
        if (header.startsWith("RIFF") && header.slice(8) === "WEBP") {
            return "image/webp";
        }
        return "";
    }

    document.querySelectorAll("[data-admin-upload]").forEach(function (upload) {
        var input = upload.querySelector('input[type="file"]');
        var drop = upload.querySelector(".mt-admin-drop");
        var preview = upload.querySelector("img");
        var placeholder = upload.querySelector("[data-image-placeholder]");
        var description = upload.querySelector("[data-image-description]");
        var clear = upload.querySelector("[data-image-clear]");
        var error = upload.querySelector("[data-image-error]");
        var serverError = upload.querySelector("[data-image-server-error]");
        var currentImage = upload.dataset.currentImage;
        var objectUrl = "";
        var selection = 0;

        function showImage(source) {
            preview.hidden = !source;
            placeholder.hidden = !!source;
            if (source) {
                preview.src = source;
            } else {
                preview.removeAttribute("src");
            }
        }
        function resetPreview() {
            if (objectUrl) {
                URL.revokeObjectURL(objectUrl);
                objectUrl = "";
            }
            showImage(currentImage);
            description.textContent = currentImage ? "Ảnh hiện tại · Bấm hoặc kéo thả để đổi ảnh." : "JPG, JPEG, PNG, GIF hoặc WEBP · Tối đa 5 MB.";
        }
        function setError(message) {
            input.value = "";
            input.setCustomValidity(message);
            error.textContent = message;
            resetPreview();
            clear.hidden = false;
        }
        function clearSelection() {
            selection++;
            input.value = "";
            input.setCustomValidity("");
            error.textContent = "";
            serverError.hidden = true;
            clear.hidden = true;
            resetPreview();
        }
        function validateImage(file) {
            var currentSelection = ++selection;
            serverError.hidden = true;
            input.setCustomValidity("");
            error.textContent = "";
            clear.hidden = !file;
            resetPreview();
            if (!file) {
                return;
            }
            if (!/\.(jpe?g|png|gif|webp)$/i.test(file.name) || !file.size || file.size > Number(upload.dataset.maxBytes)) {
                setError("Chọn ảnh JPG, JPEG, PNG, GIF hoặc WEBP có dung lượng từ 1 byte đến 5 MB.");
                return;
            }
            description.textContent = "Đang kiểm tra ảnh…";
            input.setCustomValidity("Chờ kiểm tra ảnh đã chọn.");
            file.slice(0, 12).arrayBuffer().then(function (buffer) {
                if (currentSelection !== selection) {
                    return;
                }
                var type = detectImageType(new Uint8Array(buffer));
                if (!type) {
                    setError("Nội dung tệp không phải định dạng ảnh được hỗ trợ.");
                    return;
                }
                var image = new Image();
                objectUrl = URL.createObjectURL(new Blob([file], { type: type }));
                image.onload = function () {
                    if (currentSelection === selection) {
                        showImage(objectUrl);
                        description.textContent = file.name + " · " + new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 1 }).format(file.size / 1024) + " KB";
                        input.setCustomValidity("");
                    }
                };
                image.onerror = function () {
                    if (currentSelection === selection) {
                        setError("Không đọc được ảnh đã chọn. Vui lòng chọn tệp khác.");
                    }
                };
                image.src = objectUrl;
            }).catch(function () {
                if (currentSelection === selection) {
                    setError("Không đọc được tệp. Vui lòng chọn lại ảnh.");
                }
            });
        }

        preview.addEventListener("error", function () {
            if (currentImage && preview.getAttribute("src") === currentImage) {
                currentImage = "";
                showImage("");
                if (!input.files.length) {
                    description.textContent = "Không tải được ảnh hiện tại. Bạn có thể chọn ảnh thay thế.";
                }
            }
        });
        if (preview.complete && !preview.naturalWidth && currentImage) {
            currentImage = "";
            resetPreview();
        }
        if (serverError.textContent.trim()) {
            clear.hidden = false;
        }
        input.addEventListener("change", function () { validateImage(input.files[0]); });
        clear.addEventListener("click", clearSelection);
        drop.addEventListener("dragover", function (event) {
            event.preventDefault();
            drop.classList.add("is-dragover");
        });
        drop.addEventListener("dragleave", function () { drop.classList.remove("is-dragover"); });
        drop.addEventListener("drop", function (event) {
            event.preventDefault();
            drop.classList.remove("is-dragover");
            var file = event.dataTransfer.files[0];
            if (!file) {
                return;
            }
            try {
                var transfer = new DataTransfer();
                transfer.items.add(file);
                input.files = transfer.files;
                validateImage(file);
            } catch (error) {
                selection++;
                setError("Trình duyệt không hỗ trợ kéo thả. Vui lòng bấm để chọn ảnh.");
            }
        });
    });

    // Giữ yêu cầu kiểm tra nhanh khuyến mãi qua Action JSON hiện có.
    var promoPreview = document.getElementById("promoPreviewForm");
    if (promoPreview) {
        promoPreview.addEventListener("submit", function (event) {
            event.preventDefault();
            var button = promoPreview.querySelector('button[type="submit"]');
            if (button.disabled) {
                return;
            }
            var result = document.getElementById("promoPreviewResult");
            var body = new URLSearchParams(new FormData(promoPreview));
            button.disabled = true;
            result.hidden = true;
            fetch(promoPreview.action, { method: "POST", body: body })
                .then(function (response) {
                    if (!response.ok) {
                        throw new Error("Yêu cầu kiểm tra thất bại.");
                    }
                    return response.json();
                })
                .then(function (data) {
                    result.className = "alert mt-3 mb-0 " + (data.isValid ? "alert-success" : "alert-warning");
                    result.textContent = data.message + (data.isValid
                        ? " · Số tiền giảm: " + data.discountAmountFormatted + " · Còn phải trả: " + data.totalAfterDiscountFormatted
                        : "");
                })
                .catch(function () {
                    result.className = "alert alert-danger mt-3 mb-0";
                    result.textContent = "Không thể kiểm tra mã khuyến mãi. Vui lòng thử lại.";
                })
                .finally(function () {
                    result.hidden = false;
                    button.disabled = false;
                });
        });
    }
})();
