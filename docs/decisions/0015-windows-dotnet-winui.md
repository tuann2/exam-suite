# 0015 Bản Windows: C# trên .NET 10 + WinUI 3, lõi viết lại bằng C#, hai bản app, cùng repo trong `windows/`

Date: 2026-12-12

## Status

Accepted (Nt0 chốt QW1–QW15 của docs/product/plan-windows-v1.md ngày 2026-12-12)

## Context

Người dùng desktop Windows chiếm phần lớn máy tính của học viên và người soạn đề. Bản macOS viết bằng Swift; lõi
ExamKit/ExamFile chỉ dùng Foundation (ADR 0008) nhưng giao diện SwiftUI không chạy trên Windows, Swift trên Windows cần
mang runtime Swift và Foundation, và ZIPFoundation chưa được kiểm trên Windows. Bản Android cho thấy viết lại lõi bằng
ngôn ngữ của nền tảng chỉ mất một PR nhờ oracle chung trong `fixtures/` (ADR 0011). Open Exam Suite, nguồn của định dạng
`.oef`, cũng viết bằng C# (.NET + Avalonia, GPLv3), nên ranh giới bản quyền của ADR 0001 càng phải giữ chặt.

## Decision

- **Hai bản app từ một codebase** (QW1, ADR 0003): Học viên `ExamSuite.Student` và Admin `ExamSuite.Admin`. Bản Học viên
  không tham chiếu project Soạn đề (`ExamSuite.Authoring.Core`) và Import (`ExamSuite.Import`);
  `windows/scripts/check_windows_rules.py` kiểm cả file project lẫn thư mục publish. Thứ tự (Cách A): bản Học viên trước,
  bản Admin ngay sau.
- **C# trên .NET 10 (LTS, hỗ trợ tới 11/2028) + WinUI 3 (Windows App SDK)** (QW2); .NET 8 và .NET 9 đã hết hỗ trợ
  10/11/2026. **Windows 11**, x64 và arm64 (QW3).
- **Lõi viết lại bằng C# thuần** trong `ExamSuite.Core` (`net10.0`, không Windows SDK, nên build và test trên macOS,
  Linux, Windows). Lõi C# phải cùng kết luận với lõi Swift và Kotlin trên **oracle dùng chung** (`fixtures/`:
  `expected-verdicts.json`, `invalid-json/`, `packages/`, `vectors/`, `oef/`, `large-exam.digest`); đổi hành vi lõi thì
  sửa oracle trước, rồi ba bên cùng xanh. `ExamSuite.Data` và `ExamSuite.ViewModels` cũng là `net10.0` thuần.
- **File đề tham chiếu tại chỗ** bằng đường dẫn đầy đủ (QW5), như macOS: app Win32 không bị sandbox nên không cần
  bookmark; đủ trạng thái file của library.md, Làm mới trạng thái, Tìm file…. File đề mở với
  `FileShare.ReadWrite | FileShare.Delete` và đóng ngay; bản Admin lưu bằng file tạm cùng thư mục rồi thay.
- **Payload lần thi là định dạng riêng của Windows** (QW6), cùng bố cục với payload Android, có JSON mẫu chặn đổi khoá
  ngầm; dấu vân tay câu dùng đúng thuật toán `QuestionFingerprint` của macOS.
- **Dữ liệu cục bộ** ở `%LocalAppData%\ExamSuite\` (Học viên) và `%LocalAppData%\ExamSuiteAdmin\` (Admin); bản Debug
  thêm hậu tố `-Debug`, nên bản đang phát triển không bao giờ dùng chung kho với bản cài (khác macOS).
- **Cùng repo, thư mục `windows/`** (QW4): solution độc lập, quản gói tập trung qua `Directory.Packages.props`, đọc
  `schema/`, `fixtures/`, đề mẫu (`Packages/SharedFeatures/Sources/LibraryData/Resources/Samples/`) tại chỗ.
- **Bằng chứng merge** (QW10): workflow `.github/workflows/windows.yml` (runner `windows-latest`) chạy theo PR chạm
  `windows/**`, oracle chung hoặc đề mẫu: luật repo, build, test, gói `.zip` tự chứa; check `windows` xanh trên SHA cuối
  là bằng chứng phần đó. Mọi PR vẫn có `local/verify`, ở mức theo file đổi (`scripts/verify_scope.py`: chỉ `windows/**`,
  workflow Windows và tài liệu thì chỉ kiểm danh tính git). UI test tự động (FlaUI) thêm ở W5, chạy CI nếu ổn định, không
  thì status `local/verify-windows` từ VM.
- **Phân phối** (QW8): `.zip` tự chứa (.NET và Windows App Runtime) cho x64 và arm64; W5 thêm bộ cài Inno Setup, GitHub
  Releases dạng Pre-release, tag `windows-v*`; chưa ký mã.

## Alternatives Considered

1. Dùng lại ExamKit/ExamFile bằng Swift trên Windows, giao diện C# gọi qua C ABI: không viết lõi thứ ba, nhưng mang thêm
   runtime Swift và Foundation, ZIPFoundation chưa kiểm trên Windows, cầu `@_cdecl` cho mọi kiểu model.
2. Kotlin + Compose Multiplatform Desktop (dùng lại `android/core`): giao diện vẽ bằng Skia không theo Windows, UI
   Automation và file association yếu, kèm JRE.
3. Avalonia, Electron, Flutter: không Fluent native, nhiều gói ngoài (ADR 0006).
4. .NET 8: đã hết hỗ trợ.

## Consequences

Positive:

- App native Windows 11, ba project lõi test được trên máy Mac và runner Linux/Windows không cần giao diện.
- Ba lõi bị oracle chung giữ cùng kết luận.

Tradeoffs:

- Ba lõi phải giữ đồng bộ mãi; mọi đổi luật lõi chạm Swift, Kotlin và C#.
- Giao diện WinUI chỉ build và chạy trên Windows (CI hoặc VM); agent kiểm giao diện qua VM.
- Lịch sử thi ba nền tảng không chuyển qua lại.

## Follow-Up

- ADR 0016: danh sách thư viện của bản Windows.
- `docs/product/windows.md`: chỗ Windows khác macOS.
- Exec-plan `docs/plans/active/windows-v1.md`.
