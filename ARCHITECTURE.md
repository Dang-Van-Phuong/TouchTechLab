# KIẾN TRÚC HỆ THỐNG — TOUCHTECH LAB

## 1. Tổng quan kiến trúc Clean Architecture + MVVM

TouchTech Lab được tổ chức theo kiến trúc phân lớp nghiêm ngặt, tách biệt hoàn toàn logic nghiệp vụ cốt lõi khỏi giao diện WPF và tầng hệ điều hành Windows để đảm bảo khả năng kiểm thử tự động ở quy mô 100 máy, bảo trì lâu dài và không phụ thuộc vào thành phần UI khi chạy dưới dạng Windows Service.

```
┌──────────────────────────────────────────────────────────────────────────────┐
│                        TOUCHTECH LAB — KIẾN TRÚC MODULE                      │
├──────────────────────────────────────┬───────────────────────────────────────┤
│         MÁY GIÁO VIÊN (TEACHER)      │        MÁY HỌC SINH (STUDENT)         │
│                                      │                                       │
│  ┌────────────────────────────────┐  │  ┌─────────────────────────────────┐  │
│  │ TouchTechLab.Teacher.Wpf       │  │  │ TouchTechLab.Student.Tray       │  │
│  │ (WPF UI, 19 modules, Light/Dark)│ │  │ (Session User Helper, Lock UI,  │  │
│  └───────────────┬────────────────┘  │  │  Broadcast Viewer, Quiz, Chat)  │  │
│                  │ MVVM Binding      │  └────────────────┬────────────────┘  │
│  ┌───────────────▼────────────────┐  │                   │ Named Pipe IPC    │
│  │ TouchTechLab.Teacher.ViewModels│  │  ┌────────────────▼────────────────┐  │
│  └───────────────┬────────────────┘  │  │ TouchTechLab.Student.Service    │  │
│                  │                   │  │ (Windows Service, LocalSystem)  │  │
│  ┌───────────────▼────────────────┐  │  └────────────────┬────────────────┘  │
│  │ TouchTechLab.Server            │  │  ┌────────────────▼────────────────┐  │
│  │ (TLS Hub, Multi-Control,       │◄─┼──┤ TouchTechLab.Agent.Core         │  │
│  │  Broadcast, Policy, Update,    │  │  │ (Auto-Reconnect, Policy Store,  │  │
│  │  Teaching, File Distribution)  │  │  │  Command Executor, Telemetry)   │  │
│  └───────┬──────────────┬─────────┘  │  └────────────────┬────────────────┘  │
│          │              │            │                   │                   │
│  ┌───────▼───────┐ ┌────▼──────────┐ │  ┌────────────────▼────────────────┐  │
│  │ Persistence   │ │ Windows OS    │ │  │ TouchTechLab.Windows            │  │
│  │ (SQLite WAL)  │ │ Adapters      │ │  │ (AppLocker/SRP, Firewall, WMI,  │  │
│  └───────────────┘ └───────────────┘ │  │  DXGI/GDI, SendInput, USBSTOR,  │  │
│                                      │  │  Browser/Wallpaper Registry)    │  │
├──────────────────────────────────────┴──┴────────────────────────────────────┤
│   LÕI DÙNG CHUNG: TouchTechLab.Core | TouchTechLab.Protocol | Security       │
└──────────────────────────────────────────────────────────────────────────────┘
```

## 2. Cấu trúc Solution & Trách nhiệm từng Project

