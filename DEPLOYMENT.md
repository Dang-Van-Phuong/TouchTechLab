# HƯỚNG DẪN TRIỂN KHAI & ĐÓNG GÓI BỘ CÀI — TOUCHTECH LAB (DEPLOYMENT.md)

## 1. Tổng quan triển khai mạng LAN phòng máy

- **Cổng mạng nội bộ (TCP/UDP trên LAN):**
  - `TCP 48700`: Kênh điều khiển, telemetry, tệp tin, chính sách và cập nhật được mã hóa TLS 1.2/1.3.
  - `UDP 48701`: Khám phá tự động máy chủ Teacher trong LAN (chỉ nhận gói có chữ ký xác thực vân tay CA).
  - `UDP 48702`: Kênh phát trình chiếu (Broadcast stream) LAN tùy chọn.
  - `UDP 9`: Wake-on-LAN (Magic Packet) trong subnet LAN.
- **Không yêu cầu Internet:** Toàn bộ chứng chỉ CA, cơ sở dữ liệu SQLite, kho phần mềm và gói cập nhật nằm tại máy giáo viên / máy chủ LAN.

## 2. Đóng gói hai bộ cài Windows độc lập

Trên máy Windows 10/11 đã cài **.NET 8 SDK** và **Inno Setup 6**:

```powershell
cd installer
.\build-installers.ps1 -Version "1.0.0"
```

