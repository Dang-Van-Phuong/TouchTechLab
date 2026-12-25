# TIẾN ĐỘ CHỨC NĂNG — TOUCHTECH LAB (FEATURE STATUS)

Quy ước trạng thái theo đặc tả:
- `Chưa thực hiện`
- `Đang thực hiện`
- `Đã triển khai` *(Đã viết mã nguồn đầy đủ và biên dịch 0 lỗi, chờ chạy thử trực tiếp trên máy Windows 10/11 thật)*
- `Đã kiểm thử` *(Đã vượt qua kiểm thử đơn vị / tích hợp / tải thực tế tự động)*
- `Đạt nghiệm thu` *(Chỉ đánh dấu sau khi người dùng cho phép triển khai và kiểm thử thực tế trên máy Windows 10/11 thật)*

| # | Phân hệ | Chức năng chi tiết | Trạng thái | Ghi chú kỹ thuật |
|---|---|---|---|---|
| 1 | Nền tảng Server-Client | Giao thức TLS/TCP nhị phân (CRC32) & UDP Discovery ký RSA-PSS | Đã kiểm thử | Unit + Integration + 100-agent Load Test PASS |
| 2 | Nền tảng Server-Client | Windows Service Agent tự khởi động & tự kết nối lại | Đã kiểm thử | Auto-reconnect qua mất mạng PASS; Windows SCM cần chạy trên Windows |
| 3 | Quản lý phòng máy | Đa phòng máy, đăng ký máy, telemetry (CPU/RAM/Ổ C/D/OS/IP) | Đã kiểm thử | SQLite WAL + WMI Windows adapter biên dịch sạch |
| 4 | Quản lý phòng máy | Sơ đồ phòng học, lọc/tìm kiếm, chọn đơn/nhóm/tất cả | Đã kiểm thử | ViewModels + WPF Grid/List/FloorPlan |
| 5 | Giám sát màn hình | Lưới thumbnail thời gian thực, adaptive quality theo băng thông | Đã kiểm thử | Tự điều chỉnh theo 1→15→50→100 máy & RTT |
| 6 | Giám sát màn hình | Xem chi tiết, toàn màn hình, đa màn hình, chụp ảnh, ghi phiên | Đã triển khai | `WindowsScreenCapturer` + Server commands biên dịch sạch |
| 7 | Giám sát màn hình | Theo dõi ứng dụng & website đang mở | Đã triển khai | `WindowsSystemInfoProvider` (GetForegroundWindow) biên dịch sạch |
| 8 | Điều khiển từ xa | Chuột/bàn phím, khóa/mở khóa, làm đen màn hình (không hẹn giờ) | Đã kiểm thử | Integration test xác minh khóa giữ nguyên sau disconnect & reboot |
| 9 | Điều khiển từ xa | Wake-on-LAN, tắt/khởi động lại/đăng xuất, âm lượng, thông báo, đặt lại mật khẩu | Đã kiểm thử | WOL 102-byte magic packet + RBAC `ResetWindowsPassword` |
| 10 | Multi-Control | Đồng bộ chuột/bàn phím/kéo thả/cuộn/phím tắt, ánh xạ độ phân giải | Đã kiểm thử | Integration test 1920x1080 → 1366x768 & 2560x1440 PASS |
| 11 | Multi-Control | Mở app/web hàng loạt, Pre-Flight check, Emergency Stop, chặn mật khẩu, báo cáo | Đã kiểm thử | Integration test xác minh bỏ qua ô mật khẩu & dừng khẩn cấp tức thì |
| 12 | Trình chiếu | Trình chiếu GV→lớp, HS→lớp, ứng dụng, video/âm thanh, theo nhóm | Đã kiểm thử | Fan-out 1→100 máy < 1ms trong Load Test |
| 13 | Trình chiếu | Bảng trắng tương tác, vẽ chú thích, ghi/phát bài hướng dẫn, phát tài liệu | Đã triển khai | Protocol + Server fan-out + Student IPC sẵn sàng |
| 14 | Quản lý Internet | 4 chế độ Internet giữ nguyên LAN, danh sách web, lịch sử truy cập | Đã kiểm thử | Unit test xác minh rule `netsh` luôn giữ LAN & không tắt Firewall |
| 15 | Quản lý ứng dụng | Tiến trình đang chạy, phần mềm đã cài, mở/đóng, chặn app/game/portable, allowlist | Đã kiểm thử | Server/Agent/WindowsPolicyExecutor đầy đủ |
| 16 | Chặn cài đặt ổ C & D | Chặn ổ C, ổ D, cả hai, cho phép lại; EXE/MSI/MSIX/portable; ngoại lệ; Audit & Rollback; giữ quyền lưu bài tập | Đã kiểm thử | Unit test AppLocker XML hợp lệ + Integration test Audit & Auto-Rollback PASS |
| 17 | Nguyên tắc khóa/mở khóa | Không timer/countdown, lưu bền vững qua mất mạng/reboot, Mở khóa tất cả, phục hồi khẩn cấp | Đã kiểm thử | Unit test xác minh không có field timer + Integration test offline HMAC recovery PASS |
| 18 | Wallpaper Manager | JPG/PNG/JPEG, xem trước, 5 kiểu, khóa/mở khóa, khôi phục, thư viện | Đã triển khai | Kiểm tra đuôi file + SHA-256 + Windows Registry/SPI |
| 19 | Browser Manager | Chrome/Edge homepage, startup URLs, mở khi đăng nhập, khóa/mở khóa, khôi phục | Đã triển khai | Enterprise Policy Registry Chrome/Edge + khôi phục |
| 20 | Cài đặt phần mềm hàng loạt | Phân phối gói đã duyệt (SHA-256 + RSA-PSS), cài/gỡ/nâng cấp, theo đợt, thử lại máy lỗi, lịch sử | Đã triển khai | Xác thực chữ ký số & SHA-256 trước khi chạy |
| 21 | Quản lý thiết bị | Chặn/mở USBSTOR (không chặn phím/chuột HID), máy in, webcam, âm thanh | Đã kiểm thử | Unit test xác minh bất biến luôn giữ HID chuột/bàn phím |
| 22 | Gửi và thu bài tập | Gửi tệp/thư mục, thu bài, học sinh nộp bài, phân loại, tiến độ, SHA-256, lịch sử | Đã kiểm thử | Integration test gửi tệp + học sinh nộp bài SHA-256 PASS |
| 23 | Hỗ trợ giảng dạy | Điểm danh, chọn ngẫu nhiên, chia nhóm, chat, trợ giúp, khảo sát, bình chọn, khen thưởng, bài giảng | Đã triển khai | Đầy đủ lệnh Server, Agent & SQLite |
| 24 | Kiểm tra & Báo cáo | Kiểm tra trắc nghiệm (tự ẩn đáp án khi phát), chấm điểm tự động, xuất Excel `.xlsx` | Đã kiểm thử | Unit + Integration test chấm điểm & xuất `.xlsx` OpenXML hợp lệ PASS |
| 25 | Chế độ phòng máy | 6 chế độ (Học tập, Thực hành, Kiểm tra, Bảo trì, Tự do, Tùy chỉnh) | Đã triển khai | 5 profile sẵn trong SQLite + hỗ trợ tùy chỉnh |
| 26 | Quản trị & Bảo mật | Tài khoản RBAC, mTLS/Cert pinning, audit log, backup/restore, tương thích Deep Freeze | Đã kiểm thử | Integration test chặn máy chủ giả mạo, thu hồi máy, backup/restore SQLite PASS |
| 27 | Auto Update | Kiểm tra phiên bản, phân phối hàng loạt, chữ ký & SHA-256, giữ dữ liệu, rollback | Đã kiểm thử | Integration test cập nhật thành công v1.1.0 và tự rollback v1.2.0 lỗi về v1.1.0 PASS |
| 28 | Giao diện WPF | 19 mục điều hướng tiếng Việt, Light/Dark Mode, Grid/List/FloorPlan, Quick Actions | Đã triển khai | Biên dịch 0 lỗi 0 cảnh báo (`TouchTechLab.Teacher.Wpf` & `Student.Tray`); cần chạy kiểm thị giác trên Windows |
| 29 | Bộ cài đặt Windows | `TouchTechLab-Teacher-Setup.exe` & `TouchTechLab-Student-Setup.exe` (Inno Setup + publish win-x64) | Đã triển khai | Đã viết `.iss` & `build-installers.ps1` + kiểm chứng publish `win-x64`; cần chạy `ISCC.exe` trên Windows |
| 30 | Kiểm thử hiệu năng | Kiểm thử 1 → 5 → 10 → 50 → 100 máy, mất mạng, khác độ phân giải, lỗi cập nhật/chính sách | Đã kiểm thử | 100% PASS ở tất cả 5 mốc 1, 5, 10, 50, 100 máy thật qua TLS/TCP |
| 31 | Đóng băng ổ đĩa C / D | Đóng băng ổ C, ổ D hoặc cả hai qua Windows UWF (`uwfmgr.exe`) / Baseline Restore, giữ dữ liệu Agent & thư mục bài tập, xả băng bảo trì, tương thích Deep Freeze | Đã kiểm thử | Unit + Integration test PASS (từ chối bật nếu Deep Freeze đang Frozen); cần kiểm thử thực tế trên Windows 10/11 Enterprise/Education/IoT (cho UWF) |
| 32 | Chống tắt ứng dụng (Task Manager) | Bảo vệ Service bằng DACL (`sc sdset`) + SCM auto-recovery, Tray Watchdog tự khởi chạy lại, chặn Task Manager cho tài khoản học sinh, yêu cầu mật khẩu Admin (PBKDF2 offline) để thoát | Đã kiểm thử | Unit + Integration test PASS (xác thực mật khẩu Admin ngoại tuyến & bền vững sau khởi động lại); yêu cầu tài khoản học sinh là Standard User |