| Project | Target Framework | Trách nhiệm |
|---|---|---|
| `TouchTechLab.Core` | `net8.0` | Domain entities, enums, value objects, interfaces (`IRepository`, `IPolicyEnforcer`, `IScreenCapturer`, `IInputInjector`, `ISystemInfoProvider`, `IDeepFreezeDetector`). Không phụ thuộc thư viện ngoài. |
| `TouchTechLab.Protocol` | `net8.0` | Giao thức nhị phân đóng khung độ dài (`TTL1` magic header + version + MessageType + RequestId + PayloadLength + Payload), DTOs, UDP Discovery packets, adaptive frame headers. |
| `TouchTechLab.Security` | `net8.0` | CA nội bộ X.509 tự ký cho phòng máy (ECDSA P-256 / RSA-2048), TLS Server/Client validation + certificate pinning, PBKDF2-SHA512 password hashing, RBAC permission matrix, SHA-256 & RSA-PSS package signing, offline emergency recovery code (HMAC-SHA256). |
| `TouchTechLab.Persistence` | `net8.0` | SQLite (`Microsoft.Data.Sqlite`) chế độ WAL, schema migration tự động, lưu trữ phòng máy, thiết bị, tài khoản, chính sách, lịch sử sự kiện, điểm danh, kiểm tra trắc nghiệm, thư viện hình nền, cấu hình trình duyệt, sao lưu & khôi phục DB. |
| `TouchTechLab.Server` | `net8.0` | Máy chủ điều phối LAN xử lý 50–100+ kết nối TLS đồng thời (async `TcpListener` + `SslStream` + bounded `Channel<T>` per client chống backpressure), UDP LAN Discovery, Heartbeat monitor, Command dispatcher có kiểm tra RBAC, Multi-Control Coordinator, Screen/Broadcast Relay, Batch File & Software Distributor, Policy Engine, Teaching/Quiz/Excel Exporter, Auto-Update Server. |
| `TouchTechLab.Agent.Core` | `net8.0` | Lõi máy học sinh: TLS client tự động kết nối lại (exponential backoff + jitter), lưu trữ chính sách cục bộ bền vững (khóa không bao giờ tự mở khi mất mạng hoặc khởi động lại), thu thập telemetry, thực thi lệnh, xử lý Multi-Control với ánh xạ tọa độ chuẩn hóa, stream màn hình thích ứng băng thông, nhận/nộp tệp có kiểm tra SHA-256, Auto-Update client với rollback. |
| `TouchTechLab.Windows` | `net8.0-windows` | Các adapter Windows thực tế: `System.Management`/WMI & `DriveInfo` telemetry, GDI/DXGI screen capture, `SendInput` Win32 P/Invoke, `BlockInput` & low-level keyboard/mouse lock coordinator, Wake-on-LAN magic packet, `ExitWindowsEx` power ops, AppLocker/SRP policy generator & Audit/Apply/Rollback cho ổ C & D, Windows Firewall (`netsh advfirewall`) giữ mạng LAN khi chặn Internet, Registry policy cho Wallpaper, Chrome/Edge, USBSTOR (không chạm HID), Deep Freeze status detector. |
| `TouchTechLab.Teacher.ViewModels` | `net8.0` | Toàn bộ ViewModels MVVM (`CommunityToolkit.Mvvm`) cho 19 mục điều hướng, Light/Dark theme controller, chọn đơn/nhóm/toàn phòng, sơ đồ phòng học, thanh thao tác nhanh, các dialog & workflow. 100% kiểm thử tự động được. |
| `TouchTechLab.Teacher.Wpf` | `net8.0-windows` | Ứng dụng WPF chính cho máy giáo viên, giao diện tiếng Việt hiện đại, hỗ trợ Light/Dark Mode, lưới/danh sách/sơ đồ phòng học, màn hình điều khiển từ xa, bảng trắng tương tác. |
| `TouchTechLab.Student.Service` | `net8.0-windows` | Windows Service (`TouchTechLabStudentService`) chạy liên tục với tài khoản hệ thống, tự khởi động lại khi sự cố (SCM Recovery), giao tiếp với `TouchTechLab.Student.Tray` qua Named Pipe bảo mật ACL. |
| `TouchTechLab.Student.Tray` | `net8.0-windows` | Ứng dụng WPF chạy trong phiên người dùng học sinh: biểu tượng khay hệ thống & dải thông báo minh bạch trạng thái giám sát, cửa sổ khóa toàn màn hình không có bộ đếm giờ, màn hình nhận trình chiếu/bảng trắng, khung chat & yêu cầu trợ giúp, nộp bài, làm bài kiểm tra trắc nghiệm. |
| `TouchTechLab.Host.Cli` | `net8.0` | Tiến trình CLI đa nền tảng chạy thực tế Teacher Server và 1..N Student Agent (dùng cho kiểm thử tích hợp, mô phỏng tải 50–100 máy thật qua TCP/TLS loopback/LAN). |

## 3. Giao thức mạng & Chiến lược hiệu năng cho 50–100 máy

