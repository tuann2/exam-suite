# 0016 Thư viện của bản Windows: nền tảng Microsoft, SQLite và công cụ test; ngoài danh sách phải có ADR

Date: 2026-12-12

## Status

Accepted (Nt0 chốt QW11 của docs/product/plan-windows-v1.md ngày 2026-12-12)

## Context

ADR 0006 buộc mỗi thư viện ngoài phải có ADR. Bản Windows (ADR 0015) cần nền tảng giao diện, một kho dữ liệu cục bộ có
chuyển đổi phiên bản, và công cụ test. .NET 10 đã có sẵn zip (`System.IO.Compression`), XML (`System.Xml.Linq`, đọc
`.docx` ở W4b), SHA-256, chuẩn hoá Unicode, `ulong`, nên lõi không cần gói nào.

## Decision

Danh sách cho phép (`windows/Directory.Packages.props`; `windows/scripts/check_windows_rules.py` từ chối gói ngoài danh
sách và gói test trong project app):

| Nhóm | Gói | Ở đâu |
| --- | --- | --- |
| Nền tảng Microsoft | .NET 10 BCL; `Microsoft.WindowsAppSDK` (WinUI 3, `AppInstance`, MRT Core) và gói build đi kèm nó (`Microsoft.Windows.SDK.BuildTools`) | Project giao diện (`ExamSuite.UI`, `ExamSuite.Student`, `ExamSuite.Admin`); Windows App Runtime nhúng vào app (`WindowsAppSDKSelfContained`) |
| Dữ liệu | `Microsoft.Data.Sqlite` (MIT) và `SQLitePCLRaw` (Apache-2.0) cùng SQLite native (public domain) mà nó kéo theo | `ExamSuite.Data` |
| Test | `xunit`, `xunit.runner.visualstudio` (Apache-2.0), `Microsoft.NET.Test.Sdk` (MIT); từ W5: `FlaUI.Core`, `FlaUI.UIA3` (MIT), `Axe.Windows` (MIT) | Chỉ project test |
| Công cụ đóng gói (W5) | Inno Setup | Chỉ lúc build bộ cài, không vào app |

Không dùng: CommunityToolkit.Mvvm (tự viết lớp `INotifyPropertyChanged` nhỏ), thư viện Markdown, Protobuf, zip ngoài,
OpenXML SDK, WinAppDriver (ngừng phát triển), `System.IO.Hashing` (CRC-32 tự viết trong lõi). Bộ ghi PDF (v1.1) cần ADR
riêng khi làm B1. Gói ngoài danh sách phải có ADR.

## Alternatives Considered

1. Kho bằng file JSON tự quản: không gói ngoài, nhưng phải tự viết ghi nguyên tử, chuyển đổi phiên bản, truy vấn lịch sử.
2. `winsqlite3.dll` có sẵn trong Windows thay SQLite riêng: bớt một DLL, nhưng test của `ExamSuite.Data` trên macOS/Linux
   không chạy được.
3. CommunityToolkit.Mvvm: tiện nhưng thêm gói và trình sinh mã cho phần việc vài chục dòng.

## Consequences

Positive:

- Lõi không có gói ngoài; app chỉ mang Windows App SDK và SQLite.
- Danh sách máy kiểm được, có đối chứng âm.

Tradeoffs:

- Bộ cài và `.zip` mang SQLite native và Windows App Runtime (vài chục MB).
- `THIRD_PARTY_NOTICES` của bản Windows phải ghi Microsoft.Data.Sqlite, SQLitePCLRaw, SQLite, Windows App SDK (W5).

## Follow-Up

- W5: `THIRD_PARTY_NOTICES` của bản Windows; ADR PDF ở B1 nếu chọn thư viện.
