# LỊCH SỬ PHIÊN BẢN — TOUCHTECH LAB (CHANGELOG.md)

Định dạng theo chuẩn Keep a Changelog và Semantic Versioning (`MAJOR.MINOR.PATCH`).

## [1.1.0] - 2026-12-25

### Added
- **Đóng băng ổ đĩa C / D (Drive Freeze):** Tích hợp đóng băng ổ C, ổ D hoặc cả hai thông qua Windows Unified Write Filter (`uwfmgr.exe` trên Windows 10/11 Enterprise/Education/IoT) và chế độ dự phòng `BaselineRestore` (`robocopy /MIR`); tự động loại trừ `C:\ProgramData\TouchTechLab\Agent` và thư mục bài tập (mặc định `D:\BaiTap`); phát hiện và tránh xung đột với Deep Freeze đang bật; hỗ trợ xả băng bảo trì và nút thao tác nhanh trên thanh Ribbon + Inspector.
- **Chống tắt ứng dụng bằng Task Manager & Mật khẩu thoát Admin (Tamper Protection):** Bảo vệ `TouchTechLabStudentService` bằng DACL (`sc sdset`) và SCM tự phục hồi, Watchdog tự khởi chạy lại `TouchTechLab.Student.Tray` nếu bị đóng, tùy chọn chặn mở Task Manager (`DisableTaskMgr`) cho tài khoản học sinh, chặn đóng cửa sổ/Alt+F4 nếu chưa nhập đúng **Mật khẩu Quản trị viên** (băm PBKDF2-SHA512, xác thực ngoại tuyến).
- **Giao diện Modern Warm Minimalism & Thanh công cụ ngang Ribbon:** Thiết kế lại toàn bộ UI/UX với bảng màu trắng kem (`#F8F7F2`) và đỏ đất nung (`#9B3F26`), font Segoe UI Variable, thanh công cụ ngang 1 chạm, 3 chế độ xem (Lưới 16:9 / Bảng / Sơ đồ phòng), Inspector Panel 10 thẻ thu gọn được.

## [1.0.0] - 2026-12-25

### Added
- **Giai đoạn 1 — Nền tảng Server – Client:** Solution 15 project theo Clean Architecture + SOLID + MVVM, giao thức nhị phân `TTL1` trên TLS 1.2/1.3 kèm CRC32, UDP LAN Discovery ký RSA-PSS chống giả mạo máy chủ, xác thực & phân quyền RBAC, PBKDF2-SHA512, SQLite WAL với backup/restore, Student Agent tự kết nối lại.
- **Giai đoạn 2 — Giám sát & Điều khiển từ xa:** Adaptive screen streaming cho 1–100 máy, đa màn hình, chụp ảnh, ghi phiên, chuột/bàn phím Win32 `SendInput`, Wake-on-LAN, điều khiển nguồn, nguyên tắc khóa bền vững không hẹn giờ kèm `Mở khóa tất cả` và phục hồi khẩn cấp ngoại tuyến HMAC-SHA256.
- **Giai đoạn 3 — Multi-Control & Trình chiếu:** Đồng bộ thao tác hàng loạt chuẩn hóa tọa độ đa độ phân giải, Pre-Flight Check, bộ lọc bỏ qua ô mật khẩu, Dừng khẩn cấp tức thì; trình chiếu fan-out và bảng trắng tương tác.
- **Giai đoạn 4 — Chính sách Internet, Ứng dụng, Chặn cài đặt ổ C/D & Triển khai phần mềm:** Firewall chặn Internet luôn giữ mạng LAN, quản lý ứng dụng & portable, bộ sinh chính sách AppLocker XML chặn cài đặt ổ C/D/cả hai có `AuditOnly`, ngoại lệ, `Rollback` và giữ nguyên quyền lưu bài tập; cài đặt phần mềm phê duyệt theo đợt có SHA-256 + RSA-PSS.
- **Giai đoạn 5 — Hình nền, Trình duyệt, Thiết bị & Chế độ phòng máy:** Wallpaper Manager (JPG/PNG/JPEG, 5 kiểu, khóa/khôi phục), Browser Manager (Chrome/Edge Enterprise Policy), Device Manager (`USBSTOR` không bao giờ chặn bàn phím/chuột HID), 6 chế độ phòng máy.
- **Giai đoạn 6 — Gửi/Thu bài & Giảng dạy:** Gửi tệp/thư mục, thu bài & nộp bài phân loại theo máy/học sinh kèm SHA-256, điểm danh, chọn ngẫu nhiên, chia nhóm, chat, yêu cầu trợ giúp, bình chọn, khen thưởng, kế hoạch bài học, trắc nghiệm chấm điểm tự động và xuất Excel `.xlsx`.
- **Giai đoạn 7 — Giao diện WPF, Windows Service & Auto-Update:** `TouchTechLab.Teacher.Wpf` (19 mục điều hướng tiếng Việt, Light/Dark Mode, Grid/List/FloorPlan, Quick Actions), `TouchTechLab.Student.Service` (Windows Service + Named Pipe IPC), `TouchTechLab.Student.Tray` (hiển thị minh bạch + LockOverlay không hẹn giờ), Auto-Update kiểm tra chữ ký/SHA-256 và tự động rollback khi lỗi.
- **Giai đoạn 8 — Kiểm thử hiệu năng:** Đạt 100% PASS trên 14 Unit Tests, 5 Integration Tests và 5 mốc chịu tải thực tế **1 → 5 → 10 → 50 → 100 máy học sinh** qua TLS/TCP.
- **Giai đoạn 9 & 10 — Bộ cài đặt & Tài liệu:** Script Inno Setup `TouchTechLab-Teacher.iss`, `TouchTechLab-Student.iss`, `build-installers.ps1` và đầy đủ 9 tài liệu chuẩn dự án.
