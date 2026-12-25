# TouchTech Lab — Hệ thống Quản lý Phòng Máy Tính Chuyên Nghiệp

**TouchTech Lab** là bộ phần mềm quản lý phòng máy tính mạng LAN dành cho trường học và trung tâm đào tạo, chạy trên **Windows 10 và Windows 11**, xây dựng bằng **C#, .NET 8 LTS, WPF, MVVM, Windows Service và SQLite**.

## Thành phần hệ thống

- **TouchTech Lab Teacher (`TouchTechLab.Teacher.Wpf`):** Bảng điều khiển giáo viên tiếng Việt (Light Mode & Dark Mode), tích hợp máy chủ điều phối mạng LAN hỗ trợ 50–100 máy học sinh đồng thời.
- **TouchTech Lab Student (`TouchTechLab.Student.Service` + `TouchTechLab.Student.Tray`):** Dịch vụ nền Windows tự khởi động cùng hệ điều hành, tự kết nối lại khi rớt mạng và tiến trình trợ giúp hiển thị minh bạch trên phiên học sinh.

## Yêu cầu build

- **.NET 8.0 SDK (LTS)** hoặc **.NET 10.0 SDK (LTS)** (hỗ trợ biên dịch `net8.0` và `net8.0-windows`).
- Để tạo tệp bộ cài `.exe` (`TouchTechLab-Teacher-Setup.exe`, `TouchTechLab-Student-Setup.exe`): máy Windows 10/11 cài **Inno Setup 6**.

## Lệnh build & kiểm thử nhanh

```bash
# 1. Restore & Build toàn bộ solution (kể cả các project WPF & Windows Service)
dotnet build TouchTechLab.sln -c Release

# 2. Chạy toàn bộ Unit Tests & Integration Tests
dotnet test TouchTechLab.sln -c Release

# 3. Chạy kiểm thử tải thật 1 -> 5 -> 10 -> 50 -> 100 máy học sinh qua TLS/TCP
dotnet run --project tests/TouchTechLab.Tests.Load -c Release

# 4. Publish bản thực thi Windows x64 self-contained (không cần cài sẵn .NET trên máy đích)
dotnet publish src/TouchTechLab.Teacher.Wpf -c Release -r win-x64 --self-contained true -o dist/win-x64/Teacher
dotnet publish src/TouchTechLab.Student.Service -c Release -r win-x64 --self-contained true -o dist/win-x64/StudentService
dotnet publish src/TouchTechLab.Student.Tray -c Release -r win-x64 --self-contained true -o dist/win-x64/StudentTray
```

## Tài liệu dự án

- [PROJECT_SPEC.md](PROJECT_SPEC.md) — Đặc tả đầy đủ yêu cầu hệ thống
- [ARCHITECTURE.md](ARCHITECTURE.md) — Kiến trúc Clean Architecture, giao thức mạng & cơ chế kỹ thuật
- [ROADMAP.md](ROADMAP.md) — Lộ trình 10 giai đoạn phát triển
- [FEATURE_STATUS.md](FEATURE_STATUS.md) — Bảng theo dõi trạng thái 30 nhóm chức năng
- [SECURITY.md](SECURITY.md) — Kiến trúc bảo mật, RBAC, chống giả mạo & phục hồi khẩn cấp
- [TEST_PLAN.md](TEST_PLAN.md) — Kế hoạch & kết quả kiểm thử (1 → 100 máy)
- [DEPLOYMENT.md](DEPLOYMENT.md) — Hướng dẫn đóng gói bộ cài và triển khai tại phòng máy
- [CHANGELOG.md](CHANGELOG.md) — Lịch sử phiên bản
