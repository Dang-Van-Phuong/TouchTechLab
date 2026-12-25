# KẾ HOẠCH & KẾT QUẢ KIỂM THỬ — TOUCHTECH LAB (TEST_PLAN.md)

## 1. Chiến lược kiểm thử đa tầng

1. **Unit Tests (`TouchTechLab.Tests.Unit`):** 14 kiểm thử đơn vị (Protocol CRC32, PBKDF2-SHA512, RBAC, Emergency Recovery HMAC, PersistentLockState không có timer, Multi-Control scaling & password filter, Adaptive Streaming, SQLite CRUD & Backup/Restore, OpenXML `.xlsx`, ViewModel 19 mục & Light/Dark, Wake-on-LAN, AppLocker XML ổ C/D, Windows Firewall LAN-preserving, HID USB invariant).
2. **Integration Tests (`TouchTechLab.Tests.Integration`):** 5 kịch bản End-to-End chạy `TeacherServer` thật + `StudentAgent` thật qua TLS/TCP:
   - Khóa bền vững qua ngắt mạng & khởi động lại Agent + Phục hồi khẩn cấp ngoại tuyến + Mở khóa tất cả.
   - Rớt mạng tự kết nối lại + Chặn máy chủ giả mạo bằng Certificate Pinning + Thu hồi thiết bị.
   - Multi-Control đa độ phân giải (`1920x1080` → `1366x768`, `2560x1440`) + Bỏ qua ô mật khẩu + Dừng khẩn cấp.
   - Chặn cài đặt ổ C/D (`AuditOnly` → lỗi tự động `Rollback` → `Rollback` thủ công) + Auto-Update thành công & tự `Rollback` khi bản mới lỗi.
   - Gửi tệp, học sinh nộp bài có kiểm tra SHA-256 + Trắc nghiệm ẩn đáp án, chấm điểm tự động & xuất Excel `.xlsx`.
3. **Load & Scale Tests (`TouchTechLab.Tests.Load`):** Chạy thật qua kết nối TLS/TCP đồng thời ở 5 mốc **1 → 5 → 10 → 50 → 100 máy học sinh**.

## 2. Kết quả kiểm thử thực tế (Đo ngày 25/12/2026 — Release Build)

- **Build toàn bộ Solution (15 projects, gồm WPF & Windows Service):** `Build succeeded — 0 Warning(s), 0 Error(s)`
- **Unit Tests:** `14/14 Passed` (0 Failed, 0 Skipped)
- **Integration Tests:** `5/5 Passed` (0 Failed, 0 Skipped)

| Mốc quy mô | Kết nối TLS | Frames nhận | Khóa hàng loạt | Mở khóa tất cả | Multi-Control / Broadcast | Mất mạng & Tự kết nối lại | RAM tiến trình | Kết quả |
|---|---|---|---|---|---|---|---|---|
| **1 máy** | 1/1 (634 ms) | 2 | 1/1 (22 ms) | 1/1 (9 ms) | 1/1 (8 ms) / 1/1 (2 ms) | OK (443 ms) | 62 MB | **PASS** |
| **5 máy** | 5/5 (409 ms) | 16 | 5/5 (6 ms) | 5/5 (5 ms) | 5/5 (<1 ms) / 5/5 (<1 ms) | OK (636 ms) | 73 MB | **PASS** |
| **10 máy** | 10/10 (720 ms) | 30 | 10/10 (12 ms) | 10/10 (10 ms) | 10/10 (<1 ms) / 10/10 (<1 ms) | OK (1038 ms) | 86 MB | **PASS** |
| **50 máy** | 50/50 (3477 ms) | 161 | 50/50 (101 ms) | 50/50 (107 ms) | 50/50 (<1 ms) / 50/50 (<1 ms) | OK (3440 ms) | 121 MB | **PASS** |
| **100 máy** | 100/100 (7488 ms) | 495 | 100/100 (324 ms) | 100/100 (791 ms) | 100/100 (<1 ms) / 100/100 (<1 ms) | OK (8280 ms) | 147 MB | **PASS** |

## 3. Báo cáo trung thực giới hạn kỹ thuật của môi trường phát triển hiện tại

Môi trường phát triển hiện tại là **Ubuntu 24.04 Linux x64** với `.NET 8.0 / 10.0 SDK`:
- **Đã biên dịch sạch 0 lỗi, 0 cảnh báo** toàn bộ 15 project kể cả các project `net8.0-windows` (`TouchTechLab.Windows`, `TouchTechLab.Student.Service`, `TouchTechLab.Teacher.Wpf`, `TouchTechLab.Student.Tray`).
- **Đã chạy kiểm thử thực thi thật** toàn bộ lõi Server-Client TLS/TCP, SQLite, Bảo mật, Chính sách, Multi-Control, Broadcast, File/Quiz/Excel, Auto-Update Rollback và chịu tải đồng thời 1 → 100 máy.
- **Chưa thể thực thi trực tiếp trên máy Linux (cần chạy nghiệm thu trên máy Windows 10/11 thật sau khi được cho phép):**
  1. Khởi chạy cửa sổ đồ họa WPF (`TouchTechLab.Teacher.exe`, `TouchTechLab.Student.Tray.exe`) và chụp màn hình GDI/DXGI trực tiếp trên Desktop Windows.
  2. Thực thi trực tiếp `Set-AppLockerPolicy`, `netsh advfirewall`, `SystemParametersInfo`, Registry `USBSTOR`/Chrome/Edge, `SendInput`/`BlockInput`, dịch vụ Windows Service SCM và kiểm thử trực tiếp với Deep Freeze thật.
  3. Chạy trình biên dịch Inno Setup (`ISCC.exe`) trên Windows để đóng gói 2 tệp `TouchTechLab-Teacher-Setup.exe` và `TouchTechLab-Student-Setup.exe` từ các script `.iss` đã tạo sẵn.
