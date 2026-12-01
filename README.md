# WebsiteQuanLyMuaBanTraSua

## Cấu hình Google Maps cho chọn địa chỉ giao hàng

Cửa sổ chọn địa chỉ giao hàng hỗ trợ tìm kiếm và chọn vị trí qua Google Maps (tùy chọn).

1. **Tạo và bật API trên Google Cloud Console**:
   - Bật **Maps JavaScript API**
   - Bật **Places API (New)** (`AutocompleteSuggestion`, `Place.fetchFields`)
   - Bật **Geocoding API** (tìm kiếm theo text và dịch ngược tọa độ từ bản đồ)
2. **Giới hạn khóa API (HTTP referrers)**:
   - Giới hạn khóa theo HTTP referrer cho domain chạy ứng dụng (ví dụ `http://localhost:*/*` khi phát triển và `https://yourdomain.com/*` khi triển khai).
3. **Cấu hình khóa**:
   - Đặt biến môi trường `GOOGLE_MAPS_API_KEY`, hoặc điền vào `GoogleMapsApiKey` trong [Web.config](DoAnWed/WebApplication4/Web.config).
4. **Map ID (tùy chọn)**:
   - Đặt `GoogleMapsMapId` trong [Web.config](DoAnWed/WebApplication4/Web.config) (hoặc biến môi trường `GOOGLE_MAPS_MAP_ID`) để dùng `AdvancedMarkerElement`.
   - Nếu bỏ trống `GoogleMapsMapId`, hệ thống dùng `Marker` kéo thả cổ điển chỉ với khóa Maps JavaScript API.
5. **Chế độ nhập thủ công (Fallback)**:
   - Khi chưa cấu hình API key hoặc Google Maps bị lỗi/không khả dụng, tính năng gợi ý địa chỉ và bản đồ trực tiếp sẽ không hoạt động; người dùng vẫn có thể nhập và xác nhận địa chỉ thủ công bình thường.

## Cơ sở dữ liệu Voucher & Vòng quay may mắn

Chạy script `DoAnWed/WebApplication4/App_Data/Migration_VoucherWallet_RewardWheel.sql` trên cơ sở dữ liệu SQL của ứng dụng để bật lưu trữ bền vững cho ví voucher và vòng quay may mắn.
