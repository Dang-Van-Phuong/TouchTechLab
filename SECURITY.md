# KIẾN TRÚC & YÊU CẦU BẢO MẬT — TOUCHTECH LAB (SECURITY.md)

## 1. Nguyên tắc bảo mật nền tảng

1. **Phạm vi hợp pháp & Minh bạch:** TouchTech Lab chỉ hoạt động trên máy tính thuộc phạm vi quản lý do nhà trường cài đặt có chủ đích. Trên máy học sinh, ứng dụng `TouchTechLab.Student.Tray` luôn hiển thị biểu tượng khay hệ thống và trạng thái giám sát/kết nối minh bạch.
2. **Không thu thập mật khẩu hay ghi phím bí mật (No Keylogging / No Credential Harvesting):**
   - Không có bất kỳ tính năng ghi phím nền (keylogger) nào.
   - Multi-Control kiểm tra ngữ cảnh cửa sổ đích trước khi phát phím; tự động bỏ qua các ô mật khẩu, màn hình đăng nhập Windows (Winlogon/UAC Secure Desktop) và hộp thoại xác thực.
3. **Không lưu mật khẩu dạng văn bản thuần (No Plaintext Passwords):**
   - Mật khẩu tài khoản quản trị/giáo viên/kỹ thuật viên/học sinh được băm bằng `PBKDF2-HMAC-SHA512` (210.000 vòng lặp, salt ngẫu nhiên 16 byte mỗi tài khoản, so sánh hằng thời gian `CryptographicOperations.FixedTimeEquals`).
4. **Không vô hiệu hóa cơ chế bảo vệ của hệ điều hành:**
   - Tuyệt đối không tắt Windows Defender, Windows Firewall hoặc Deep Freeze.
   - Mọi quy tắc tường lửa chỉ tạo/gỡ các rule riêng có tiền tố `TouchTechLab_` thông qua API/lệnh quản trị hợp lệ của Windows.
5. **Không thực thi lệnh tùy ý (No Arbitrary Remote Shell):**
   - Mọi lệnh từ Server đến Agent phải thuộc tập lệnh có cấu trúc chặt chẽ (`MessageType` được định nghĩa trước).
   - Bộ cài đặt phần mềm hàng loạt chỉ chấp nhận gói đã đăng ký trong kho phê duyệt có mã băm `SHA-256` và chữ ký số `RSA-PSS` khớp trước khi chạy.

## 2. Xác thực & Mã hóa mạng LAN

- **Mã hóa tầng truyền tải:** 100% kết nối điều khiển, tệp tin và chính sách chạy trên `TLS 1.2 / TLS 1.3` (`SslStream`).
- **Chống giả mạo máy chủ (Anti-Rogue Server):**
  - Khi khởi tạo Teacher Server lần đầu, hệ thống sinh cặp chứng chỉ nội bộ X.509 (`TouchTechLab Root CA` + `Teacher Server Certificate`, khóa ECDSA/RSA 2048-bit).
  - Trong quá trình đăng ký (Enrollment), Student Agent ghim (`Pin`) mã vân tay SHA-256 của CA/Server Certificate cùng mã thiết bị (`DeviceId`) và `DeviceSecret` sinh ngẫu nhiên 256-bit.
  - Nếu máy chủ lạ cố phát UDP Discovery hoặc mạo danh IP trong LAN, Student Agent từ chối kết nối do sai chứng chỉ ghim.
- **Chống kết nối trái phép & Thu hồi thiết bị:**
  - Mọi thiết bị học sinh phải trải qua quy trình đăng ký hợp lệ bằng `EnrollmentToken` (có chữ ký/hạn dùng khi thiết lập phòng máy) hoặc được giáo viên phê duyệt.
  - Quản trị viên có thể **Thu hồi thiết bị (Revoke)** bất kỳ lúc nào; danh sách thu hồi được kiểm tra ngay tại bước bắt tay xác thực và ngắt kết nối tức thì.

## 3. Phân quyền theo vai trò (RBAC)

Mọi lệnh trên Teacher Server đều đi qua `AuthorizationGuard.EnsurePermission(session, requiredPermission)` trước khi thực thi:

| Quyền hạn | Super Admin | Giáo viên | Kỹ thuật viên | Học sinh |
|---|:---:|:---:|:---:|:---:|
| Quản lý tài khoản & phân quyền | ✓ | ✗ | ✗ | ✗ |
| Quản lý phòng máy & đăng ký/thu hồi thiết bị | ✓ | ✓ (phòng được giao) | ✓ | ✗ |
| Giám sát màn hình & Điều khiển từ xa | ✓ | ✓ | ✓ | ✗ |
| Khóa / Mở khóa / Mở khóa tất cả | ✓ | ✓ | ✓ | ✗ |
| Multi-Control & Trình chiếu | ✓ | ✓ | ✗ | ✗ |
| Chính sách Internet, Ứng dụng, Chặn ổ C/D | ✓ | ✓ | ✓ | ✗ |
| Wallpaper, Browser, Thiết bị | ✓ | ✓ | ✓ | ✗ |
| Cài đặt phần mềm hàng loạt & Auto Update | ✓ | ✗ | ✓ | ✗ |
| Đặt lại mật khẩu Windows / Phục hồi khẩn cấp | ✓ | ✗ | ✓ (khi cấp quyền) | ✗ |
| Gửi/thu bài & Hỗ trợ giảng dạy | ✓ | ✓ | ✗ | Nộp bài / Làm bài / Chat |
| Xem nhật ký hoạt động & Sao lưu/Phục hồi | ✓ | Xem phòng mình | ✓ | ✗ |

## 4. Nguyên tắc khóa & Phục hồi khẩn cấp

- Trạng thái khóa trên máy học sinh được lưu bền vững tại tệp JSON được ký bằng `HMAC-SHA256` sử dụng khóa cục bộ gắn với máy (DPAPI `LocalMachine` trên Windows / file ACL 600 trên Linux test).
- Không có bất kỳ bộ đếm giờ hoặc cơ chế tự động mở khóa nào.
- **Cơ chế phục hồi khẩn cấp ngoại tuyến (Offline Emergency Recovery):**
  - Khi máy học sinh bị khóa nhưng mạng LAN gặp sự cố hoặc máy chủ hỏng, quản trị viên có quyền mở màn hình phục hồi trên máy học sinh để lấy `RecoveryChallenge` (gồm `DeviceId` + `Nonce` ngẫu nhiên 1 lần).
  - Trên công cụ quản trị (hoặc Teacher Console với quyền `EmergencyRecovery`), quản trị viên nhập `RecoveryChallenge` để sinh mã 8 ký tự `HMAC-SHA256(DeviceRecoveryKey, Challenge)`.
  - Nhập đúng mã này sẽ mở khóa máy học sinh cục bộ và ghi nhận sự kiện `EmergencyUnlock` vào nhật ký kiểm toán để đồng bộ về máy chủ ngay khi có mạng.

## 5. Nhật ký kiểm toán (Audit Logging)

Mọi thao tác nhạy cảm (đăng nhập, đăng xuất, khóa/mở khóa, đặt lại mật khẩu, thay đổi chính sách chặn C/D, chặn Internet, cài phần mềm, cập nhật, thu hồi thiết bị, phục hồi khẩn cấp) được ghi vào bảng `audit_logs` trong SQLite với thời gian UTC, tài khoản thực hiện, vai trò, danh sách máy đích, hành động, kết quả và chi tiết.