### 3.1. Phân tách kênh lưu lượng
1. **Kênh điều khiển & trạng thái (TCP + TLS 1.2/1.3, mặc định cổng `48700`):**
   - Khung nhị phân 24-byte header:
     - `Magic` (4 bytes): `0x54 0x54 0x4C 0x31` (`TTL1`)
     - `Version` (1 byte): `1`
     - `MessageType` (2 bytes, `ushort`)
     - `Flags` (1 byte: compressed / binary / encrypted-payload)
     - `CorrelationId` (8 bytes, `long`)
     - `PayloadLength` (4 bytes, `int`, giới hạn tối đa 16 MiB/frame, tệp lớn phân mảnh chunk 256 KiB)
     - `Reserved/Checksum` (4 bytes, CRC32 header/payload guard)
   - Mỗi client trên Server có `Channel<ProtocolFrame>` giới hạn dung lượng (bounded channel) tách biệt luồng ghi khỏi luồng nghiệp vụ, tránh một máy chậm làm nghẽn cả phòng 100 máy.
2. **Kênh khám phá LAN (UDP Broadcast, mặc định cổng `48701`):**
   - Máy học sinh tìm địa chỉ Teacher Server trong subnet khi chưa cấu hình IP tĩnh; có chữ ký xác thực Server Fingerprint để chống giả mạo máy chủ (Rogue Server).
3. **Kênh truyền màn hình & trình chiếu thích ứng băng thông:**
   - **Chế độ giám sát lưới (Thumbnail Monitoring 50–100 máy):**
     - Adaptive bitrate/FPS tự động theo số máy đang xem và độ trễ RTT:
       - `1–15 máy`: `480x270`, JPEG quality `60`, `2–4 FPS` (~25 KB/frame)
       - `16–50 máy`: `320x180`, JPEG quality `50`, `1–2 FPS` (~12 KB/frame)
       - `51–100 máy`: `240x135`, JPEG quality `45`, `0.5–1 FPS` (~7 KB/frame, tổng băng thông LAN < 6 Mbps cho 100 máy!).
     - Chỉ gửi khung hình khi có thay đổi (hash/delta detection) để tiết kiệm CPU và băng thông.
   - **Chế độ xem chi tiết / Điều khiển từ xa (1 máy):**
     - Nâng tự động lên độ phân giải cao (`1280x720` hoặc native), `15–30 FPS`, JPEG/tile delta encoding, tự động hạ chất lượng khi RTT > 120ms.
   - **Chế độ trình chiếu (Broadcast 1 -> 100 máy):**
     - Teacher Server mã hóa khung hình **một lần duy nhất** (encode-once, fan-out-many), phát qua UDP Multicast/Broadcast LAN tùy chọn hoặc phân phát TCP fan-out không sao chép bộ đệm (`ReadOnlyMemory<byte>`), giúp 100 máy nhận đồng bộ với tải CPU máy giáo viên thấp.

### 3.2. Thiết kế Multi-Control (Đồng bộ thao tác hàng loạt)
- **Chuẩn hóa tọa độ:** Tọa độ chuột trên máy nguồn `(x, y)` với độ phân giải `(W_src, H_src)` được chuyển thành tọa độ tương đối `(nx = x / W_src, ny = y / H_src) ∈ [0.0, 1.0]` kèm chỉ số màn hình và chế độ cửa sổ (Screen-Relative hoặc Target-Window-Relative). Máy đích ánh xạ về `(round(nx * W_dst), round(ny * H_dst))`.
- **Bộ lọc bảo mật đầu vào:** Trước khi phát sự kiện bàn phím, bộ lọc kiểm tra cửa sổ/ô nhập đang lấy tiêu điểm (`IsPasswordField`, UAC Secure Desktop, Windows Logon UI, các hộp thoại xác thực) và **chặn hoàn toàn** việc truyền phím nhạy cảm.
- **Dừng khẩn cấp (Emergency Stop):** Phím nóng toàn cục (`Ctrl + Alt + Pause` hoặc nút ĐỎ trên thanh công cụ nổi) gửi gói tin ưu tiên cao `MultiControlStop` ngắt ngay lập tức mọi máy con trong < 50ms.
- **Kiểm tra trước đồng bộ (Pre-Flight Check):** Kiểm tra tiến trình/ứng dụng mục tiêu đã sẵn sàng trên từng máy con và báo cáo bảng kết quả `Thành công / Thất bại / Lý do` theo từng máy.

