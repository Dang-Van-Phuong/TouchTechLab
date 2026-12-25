# ĐẶC TẢ DỰ ÁN — TOUCHTECH LAB

**Phiên bản tài liệu:** 1.0.0  
**Trạng thái:** Đang triển khai  
**Nền tảng mục tiêu:** Windows 10 (1809+) và Windows 11 (x64), mạng LAN nội bộ (không phụ thuộc Internet)  
**Quy mô thiết kế:** 50–100 máy học sinh kết nối đồng thời trên mỗi phòng máy, hỗ trợ quản lý đa phòng máy.

---

## 1. Tổng quan sản phẩm

**TouchTech Lab** là hệ thống phần mềm quản lý phòng máy tính chuyên nghiệp dành cho trường học và trung tâm đào tạo, bao gồm hai ứng dụng Windows hoạt động trong mạng LAN:

1. **TouchTech Lab Teacher** (`TouchTechLab.Teacher.Wpf` + `TouchTechLab.Server`): Ứng dụng máy giáo viên tích hợp máy chủ điều phối LAN, cơ sở dữ liệu SQLite, bảng điều khiển giám sát thời gian thực, điều khiển từ xa, đồng bộ thao tác Multi-Control, trình chiếu, quản lý chính sách, giảng dạy và tự động cập nhật.
2. **TouchTech Lab Student** (`TouchTechLab.Student.Service` + `TouchTechLab.Student.Tray`): Windows Service chạy nền ở Session 0 với quyền hệ thống để thực thi chính sách bền vững, tự khởi động cùng Windows và tự kết nối lại khi mất mạng; kết hợp tiến trình trợ giúp phiên người dùng (Tray Helper) hiển thị trạng thái giám sát minh bạch, màn hình khóa, trình chiếu, trò chuyện và làm bài kiểm tra.

## 2. Yêu cầu kỹ thuật cốt lõi

| Hạng mục | Quy chuẩn áp dụng |
|---|---|
| Ngôn ngữ & Runtime | C# 12, .NET 8.0 LTS (`net8.0` cho lõi đa nền tảng, `net8.0-windows` cho WPF & Windows Service) |
| Giao diện | WPF + MVVM (`CommunityToolkit.Mvvm`), tiếng Việt chuẩn, Light Mode & Dark Mode, nhận diện thương hiệu TouchTech Lab độc lập |
| Cơ sở dữ liệu | SQLite (`Microsoft.Data.Sqlite`, WAL mode, migration có phiên bản, sao lưu & phục hồi) |
| Giao thức mạng | TLS 1.3 / TLS 1.2 trên TCP (length-prefixed binary framing + JSON/binary payload) cho điều khiển & dữ liệu; UDP Discovery (mạng LAN) và UDP/TCP Adaptive Stream cho màn hình & trình chiếu |
| Bảo mật | Xác thực hai chiều bằng chứng chỉ X.509 (mTLS / fingerprint pinning), RBAC (Super Admin, Giáo viên, Kỹ thuật viên, Học sinh), PBKDF2-SHA512 / Argon2-compatible key derivation, SHA-256 + Ed25519/RSA-PSS kiểm tra tính toàn vẹn bộ cài và bản cập nhật |

## 3. Phạm vi chức năng (21 phân hệ)