Kết quả đầu ra tại `dist\installers\`:
1. **`TouchTechLab-Teacher-Setup.exe`**:
   - Cài đặt self-contained (không yêu cầu máy trường cài sẵn .NET Runtime).
   - Khởi tạo thư mục dữ liệu `C:\ProgramData\TouchTechLab\Teacher\`, cơ sở dữ liệu SQLite, chứng chỉ CA nội bộ, mở rule Windows Firewall chỉ cho mạng LAN (`Private`/`Domain`).
   - Hỗ trợ Cài mới, Sửa chữa (Repair), Nâng cấp giữ nguyên dữ liệu (Upgrade) và Gỡ cài đặt hợp lệ (Uninstall).
2. **`TouchTechLab-Student-Setup.exe`**:
   - Cài đặt self-contained gồm `TouchTechLab.Student.Service.exe` (Windows Service `TouchTechLabStudentService`, tự động khởi động cùng Windows, cấu hình SCM tự phục hồi sau 5s nếu gặp sự cố) và `TouchTechLab.Student.Tray.exe` (tự động khởi động theo phiên đăng nhập người dùng).
   - Màn hình cấu hình trong bộ cài cho phép nhập **IP máy chủ Teacher**, **Tên phòng máy**, **Mã đăng ký (Enrollment Token)** và **Vân tay chứng chỉ máy chủ** (hoặc hỗ trợ tham số dòng lệnh cài đặt im lặng `/VERYSILENT /SERVER=... /ROOM=... /TOKEN=...` để triển khai nhanh).
   - Hỗ trợ Repair, Upgrade (giữ nguyên danh tính thiết bị & trạng thái chính sách) và Uninstall (chỉ khi có quyền Administrator).

## 3. Khuyến nghị tương thích Deep Freeze

- Nếu phòng máy cài **Deep Freeze**, hãy thực hiện theo thứ tự chuẩn của trường học:
  1. Chuyển máy học sinh sang trạng thái **Boot Thawed** bằng mật khẩu Deep Freeze của quản trị viên trường.
  2. Cài đặt `TouchTechLab-Student-Setup.exe` và đăng ký máy vào phòng máy.
  3. (Khuyến nghị) Trỏ thư mục `DataDir` của Agent vào phân vùng **ThawSpace** (ví dụ `T:\TouchTechLab\Agent`) để lưu nhật ký và trạng thái cục bộ qua mỗi lần khởi động lại; nếu không dùng ThawSpace, khi máy khởi động lại, Agent vẫn tự kết nối về Teacher Server và đồng bộ lại ngay chính sách hiện hành.
  4. Chuyển lại **Boot Frozen**.
- TouchTech Lab **không bao giờ** tự ý vô hiệu hóa Deep Freeze, Windows Defender hay Windows Firewall.

## 4. Triển khai chế độ Chặn cài đặt ổ C & ổ D an toàn

1. Luôn bật chế độ **Kiểm thử chính sách (`AuditOnly`)** trong 1 tiết học mẫu để xem nhật ký tiến trình nào sẽ bị ảnh hưởng.
2. Bổ sung các phần mềm học tập (ví dụ trình biên dịch, IDE, phần mềm mô phỏng) vào **Danh sách ngoại lệ**.
3. Chuyển sang **Áp dụng (`Enforce`)** cho 1 máy thử nghiệm trước khi triển khai cả phòng máy.
4. Nếu xảy ra sự cố chính sách, sử dụng nút **Khôi phục chính sách trước đó (Rollback)** ngay trên Teacher Console.

## 5. Phục hồi khẩn cấp khi mất mạng

- Khi máy học sinh đang ở trạng thái khóa mà mạng LAN hỏng hoặc máy chủ Teacher gặp sự cố:
  1. Trên màn hình khóa của máy học sinh, quản trị viên nhấn **Phục hồi khẩn cấp (Quản trị viên)** để lấy chuỗi `Challenge` (8 ký tự).
  2. Dùng màn hình **Quản trị → Phục hồi khẩn cấp** trên Teacher Console (hoặc công cụ offline của Super Admin với khóa phòng máy) để sinh mã `RecoveryCode`.
  3. Nhập mã trên máy học sinh để mở khóa ngay lập tức.

## 6. Triển khai Đóng băng ổ đĩa C / D (Drive Freeze)

- **Chế độ khuyến nghị — Windows Unified Write Filter (UWF):**
  - Chỉ khả dụng trên **Windows 10/11 Enterprise, Education hoặc IoT** (cần bật Windows Feature *Unified Write Filter* trước qua `Enable-WindowsOptionalFeature -Online -FeatureName Client-UnifiedWriteFilter`).
  - Sau khi giáo viên nhấn **Đóng băng** hoặc **Xả băng**, cần **khởi động lại máy học sinh** để UWF có hiệu lực.
  - TouchTech Lab luôn tự động thêm `C:\ProgramData\TouchTechLab\Agent` vào danh sách loại trừ UWF (để trạng thái khóa, chứng chỉ và chính sách không bị mất khi khởi động lại) và hỗ trợ thêm thư mục lưu bài tập (mặc định `D:\BaiTap`).
- **Chế độ thay thế cho Windows Pro / ổ D — Baseline Restore:**
  - Đồng bộ lại thư mục gốc ổ D (và `C:\Users\Public`) từ bản sao chuẩn (`C:\ProgramData\TouchTechLab\Baselines`) thông qua `robocopy /MIR`, giữ nguyên thư mục loại trừ. Không thay thế được kernel write-filter cho toàn bộ hệ điều hành trên ổ C.
- **Tương thích Deep Freeze:** Nếu máy đã cài Deep Freeze ở trạng thái `Frozen`, TouchTech Lab sẽ **từ chối bật Đóng băng nội bộ** và không bao giờ tự ý vô hiệu hóa Deep Freeze.

## 7. Triển khai Chống tắt bằng Task Manager (Tamper Protection)

- Để tính năng chống tắt qua Task Manager và chống dừng Service hoạt động hiệu quả tuyệt đối, **tài khoản Windows của học sinh phải là tài khoản chuẩn (Standard User — không thuộc nhóm Administrators)**. Nếu học sinh dùng quyền Administrator cục bộ, Windows vẫn cho phép tài khoản đó can thiệp tiến trình hệ thống.
- Mật khẩu quản trị viên dùng để thoát ứng dụng được băm PBKDF2-SHA512 trên máy chủ Teacher trước khi gửi xuống máy học sinh và có thể xác thực hoàn toàn **ngoại tuyến** (kể cả khi mất mạng LAN).