### 3.3. Thiết kế khóa bền vững (Không bao giờ tự mở khóa)
- Trạng thái khóa (`InputLocked`, `ScreenBlanked`, `LockReason`, `LockedByUserId`, `LockedAtUtc`, `PolicyEpoch`) được lưu vào tệp cục bộ được bảo vệ ACL + chữ ký HMAC tại `C:\ProgramData\TouchTechLab\Agent\state\lock_state.json`.
- Không tồn tại bất kỳ trường `ExpiresAt`, `DurationSeconds`, `AutoUnlockTimer` hay logic mở khóa khi `Disconnected` / `SessionEnded` nào trong mã nguồn.
- Chỉ có 2 đường hợp lệ để mở khóa:
  1. Lệnh `Unlock` có chữ ký phiên hợp lệ từ giáo viên/quản trị viên có quyền trên Teacher Console (bao gồm nút **Mở khóa tất cả**).
  2. Mã **Phục hồi khẩn cấp (Emergency Recovery Code)** do quản trị viên tạo từ khóa bí mật chia sẻ (HMAC-SHA256 theo `DeviceId + Nonce`) nhập trực tiếp tại màn hình khôi phục quản trị khi máy mất mạng vĩnh viễn.

### 3.4. Chặn cài đặt phần mềm ổ C & ổ D (Không khóa lưu bài tập)
- Sử dụng kết hợp 3 lớp hợp lệ trên Windows:
  1. **Chính sách AppLocker / App Control for Business (WDAC) / Software Restriction Policy (SRP):** Chặn thực thi các định dạng cài đặt (`*.exe`, `*.msi`, `*.msp`, `*.msix`, `*.appx`) phát sinh từ đường dẫn người dùng/ổ đĩa bị khóa (`C:\Users\*`, `C:\Temp\*`, `D:\*` tùy chế độ `BlockC`, `BlockD`, `BlockBoth`), đồng thời cho phép rõ ràng `C:\Windows\*`, `C:\Program Files\*` (đã cài sẵn) và **Danh sách ngoại lệ theo đường dẫn/chữ ký/SHA-256**.
  2. **Kiểm soát Windows Installer Policy:** Chính sách `DisableMSI` có kiểm soát cho người dùng chuẩn (non-admin) trong khi vẫn cho phép dịch vụ `TouchTechLabStudentService` (LocalSystem) triển khai bộ cài đã được quản trị viên phê duyệt.
  3. **Bảo vệ dữ liệu học tập:** Không đặt ACL Read-Only lên ổ `C:` hoặc `D:`. Học sinh vẫn tạo, chỉnh sửa và lưu tài liệu `.docx`, `.xlsx`, `.pptx`, `.pdf`, mã nguồn, hình ảnh trên cả ổ `C:` và ổ `D:` hoàn toàn bình thường.
- **Chế độ kiểm thử trước khi áp dụng (`AuditOnly`):** Ghi log mọi sự kiện sẽ bị chặn trước khi bật `Enforce`.
- **Cơ chế Rollback:** Lưu bản sao cấu hình chính sách trước mỗi lần thay đổi; nếu kiểm tra sau áp dụng lỗi, tự động khôi phục trạng thái cũ.

## 4. Tương thích Deep Freeze & Môi trường thực tế
- Student Agent tự động kiểm tra sự hiện diện của dịch vụ/driver Deep Freeze (`DFServ`, `FarSpace`) và báo cáo trạng thái lên Teacher Console.
- Không bao giờ tắt hay can thiệp vào Deep Freeze, Windows Defender hoặc Windows Firewall.
- Khuyến nghị cấu hình ThawSpace (ví dụ ổ `T:\TouchTechLabData` hoặc thư mục được loại trừ) để lưu cấu hình đăng ký thiết bị và trạng thái chính sách khi dùng Deep Freeze; nếu máy bị đóng băng lại trạng thái cũ sau reboot, ngay khi kết nối lại LAN, Teacher Server tự động đồng bộ lại `PolicyEpoch` mới nhất xuống máy học sinh.