1. **Quản lý phòng máy:** Đa phòng máy, đăng ký & nhận diện máy, thông số phần cứng (tên máy, IP, người dùng, OS, CPU, RAM, ổ C/D), trạng thái (`Online`, `Offline`, `Locked`, `Updating`), chọn đơn/nhóm/toàn phòng, sơ đồ phòng học kéo-thả, tìm kiếm/lọc, lưu cấu hình.
2. **Giám sát màn hình:** Lưới thumbnail thời gian thực cho toàn bộ máy, xem chi tiết/toàn màn hình, hỗ trợ đa màn hình, chụp ảnh, ghi phiên hỗ trợ có cấp quyền, theo dõi ứng dụng & website đang mở, tự động điều chỉnh chất lượng/FPS theo băng thông.
3. **Điều khiển từ xa:** Chuột & bàn phím, khóa/mở khóa chuột bàn phím, làm đen/khôi phục màn hình, Wake-on-LAN, tắt máy, khởi động lại, đăng xuất, xác thực Windows hợp lệ, quản lý desktop, mở/đóng ứng dụng, mở tệp/thư mục/website, âm lượng, gửi thông báo, đặt lại mật khẩu (quản trị viên được cấp quyền).
4. **Đồng bộ thao tác hàng loạt (Multi-Control):** Đồng bộ chuột, bàn phím, nhấp chuột, kéo thả, cuộn, phím tắt, mở ứng dụng/website đồng thời theo nhóm hoặc toàn phòng; bắt đầu/tạm dừng/tiếp tục/kết thúc; phím dừng khẩn cấp (`Ctrl+Alt+Pause` / `Ctrl+Shift+Escape` / nút khẩn cấp); ánh xạ tọa độ chuẩn hóa `[0..1]` xử lý khác biệt độ phân giải; kiểm tra ứng dụng đích trước khi đồng bộ; báo cáo kết quả từng máy; **tuyệt đối không đồng bộ mật khẩu/ô xác thực hoặc thao tác ngoài phiên được phép**.
5. **Trình chiếu:** Trình chiếu màn hình giáo viên xuống lớp, màn hình 1 học sinh cho cả lớp, trình chiếu ứng dụng, video & âm thanh, toàn màn hình/cửa sổ, theo nhóm, bảng trắng tương tác, vẽ/đánh dấu trên màn hình, ghi & phát lại bài hướng dẫn, mở nhanh ứng dụng/website, phát tài liệu học tập.
6. **Quản lý Internet:** 4 chế độ (`AllowAll`, `BlockAll`, `AllowListOnly`, `BlockList`), danh sách website, lịch sử truy cập được phép, chính sách theo máy/nhóm/phòng; **khi chặn Internet luôn giữ nguyên lưu lượng mạng LAN (RFC1918 & subnet Teacher/Student)**.
7. **Quản lý ứng dụng:** Danh sách tiến trình đang chạy, phần mềm đã cài đặt, mở/đóng từ xa, chặn ứng dụng/trò chơi, chế độ chỉ cho phép ứng dụng được duyệt, kiểm soát ứng dụng portable, lịch sử sử dụng.
8. **Chặn cài đặt phần mềm ổ C và ổ D (Bắt buộc):** Chặn độc lập ổ C, ổ D, cả hai ổ hoặc cho phép lại; kiểm soát trình cài đặt `EXE`, `MSI`, `MSIX`, `APPX`, `MSP`, `BAT`/`PS1` cài đặt và phần mềm portable; danh sách ngoại lệ đã duyệt; dựa trên cơ chế AppLocker / App Control for Business (WDAC) / Software Restriction Policies + giám sát thực thi Windows hợp lệ; **không khóa quyền ghi ổ C/D** để học sinh lưu bài tập bình thường; có chế độ **Audit/Dry-Run** trước khi áp dụng và cơ chế **Rollback** khôi phục tự động khi lỗi.
9. **Nguyên tắc khóa & mở khóa (Bắt buộc toàn hệ thống):**
   - Khóa/mở khóa hoàn toàn do giáo viên có thẩm quyền quyết định.
   - **Không có hẹn giờ khóa, không có đồng hồ đếm ngược, không tự động mở khóa theo thời gian, không tự động mở khóa khi kết thúc tiết học, không tự động mở khóa khi mất mạng hoặc đóng Teacher Console.**
   - Trạng thái khóa được lưu bền vững cục bộ trên máy học sinh (`policy_state.json` có chữ ký toàn vẹn) và đồng bộ lại khi kết nối.
   - Có nút **Mở khóa tất cả** trên Teacher Console và cơ chế **Phục hồi khẩn cấp** dành cho quản trị viên được xác thực (mã khôi phục một lần xác thực cục bộ bằng HMAC/TOTP offline).
10. **Wallpaper Manager:** Hỗ trợ `JPG`, `PNG`, `JPEG`, xem trước, 5 kiểu hiển thị (`Fill`, `Fit`, `Stretch`, `Center`, `Tile`), áp dụng theo máy/nhóm/phòng, khóa/mở khóa quyền đổi hình nền, khôi phục hình nền cũ, thư viện hình nền.
11. **Browser Manager:** Mở đồng thời nhiều URL, đặt trang chủ Chrome & Edge, đặt danh sách trang khởi động, tự động mở website khi đăng nhập Windows, khóa/mở khóa quyền thay đổi qua Windows Policy Registry (`HKLM\SOFTWARE\Policies\Google\Chrome` & `Microsoft\Edge`), khôi phục cấu hình cũ, quản lý theo phòng máy.
12. **Cài đặt phần mềm hàng loạt:** Chỉ phân phối gói đã phê duyệt và kiểm tra SHA-256/chữ ký từ máy chủ; cài đặt, gỡ cài đặt, nâng cấp; theo dõi tiến độ từng máy, thử lại máy lỗi, lưu lịch sử, triển khai theo đợt (batching/wave) để không nghẽn LAN; **không cho phép thực thi shell tùy ý hoặc tệp không rõ nguồn gốc**.
13. **Quản lý thiết bị:** Chặn/cho phép USB lưu trữ (`USBSTOR` — **tuyệt đối không chặn HID bàn phím/chuột USB**), máy in, webcam, âm thanh, kiểm soát sao chép dữ liệu lưu trữ ngoài, quản lý thiết bị ngoại vi.
14. **Gửi và thu bài tập:** Gửi tệp/thư mục, chọn thư mục đích & tự tạo thư mục hợp lệ, thu bài tập, học sinh nộp bài, tự động phân loại theo `TênMáy_TênHọcSinh`, thanh tiến độ, kiểm tra SHA-256, lịch sử truyền tệp.
15. **Hỗ trợ giảng dạy:** Điểm danh, chọn ngẫu nhiên học sinh, chia nhóm & trưởng nhóm, gửi thông báo, trò chuyện, yêu cầu trợ giúp, khảo sát, bình chọn, khen thưởng, kế hoạch bài học, kiểm tra trắc nghiệm & chấm điểm tự động, thống kê & xuất báo cáo Excel (`.xlsx`).
16. **Chế độ phòng máy:** Bộ chính sách cấu hình sẵn & tùy chỉnh (`Học tập`, `Thực hành`, `Kiểm tra`, `Bảo trì`, `Tự do`, `Tùy chỉnh`) do giáo viên/quản trị viên chủ động kích hoạt.
17. **Quản trị & Bảo mật:** Tài khoản & RBAC, xác thực hai chiều, mã hóa TLS, kiểm tra quyền trên mọi lệnh, chống giả mạo máy chủ, đăng ký/thu hồi thiết bị, nhật ký hoạt động, sao lưu/phục hồi cấu hình, tương thích Deep Freeze (phát hiện trạng thái Frozen/Thawed, không vô hiệu hóa Deep Freeze/Defender/Firewall), hiển thị trạng thái giám sát minh bạch trên máy học sinh.
18. **Tự động cập nhật (Auto Update):** Kiểm tra phiên bản từ máy chủ LAN, phân phối hàng loạt theo đợt, kiểm tra chữ ký & SHA-256, giữ nguyên dữ liệu/cấu hình, tự động rollback nếu dịch vụ mới không khởi động thành công, không tự cập nhật giữa giờ học (phải do quản trị viên kích hoạt).
19. **Bộ cài đặt Windows:** `TouchTechLab-Teacher-Setup.exe` và `TouchTechLab-Student-Setup.exe` (self-contained .NET 8 x64 + Inno Setup), hỗ trợ cấu hình máy chủ, đăng ký thiết bị, sửa chữa, nâng cấp, gỡ cài đặt hợp lệ.
