# Kế hoạch xây dựng Exam Suite cho Windows (Học viên + Admin)

Soạn: 12/12/2026 · **Nt0 chốt toàn bộ bảng Quyết định `QW1–QW15` ngày 12/12/2026** (Cách A: hoàn thành bản Học viên trước trong hôm nay để mai test tay, làm tiếp bản Admin ngay sau đó nếu còn thời gian; `QW1` cả hai bản theo ADR 0003; `QW5` tham chiếu file tại chỗ như macOS; dùng VM Windows 11 có sẵn trên OSMates) · Trạng thái: **đã chốt quyết định, vào thẩm quyền khi PR W1 merge** (W1 chép quyết định vào ADR và `docs/product/windows.md`). Cách kiểm theo [plan-android-v1.md](plan-android-v1.md); hành vi desktop theo tài liệu macOS (`docs/product/*.md`), không theo luật mobile của [mobile.md](mobile.md).

## Tóm tắt

Xây app Windows native từ **một codebase, hai bản app** (ADR 0003: **Học viên** `ExamSuite.Student` không chứa code Soạn đề/Import; **Admin** `ExamSuite.Admin` thêm Soạn đề và Import đề…), chia thành 3 đợt theo **Cách A**:

- **Đợt 1 — Hôm nay (3 vòng `W1 → W2 → W3`, ưu tiên xong để ngày mai Nt0 test bản Học viên):** dựng sẵn cấu trúc 2 app theo ADR 0003, hoàn chỉnh lõi `ExamSuite.Core` xanh 5 bộ oracle (`.exam` và `.oef`), kho SQLite với **file tham chiếu tại chỗ** (đủ 6 trạng thái file, Làm mới trạng thái, Tìm file…), 2 đề mẫu, toàn bộ luồng Học viên (Thư viện danh sách, Thêm đề, Trước khi thi, Làm bài trong cửa sổ riêng, Rà soát & nộp, Kết quả, Xem lại bài, Luyện lại câu sai, Làm lại, Lịch sử thi), phím tắt desktop, Nền đọc, Cỡ chữ nội dung, sáng/tối, tiếng Việt/Anh; chạy smoke trực tiếp trên VM Windows 11 OSMates và xuất **`.zip` self-contained** cho bản Học viên.
- **Đợt 2 — Nối tiếp ngay sau W3 nếu còn thời gian (`W4a → W4b`, bản Admin):** `W4a` thêm Soạn đề 3 cột (`ExamSuite.Authoring` + `ExamSuite.Admin`: cây đề, trình soạn, xem trước, Undo/Redo, kiểm tra lỗi, kéo thả sắp xếp, tự lưu & khôi phục sau crash, nút Sửa từ Thư viện, Thử đề này, xuất `.zip` Admin); `W4b` thêm Import đề… (`ExamSuite.Import`: `.txt`, `.docx`, `.vce`, `.oef`, sửa mojibake, báo cáo import).
- **Đợt 3 — Sau khi Nt0 test tay (`W5`, chốt phát hành `0.1.0` cho cả hai bản):** sửa lỗi từ test tay + một tiến trình, file association (`.exam` mặc định, `.oef` ở `OpenWithProgids`), tạm dừng máy ngủ (`PBT_APMSUSPEND`), chặn tắt máy (`WM_QUERYENDSESSION`), Contrast themes, chế độ cô lập + UI test FlaUI & Axe.Windows, đo đề 2.000 câu trên **bản Release** (`EXAMSUITE_TIMING=1`), bộ cài Inno Setup, `CHANGELOG-windows.md`, `docs/install-windows.md`, `THIRD_PARTY_NOTICES`.
- **v1.1 (hoãn):** Xuất PDF (kết quả + đề) và In, Thư viện lưới, lọc, kéo thả file, Thông tin đề (`Ctrl+I`), Hiện trong File Explorer, Khôi phục đề mẫu, rà Narrator sâu.

| Hạng mục | Quyết định đã chốt (12/12/2026) |
| --- | --- |
| Phạm vi | **Hai bản app (Học viên + Admin)** từ một codebase, tuân ADR 0003; **Cách A**: xong bản Học viên trước trong hôm nay, làm tiếp bản Admin ngay sau đó (QW1) |
| Công nghệ | **C# trên .NET 10 (LTS, hỗ trợ tới 11/2028) + WinUI 3 (Windows App SDK)**; .NET 8 và .NET 9 đã hết hỗ trợ 10/11/2026 (QW2) |
| Nền tảng | **Windows 11**, `x64` và `arm64` (QW3); Windows 10 đã hết hỗ trợ 10/2025 |
| Lõi | Viết lại ExamKit/ExamFile bằng **C# thuần** (`ExamSuite.Core`, `net10.0`, không Windows SDK), kiểm **cùng kết luận** với lõi Swift và Kotlin qua 5 bộ oracle trong `fixtures/` |
| Quản lý file đề | **Tham chiếu tại chỗ theo đường dẫn đầy đủ** như macOS (QW5): không chép file của người dùng vào app; đủ 6 trạng thái file (+ `Có lỗi (Admin)` ở bản Admin), Làm mới trạng thái chạy nền, nút **Tìm file…**; `.oef` đọc chuyển đổi mỗi lần mở (QO9); mở file cùng id hỏi **Dùng file mới** / Huỷ |
| Repo | Cùng repo, thư mục `windows/` (`ExamSuite.slnx` + `ExamSuite.Portable.slnx` cho project thuần `net10.0`; định dạng `.slnx` mặc định của .NET 10, `Directory.Packages.props` quản gói tập trung); đọc tại chỗ `schema/`, `fixtures/`, đề mẫu `Packages/SharedFeatures/Sources/LibraryData/Resources/Samples/` (QW4) |
| Thư viện | Một ADR thư viện (QW11, như ADR 0012): .NET 10 BCL (gồm zip, XML đọc `.docx`), Windows App SDK (`WindowsAppSDKSelfContained`), `Microsoft.Data.Sqlite` + `SQLitePCLRaw`; test-only: `xUnit`, `Microsoft.NET.Test.Sdk` (W5 thêm `FlaUI`, `Axe.Windows`) |
| Quy mô | **Đợt 1 (Học viên, hôm nay): 3 PR (`W1 → W2 → W3`) → Cổng GW1**; **Đợt 2 (Admin): 2 PR (`W4a → W4b`) → Cổng GW2**; **Đợt 3 (hoàn thiện 0.1.0): 1 PR (`W5`) → Cổng GW3**; **v1.1: 3 PR** |
| Môi trường & CI | **VM Windows 11 trên OSMates đã sẵn sàng** (build/test cả lõi lẫn WinUI 3, chạy thử app thật trên VM) + workflow `.github/workflows/windows.yml` trên `windows-latest` build `win-x64` và `win-arm64` (QW9, QW10) |
| Phân phối | Đợt 1 & 2: **`.zip` self-contained** (`win-arm64` + `win-x64`) giải nén chạy `.exe` ngay. Đợt 3 (W5): thêm bộ cài Inno Setup, GitHub Releases Pre-release tag `windows-v*`, chưa ký mã (QW8) |

## Phần 1 · Phạm vi và hợp đồng sản phẩm

Windows là desktop (bàn phím, chuột, cửa sổ lớn), nên hành vi bám theo hợp đồng macOS: [overview.md](overview.md) luồng 1–5, [library.md](library.md), [exam-taking.md](exam-taking.md), [exam-session.md](exam-session.md), [exam-format.md](exam-format.md), [scoring.md](scoring.md), [authoring.md](authoring.md), [import.md](import.md), [accessibility-localization.md](accessibility-localization.md), [large-exams.md](large-exams.md).

### Đợt 1 — Bản Học viên (W1–W3, ưu tiên xong hôm nay cho GW1)

- **Vào đề**: `.exam` và `.oef` (ADR 0014, bản Học viên đọc **nghiêm**). Nút Thêm đề (`Ctrl+O`, hộp chọn file Windows, chọn một hoặc nhiều file); **tham chiếu tại chỗ** theo đường dẫn đầy đủ (QW5), `.oef` chuyển đổi mỗi lần đọc (QO9); mở file cùng id đề hỏi **Dùng file mới** / Huỷ; thêm nhiều file thì thêm những file hợp lệ và báo gọn những file lỗi kèm lý do.
- **Thư viện** ([library.md](library.md)): danh sách, tìm không phân biệt hoa thường và dấu ("toan" khớp "Toán", "d" khớp "đ"), sắp xếp (Gần đây, Tên tiếng Việt, Điểm lần trước), **Làm mới trạng thái** chạy nền khi mở app và khi kích hoạt lại cửa sổ (so kích thước + thời gian sửa file), đủ 6 trạng thái file (`Sẵn sàng`, `Đang kiểm tra`, `Không tìm thấy file` + **Tìm file…**, `File hỏng`, `Cần app mới hơn`, `Đề có lỗi`), Xoá khỏi thư viện có Hoàn tác (`Ctrl+Z`, không xoá file gốc và không xoá lịch sử), **2 đề mẫu** đóng gói thành `.exam` trong `%LocalAppData%\ExamSuite\Samples\` lần đầu mở kèm dải chào mừng, Lịch sử thi → Kết quả cũ.
- **Trước khi thi → Làm bài → Rà soát & nộp → Kết quả → Xem lại bài, Luyện lại câu sai, Làm lại**: giữ nguyên quy tắc chấm điểm (thang 1000, ngưỡng đậu theo phần), `hideAnswers`, câu đã sửa sau lần thi (`QuestionFingerprint`), Kiểm tra đáp án ở Luyện tập, đánh dấu câu, bảng câu hỏi ở cột bên, đồng hồ ba mức và cảnh báo 5/1 phút, che câu khi tạm dừng, mỗi lúc một phiên, đóng cửa sổ làm bài khi chưa nộp hỏi "Bỏ bài?", đồng hồ không đếm lúc ngủ (`QueryUnbiasedInterruptTime`).
- **Bàn phím & Menu**: 3 luồng Học viên chạy hoàn toàn bằng bàn phím; `⌘` của macOS thành `Ctrl`, `MenuBar` (Tệp, Xem, Bài làm…) có phím truy cập `Alt` (QW14). `A–Z` không nuốt phím khi đang gõ trong `TextBox`/menu; phóng to/thu nhỏ map cả phím chính (`OEM_PLUS`/`OEM_MINUS`) lẫn Numpad (`Add`/`Subtract`).
- **Nền đọc** (năm bộ màu, chỉ vùng nội dung câu) và **Cỡ chữ nội dung** 100/115/130/150% (`Ctrl+=`/`Ctrl++`, `Ctrl+-`, `Ctrl+0`), nhớ giữa các lần mở.
- **Ngôn ngữ & Trợ năng**: tiếng Việt (nguồn) và tiếng Anh từ đầu (`.resw`), thuật ngữ theo [accessibility-localization.md](accessibility-localization.md); số/phần trăm/ngày giờ theo **ngôn ngữ giao diện, không theo Region** (`InterfaceCulture`); thang 1000 chữ số trơn; nhãn UI Automation cơ bản; trạng thái luôn biểu tượng + chữ; sáng/tối theo hệ thống; tương phản bảng màu theo phương án 8 của `library.md`.
- **Đề lớn**: danh sách ảo hoá (`ItemsRepeater`/`ListView`), giải mã ảnh theo kích thước hiển thị ngay từ W3; đo số cụ thể ở W5.

### Đợt 2 — Bản Admin (W4a–W4b, nối tiếp ngay sau W3 nếu còn thời gian)

Bám [authoring.md](authoring.md) và [import.md](import.md), tách hẳn thành `ExamSuite.Admin` (ADR 0003; `ExamSuite.Student` tuyệt đối không tham chiếu `ExamSuite.Authoring*` hay `ExamSuite.Import`):

- **Soạn đề (`W4a`):**
  - Thư viện của Admin đọc file ở **chế độ dễ** (có trạng thái `Có lỗi (Admin)` kèm nút **Sửa**), thêm nút **Đề mới (`Ctrl+N`)** và **Sửa (`Ctrl+E`)** trên đề `.exam` (sửa trực tiếp file gốc nhờ `QW5`; với `.oef`, nút Sửa tắt kèm chú thích "Dùng Import đề… để chuyển sang .exam rồi sửa" theo QO10).
  - Cửa sổ soạn đề **3 cột** (cây đề Section/Question, trình soạn câu/đáp án/ảnh/giải thích/thuộc tính đề, xem trước dùng chung `ReadingSurface` + cỡ chữ nội dung); màu nhấn burgundy (`#801638`) cho chế độ Soạn đề như `library.md`.
  - **Undo/Redo** (`Ctrl+Z`/`Ctrl+Y`), **kéo thả sắp xếp** câu và phần, **kiểm tra lỗi đề** (nhảy thẳng tới lỗi), **Lưu / Lưu thành…** (ghi atomic qua file tạm + thay thế, mở file ở `FileShare.Read` hợp lý để tránh lỗi khoá file Windows).
  - **Tự lưu & khôi phục sau crash**: vì WinUI 3 không có `DocumentGroup`/Versions như macOS, tự lưu nháp định kỳ và khi sửa sang `%LocalAppData%\ExamSuiteAdmin\Recovery\<docId>\`, xoá khi lưu/đóng sạch, hỏi khôi phục lần mở sau nếu app tắt đột ngột (luồng 5 của `overview.md`).
  - **Thử đề này** theo authoring.md (Nt0 chốt 2026-10-16): lưu rồi thử, đề phải đọc nghiêm được, tự thêm file vào Thư viện nếu chưa có, lần thử vào Lịch sử thi. (Bản nháp trước ghi "không cần thêm vào Thư viện": sai với hợp đồng, sửa 2026-12-12.)
- **Import đề… (`W4b`):**
  - Hỗ trợ **`.txt`**, **`.docx`** (đọc zip + XML bằng BCL `System.IO.Compression` + `System.Xml.Linq`, không thêm gói ngoài), **`.vce`** (ADR 0009, `docs/notes/vce-format.md`), và **`.oef`** (qua `OefReader` chế độ dễ, ADR 0014).
  - Bộ sửa mojibake, màn hình báo cáo import (`ImportReport`), tạo tài liệu soạn đề mới chưa lưu để người dùng rà sửa rồi lưu thành `.exam`.

### Đợt 3 — Hoàn thiện phát hành `0.1.0` (W5, sau khi Nt0 test tay)

- Sửa lỗi phát hiện từ cổng GW1 (Học viên) và GW2 (Admin).
- Mở file từ File Explorer + một tiến trình (`AppInstance.FindOrRegisterForKey` + `RedirectActivationToAsync`, khoá riêng giữa Student, Admin, Debug và bản cô lập): bộ cài đăng ký `.exam` mặc định (Học viên mở Thư viện & chọn đề; Admin mở cửa sổ soạn đề như macOS), `.oef` chỉ đăng ký `OpenWithProgids` cho bản Học viên (QO11, không cướp quyền mặc định của Open Exam Suite).
- Nghe `PBT_APMSUSPEND` (`RegisterSuspendResumeNotification`) tự tạm dừng `systemSleep`; subclass Win32 `WndProc` (`SetWindowSubclass` + `WM_QUERYENDSESSION`) gọi `ShutdownBlockReasonCreate` trong lúc hỏi "Bỏ bài?" hoặc hỏi lưu tài liệu soạn đề chưa lưu (QW13).
- Contrast themes: khi bật thì vùng nội dung câu bỏ Nền đọc, dùng màu hệ thống (QW15).
- Chế độ cô lập (`#if DEBUG`, `check_windows_rules.py` kiểm binary Release không còn chuỗi cô lập) + UI test **FlaUI + Axe.Windows** (3 lần mở app cho luồng 1–3 Học viên; thêm luồng 4–5 + Import cho bản Admin).
- Đo đề chuẩn 2.000 câu (`gen_large_exam.py --out`) trên **bản Release** (`EXAMSUITE_TIMING=1`), ghi `docs/notes/windows-measurements.md`.
- Bộ cài Inno Setup (hai bộ cài hoặc tuỳ chọn Học viên / Admin, kèm `.zip`), `CHANGELOG-windows.md`, `docs/install-windows.md`, `THIRD_PARTY_NOTICES`, quy trình phát hành tag `windows-v*`, đóng exec-plan v1.

### v1.1 (hoãn sau `0.1.0`)

| Tính năng | Lý do hoãn | Bước |
| --- | --- | --- |
| Xuất PDF kết quả, PDF đề (Admin) và In (`export-print.md`) | .NET không có bộ ghi PDF sẵn; chốt công cụ ở B1 (QW7). `ReviewItems` có sẵn ở lõi từ W1 | B1 |
| Thư viện lưới, lọc, kéo thả file, **Thông tin đề (`Ctrl+I`)**, **Hiện trong File Explorer**, **Khôi phục đề mẫu** (menu Trợ giúp) | Giữ v1 gọn (QW12) | B2 |
| Rà Narrator sâu theo bảng mục tiêu VoiceOver, Contrast themes sâu, tối ưu nếu số đo W5 sát ngân sách | Nhãn cơ bản và tương phản có từ v1 | B3 |

### Khác biệt cần ghi vào `docs/product/windows.md` (W1)

| Chủ đề | macOS | Windows | Căn cứ |
| --- | --- | --- | --- |
| Phím tắt | `⌘` | `Ctrl`; menu có phím truy cập `Alt` | Quy ước Windows |
| Menu | Thanh menu hệ thống (Tệp, Xem, Bài làm…) | `MenuBar` của WinUI trên cửa sổ Thư viện, Làm bài và Soạn đề, cùng tên mục và lệnh với macOS | QW14 |
| File đề trong Thư viện | Tham chiếu tại chỗ bằng bookmark | **Tham chiếu tại chỗ bằng đường dẫn đầy đủ** (app Win32 không sandbox, không cần bookmark); đổi tên/dời file thành Không tìm thấy file + **Tìm file…**; làm mới khi mở app & kích hoạt lại cửa sổ; `.oef` chuyển đổi mỗi lần đọc (QO9) | QW5 |
| Đề mẫu "Làm quen" | Ảnh câu 7 hiển thị phím tắt macOS (`⌘D`, `⌘.`) | Dùng chung nguyên `Samples/` của repo (đóng gói thành `.exam` vào `Samples/` trong `%LocalAppData%`, không sửa file mẫu chung); ghi chú `⌘`→`Ctrl` | Một nguồn đề mẫu chung |
| Khôi phục sau crash (Admin) | `ReferenceFileDocument` / `DocumentGroup` của macOS | Tự lưu nháp vào `%LocalAppData%\ExamSuiteAdmin\Recovery\` và hỏi khôi phục khi mở lại (W4a) | WinUI 3 không có `DocumentGroup` |
| Một tiến trình (W5) | macOS tự chuyển file mở vào app đang chạy | `AppInstance.FindOrRegisterForKey` + `RedirectActivationToAsync`; khoá riêng cho Student, Admin, Debug, cô lập | Tránh hai tiến trình cùng ghi kho |
| File association `.oef` (W5) | `LSHandlerRank = Alternate` | `.exam` đăng ký mặc định; `.oef` chỉ đăng ký `OpenWithProgids` ("Open with") cho bản Học viên | plan-oef.md QO11 |
| Đóng cửa sổ, tắt máy | Đóng Thư viện thì thoát (Học viên); đóng khi chưa nộp/chưa lưu thì hỏi | Giữ nguyên (`Alt+F4` như đóng cửa sổ); W5 thêm `WM_QUERYENDSESSION` + `ShutdownBlockReasonCreate` | QW13 |
| Đồng hồ và máy ngủ | `SuspendingClock`; nghe thông báo ngủ | `ISessionClock` dùng `QueryUnbiasedInterruptTime` (không đếm lúc ngủ); W5 thêm nghe `PBT_APMSUSPEND` | exam-session.md |
| Dữ liệu cục bộ | SwiftData theo bundle ID (tách riêng 2 bản) | SQLite trong `%LocalAppData%\ExamSuite\` (Học viên) và `%LocalAppData%\ExamSuiteAdmin\` (Admin); Debug thêm hậu tố `-Debug` để tách hẳn kho thật; UI test trong thư mục tạm | Bài học macOS |
| Contrast themes (W5) | Increase Contrast kiểm tay | Bật Contrast themes thì vùng nội dung bỏ Nền đọc, dùng màu hệ thống | QW15 |

## Phần 2 · Kiến trúc

### Lựa chọn công nghệ

- **Chọn:** **C# / .NET 10 (LTS) + WinUI 3 (Windows App SDK)** — Fluent native Windows 11, UI Automation cho Narrator, BCL có zip, XML (đọc `.docx`), SHA-256, NFC, `ulong`; toàn bộ lõi, dữ liệu, import và ViewModel tách khỏi Windows SDK (`net10.0`).
- **Loại:** Swift trên Windows qua C ABI, Kotlin/Compose Multiplatform Desktop, Avalonia/Electron/Flutter (ADR 0006).

> **Ranh giới bản quyền (ADR 0001).** Open Exam Suite cũng viết bằng C# (.NET + Avalonia, GPLv3). Toàn bộ code trong `windows/` viết mới từ `docs/product/*.md` và `fixtures/` của repo này; không mở, không chép, không dịch code OES. DESIGN_BRIEF chỉ đọc qua link.

### Cấu trúc `windows/` (tách ranh giới ADR 0003 ngay từ W1)

```text
windows/
├── ExamSuite.slnx
├── ExamSuite.Portable.slnx        # Toàn bộ project net10.0 thuần + test của chúng (build/test mọi OS)
├── Directory.Build.props          # nullable, TreatWarningsAsErrors, analyzer CA13xx ở mức lỗi
├── Directory.Packages.props       # quản gói tập trung; check_windows_rules.py so với danh sách ADR
├── src/
│   ├── ExamSuite.Core/            # net10.0, không Windows SDK: model, StrictJson, ExamValidator (mã + đối số),
│   │                              # Scorer, ExamComposer (SplitMix64), ExamSession (+ISessionClock),
│   │                              # ExamPackageReader (nghiêm & dễ), ExamPackageWriter, ProtobufWire + OefReader,
│   │                              # QuestionFingerprint, AttemptPayload (riêng Windows), Markdown cơ bản, ReviewItems
│   ├── ExamSuite.Data/            # net10.0: SQLite v1 + migration, ExamStore (tham chiếu tại chỗ, làm mới, Tìm file…),
│   │                              # SampleExams (đóng gói Samples/ thành .exam lần đầu), SettingsStore
│   ├── ExamSuite.ViewModels/      # net10.0: ViewModel dùng chung (Thư viện, Trước khi thi, Làm bài, Rà soát,
│   │                              # Kết quả, Xem lại, Lịch sử), InterfaceCulture, LibraryPalette, ReadingPalette
│   ├── ExamSuite.UI/              # net10.0-windows10.0.22621.0 (WinUI 3 Class Library): giao diện dùng chung
│   │                              # cho cả hai bản app (Thư viện, Trước khi thi, Làm bài → Xem lại, ReadingSurface, .resw)
│   ├── ExamSuite.Student/         # WinUI 3 app Học viên — CHỈ tham chiếu Core, Data, ViewModels, UI (ADR 0003!)
│   ├── ExamSuite.Authoring.Core/  # W4a (net10.0): AuthoringEditor không UI, Undo/Redo, crash recovery, ghi atomic
│   ├── ExamSuite.Import/          # W4b (net10.0): bộ chuyển .txt, .docx (BCL zip+XML), .vce, .oef (dễ), mojibake
│   └── ExamSuite.Admin/           # W4a (WinUI 3 app Admin): tham chiếu UI + Authoring.Core + (W4b) Import,
│                                  # cửa sổ Soạn đề 3 cột, Thử đề này, luồng Import đề…
├── tests/
│   ├── ExamSuite.Core.Tests/      # xUnit, đọc tại chỗ ../../fixtures, ../../schema
│   ├── ExamSuite.Data.Tests/      # xUnit, SQLite trong thư mục tạm, đề mẫu đọc tại chỗ
│   ├── ExamSuite.ViewModels.Tests/# xUnit, gồm test tương phản màu & InterfaceCulture
│   ├── ExamSuite.Authoring.Tests/ # W4a: xUnit (net10.0) cho AuthoringEditor, Undo/Redo, recovery, round-trip ghi .exam
│   ├── ExamSuite.Import.Tests/    # W4b: xUnit (net10.0) cho .txt, .docx, .vce, .oef, mojibake
│   └── ExamSuite.UITests/         # W5: FlaUI + Axe.Windows, chạy trên Windows
└── scripts/
    ├── check_windows_rules.py     # ADR 0003 (Student không chứa Authoring/Import), danh sách gói, .resw vi↔en,
    │                              # chữ cứng XAML, chuỗi cô lập vắng ở Release
    └── check_windows.ps1          # rules + dotnet build/test (+ --ui ở W5)
```

### Thư viện (QW11)

| Nhóm | Gói | Ghi chú |
| --- | --- | --- |
| Nền tảng Microsoft (không cần ADR từng cái) | .NET 10 BCL (`System.IO.Compression`, `System.Xml.Linq`…), Windows App SDK (WinUI 3, `AppInstance`, MRT Core) | Nhúng vào app (`WindowsAppSDKSelfContained=true`) để giải nén `.zip` là chạy |
| Dữ liệu | `Microsoft.Data.Sqlite` (MIT) + `SQLitePCLRaw` (Apache-2.0) | Ghi trong ADR thư viện; chạy được mọi OS |
| Test | `xUnit` (Apache-2.0), `Microsoft.NET.Test.Sdk`; W5 thêm `FlaUI` (MIT), `Axe.Windows` (MIT) | Chỉ ở project test; `check_windows_rules.py` chặn gói test vào project app |
| Không dùng | CommunityToolkit.Mvvm, thư viện Markdown, Protobuf, OpenXML SDK (tự đọc `word/document.xml` bằng `System.Xml.Linq` như macOS), zip ngoài, WinAppDriver | Giữ tối giản theo ADR 0006 |
| Đóng gói (W5) | Inno Setup (công cụ build, không vào app) | Không vào `THIRD_PARTY_NOTICES` của app |
| v1.1 | Bộ ghi PDF nếu QW7 chọn thư viện | ADR riêng ở B1 |

### Bẫy đã biết khi viết lõi bằng C# (kiểm ngay ở W1)

| Quy tắc | Bẫy C# / .NET | Cách làm |
| --- | --- | --- |
| Độ dài đếm theo code point (`exam-format.md`) | `string.Length` đếm UTF-16 | `EnumerateRunes().Count()` |
| Khoảng trắng = 25 code point `White_Space` | `char.IsWhiteSpace` phụ thuộc bản Unicode của runtime | So theo đúng danh sách `whiteSpace` của `expected-verdicts.json` |
| JSON nghiêm: khoá trùng, `null`, dấu phẩy thừa, `NaN`, BOM, surrogate lẻ, sâu ≤ 32 → từ chối | `System.Text.Json` lấy khoá cuối khi trùng, `MaxDepth` 64, bỏ qua BOM khi đọc stream | Một lượt `StrictJson` (~200 dòng) trước khi giải mã; UTF-8 qua `new UTF8Encoding(false, throwOnInvalidBytes: true)`; đối chứng `fixtures/invalid-json/` |
| Mẫu id, `code`, `image` khớp cả chuỗi | `$` của .NET khớp cả trước `\n` cuối chuỗi | `\A…\z`, không `^…$` |
| So id không phân biệt hoa thường | `ToLower()` theo culture | `StringComparison.OrdinalIgnoreCase`, `ToLowerInvariant()` |
| Entry zip trùng tên → từ chối cả gói; ≤ 20.000 entry; giới hạn giải nén | `ZipArchive` không chặn trùng tên hay zip bomb; tên có `\` | Duyệt `Entries` kiểm trùng tên (`StringComparer.Ordinal`), cấm `\`, đọc qua stream có giới hạn, cộng dồn byte |
| SplitMix64, Fisher–Yates, rejection sampling; seed 64 bit dạng chuỗi thập phân | `long` mất bit dấu khi in | `ulong`, `ulong.Parse`/`ToString(CultureInfo.InvariantCulture)`; vector `fixtures/vectors/composer.json` |
| `.oef` (Protobuf) không thêm thư viện | — | `ProtobufWire` (~150 dòng) + `OefReader`, đối chứng `fixtures/oef/expected.json` |
| Tìm không dấu, "d" khớp "đ" | Chuẩn hoá NFD không tách đ/Đ | Bảng thay `đ`/`Đ`→`d` riêng sau khi bỏ dấu |
| Số, ngày giờ theo ngôn ngữ giao diện, không theo Region | `ToString()`, `string.Format`, `$"…"` không culture dùng Region | Một chỗ `InterfaceCulture` (lịch Gregorian); bật `CA1304, CA1305, CA1307, CA1309, CA1310, CA1311` ở mức lỗi |
| Đồng hồ không chạy khi máy ngủ | `Stopwatch`, `Environment.TickCount64` có thể đếm cả lúc ngủ | `QueryUnbiasedInterruptTime` trong `ISessionClock` thật (ở tầng app) |
| Khoá file trên Windows khi Admin ghi đè `.exam` đang tham chiếu (`QW5`) | `File.OpenRead` mặc định khoá ghi | Đọc file đề bằng `FileShare.ReadWrite \| FileShare.Delete` (đọc nhanh đóng ngay); Admin lưu atomic vào file tạm cùng thư mục rồi `File.Move(tmp, target, overwrite: true)` |

## Phần 3 · Lộ trình thực hiện (Cách A)

Mỗi vòng = **1 PR**; tài liệu (`docs/plans/active/windows-v1.md`, `windows.md`, `AGENTS.md`, `docs/process/review-and-merge.md`) cập nhật ngay trong PR code.

```mermaid
flowchart LR
  W1["Đợt 1 · W1: Khung, ADR,\nCI & Lõi ExamSuite.Core"] --> W2["Đợt 1 · W2: Data (tại chỗ)\n& ViewModels"]
  W2 --> W3["Đợt 1 · W3: UI Học viên,\nsmoke VM & .zip Học viên"]
  W3 --> GW1{{"Cổng GW1 (Ngày mai):\nNt0 test bản Học viên"}}
  W3 --> W4a["Đợt 2 · W4a: Admin Soạn đề\n(3 cột, Undo, Recovery, .zip)"]
  W4a --> W4b["Đợt 2 · W4b: Admin Import\n(.txt, .docx, .vce, .oef)"]
  W4b --> GW2{{"Cổng GW2:\nNt0 test bản Admin"}}
  GW1 --> W5["Đợt 3 · W5: Sửa lỗi, FlaUI/Axe,\nđo Release, Inno Setup"]
  GW2 --> W5
  W5 --> GW3{{"Cổng GW3:\nPhát hành 0.1.0"}}
```

### Đợt 1 — Bản Học viên (ưu tiên xong trong hôm nay 12/12/2026)

| Vòng / PR | Đầu ra | Rủi ro / Review | Kiểm chứng trong PR |
| --- | --- | --- | --- |
| **W1 · Khung & Lõi `ExamSuite.Core`** *(gộp W0 + W1)* | ADR Windows + ADR thư viện; `docs/product/windows.md`; exec-plan `docs/plans/active/windows-v1.md`; cập nhật `AGENTS.md`, `docs/process/review-and-merge.md`, `scripts/verify_scope.py` (xếp `windows/**` và `windows.yml` vào mức `none`, kèm `--self-test`); khung `windows/` (`ExamSuite.slnx`, `ExamSuite.Portable.slnx`, `Directory.Build.props`, `Directory.Packages.props`, `check_windows_rules.py` gồm luật ADR 0003, `check_windows.ps1`, `.github/workflows/windows.yml`); viết trọn **`ExamSuite.Core`** (kèm `ExamPackageReader` chế độ nghiêm & dễ, `ExamPackageWriter`, `OefReader`, JSON mẫu `AttemptPayload` riêng của Windows) | **Cao** (lõi chấm điểm, đọc `.exam`/`.oef`, chạm `verify_scope.py`): review độc lập phần lõi | `dotnet test ExamSuite.Portable.slnx` (trên VM Windows 11 và CI `windows-latest`) xanh 100% 5 bộ oracle (`expected-verdicts.json`, `invalid-json/`, `vectors/composer.json`, `vectors/question-fingerprints.json`, `oef/expected.json`), `large-exam.digest`, luật `Scorer`/`ExamComposer`/`ExamSession`/`ReviewItems`; `check_windows_rules.py` tự kiểm âm/dương; `scripts/verify_local.sh` xanh *(riêng PR W1 sửa `verify_scope.py` chạy mức `full`, từ W2 về `none`)* |
| **W2 · `ExamSuite.Data` (tại chỗ) & `ExamSuite.ViewModels`** | **`ExamSuite.Data`**: SQLite v1 (schema ghi file + test khoá dấu vân tay schema), `LibraryEntry` (đường dẫn đầy đủ, kích thước & mtime lần đọc trước, đủ 6 trạng thái file + `Có lỗi (Admin)` cho chế độ đọc dễ), `Attempt`, `ExamStore` (**tham chiếu tại chỗ** cho cả `.exam` và `.oef`, làm mới trạng thái chạy nền, trùng id hỏi Dùng file mới / Huỷ, **Tìm file…**, xoá có Hoàn tác không xoá file gốc và không xoá lịch sử, kho hỏng đổi tên `.broken-<thời điểm>`), `SampleExams` (đóng gói 2 đề mẫu từ `Samples/` thành `.exam` trong thư mục dữ liệu lần đầu mở), `SettingsStore`; **`ExamSuite.ViewModels`**: đủ ViewModel Học viên (Thư viện, Trước khi thi, Làm bài, Rà soát, Kết quả, Xem lại, Lịch sử), `InterfaceCulture`, bảng màu số `LibraryPalette` & `ReadingPalette` kèm **test tương phản màu** | **Cao** (schema SQLite, tham chiếu tại chỗ & làm mới, lưu lịch sử): review độc lập phần Data | Test xUnit `ExamSuite.Data.Tests` (SQLite thư mục tạm, dựng kho v1 từ file schema, 6 trạng thái file & làm mới khi file đổi/mất/tìm lại, đọc `.oef` tại chỗ, 1 test đọc nghiêm 2 đề mẫu) + `ExamSuite.ViewModels.Tests` (chỉ phần ViewModel thêm trên lõi, định dạng `InterfaceCulture` dưới Region khác, tương phản 5 bộ nền đọc sáng/tối) xanh trên VM & CI |
| **W3 · `ExamSuite.UI` + `ExamSuite.Student` & đóng gói `.zip`** | Thư viện giao diện dùng chung **`ExamSuite.UI`** và app **`ExamSuite.Student`** (`net10.0-windows10.0.22621.0`, `WindowsAppSDKSelfContained=true`): Thư viện danh sách (tìm không dấu, sắp xếp, làm mới khi kích hoạt cửa sổ, trạng thái file + nút Tìm file…, Xoá + Hoàn tác, dải chào mừng, Lịch sử thi), Thêm đề (`Ctrl+O`), Trước khi thi, cửa sổ Làm bài riêng (câu hỏi, ảnh phóng to, lựa chọn A–Z theo vị trí, bảng câu hỏi cột bên, đồng hồ 3 mức, cảnh báo 5/1 phút, che khi tạm dừng, Kiểm tra đáp án, Nền đọc, Cỡ chữ 100/115/130/150%, `MenuBar`, phím tắt desktop đầy đủ, hỏi "Bỏ bài?" khi đóng), Rà soát & nộp, Kết quả, Xem lại bài, Luyện lại câu sai, Làm lại; `.resw` `vi-VN`/`en-US`; sáng/tối; nhãn UI Automation cơ bản; `QueryUnbiasedInterruptTime` clock; job đóng gói **Release self-contained `.zip`** (`win-arm64` và `win-x64`) upload GitHub Actions Artifact | Thường | `check_windows.ps1` xanh trên VM & CI (kiểm ADR 0003: Student không chứa Authoring/Import); **chạy mở app thật trên VM Windows 11 (OSMates)** kiểm smoke cả 3 luồng (không crash XAML/binding, mở đề mẫu và `.oef`, làm mới trạng thái, lưu lần thi); có sẵn gói `.zip` Học viên. **Cổng GW1 (13/12/2026)**: Nt0 test tay bản Học viên |

### Đợt 2 — Bản Admin (làm nối tiếp ngay sau W3 nếu còn thời gian)

| Vòng / PR | Đầu ra | Rủi ro / Review | Kiểm chứng trong PR |
| --- | --- | --- | --- |
| **W4a · Soạn đề (`ExamSuite.Authoring.Core` + `ExamSuite.Admin`)** | `ExamSuite.Authoring.Core` (`net10.0`): `AuthoringEditor` không UI, Undo/Redo, kiểm tra lỗi đề, kéo thả sắp xếp, tự lưu nháp & khôi phục sau crash (`Recovery/`), ghi `.exam` atomic; **`ExamSuite.Admin`**: tái sử dụng `ExamSuite.UI` ở chế độ đọc dễ, thêm Đề mới (`Ctrl+N`), Sửa (`Ctrl+E` tắt với `.oef` kèm chú thích QO10), cửa sổ Soạn đề 3 cột (màu nhấn burgundy, xem trước dùng chung `ReadingSurface` + cỡ chữ), hỏi lưu khi đóng, **Thử đề này**; xuất **`.zip` self-contained** cho bản Admin | **Cao** (ghi `.exam` và khôi phục sau crash): review độc lập phần Authoring.Core | Test xUnit `ExamSuite.Authoring.Tests` (round-trip ghi rồi đọc nghiêm lại ra đúng dữ liệu + ảnh, Undo/Redo, kiểm lỗi, khôi phục sau crash); `check_windows_rules.py` xác nhận `ExamSuite.Student` vẫn sạch (ADR 0003); chạy smoke luồng 4 & 5 trên VM Windows 11 OSMates |
| **W4b · Import đề… (`ExamSuite.Import` + nối vào Admin)** | `ExamSuite.Import` (`net10.0`, chỉ dùng BCL): bộ chuyển `.txt`, `.docx`, `.vce` (ADR 0009), `.oef` (chế độ dễ, ADR 0014), sửa mojibake, `ImportReport`; nối màn hình Import đề… và báo cáo vào `ExamSuite.Admin` | **Cao** (parser `.vce`/`.docx`): review độc lập phần Import | Test xUnit `ExamSuite.Import.Tests` trên fixture tự soạn cho cả 4 định dạng + mojibake; chạy thử Import thực tế trên VM Windows 11 OSMates. **Cổng GW2**: Nt0 test tay bản Admin |

### Đợt 3 — Hoàn thiện phát hành `0.1.0` (sau khi Nt0 test tay)

| PR | Đầu ra | Kiểm chứng |
| --- | --- | --- |
| **W5 · Hoàn thiện & phát hành 0.1.0** | Sửa lỗi từ GW1 và GW2; một tiến trình (`RedirectActivationToAsync`) + file association (`.exam` mặc định, `.oef` ở `OpenWithProgids` cho bản Học viên); `PBT_APMSUSPEND` + `WM_QUERYENDSESSION`/`ShutdownBlockReasonCreate` (hỏi Bỏ bài / hỏi lưu Soạn đề); Contrast themes (QW15); chế độ cô lập (`#if DEBUG`, kiểm binary Release); UI test **FlaUI + Axe.Windows** (luồng 1–3 cho Học viên, luồng 4–5 + Import cho Admin; chạy CI nếu ổn định, không thì `local/verify-windows` trên VM); đo tay đề chuẩn 2.000 câu (`gen_large_exam.py --out`) trên **bản Release** (`EXAMSUITE_TIMING=1`), ghi `docs/notes/windows-measurements.md`; bộ cài Inno Setup (Học viên và Admin), `CHANGELOG-windows.md`, `docs/install-windows.md`, `THIRD_PARTY_NOTICES`, quy trình phát hành tag `windows-v*`, đóng exec-plan sang `docs/plans/completed/` | `check_windows.ps1 --ui` xanh trên SHA phát hành cho cả 2 bản; kiểm binary `ExamSuite.Student` Release không chứa `Authoring`/`Import` và không chứa chuỗi cô lập; bộ cài cài được và gỡ sạch trên Windows sạch. **Cổng GW3**: phát hành `0.1.0` |

### v1.1: 3 PR, 1 cổng (sau khi `0.1.0` ổn định)

- **B1:** PDF kết quả, PDF đề (Admin) và In (`ResultsReport`/`ExamReport` dựng từ `ReviewItems`, A4, chân trang mọi trang, nối test vào đuôi luồng có sẵn).
- **B2:** Thư viện lưới, lọc, kéo thả file, Thông tin đề (`Ctrl+I`), Hiện trong File Explorer, Khôi phục đề mẫu (menu Trợ giúp).
- **B3:** Rà Narrator sâu, Contrast themes sâu, tối ưu nếu W5 sát ngân sách → **Cổng GW4**.

### Thứ tự nhánh

`feature/windows-w1` → `feature/windows-w2` → `feature/windows-w3` → `feature/windows-w4a` → `feature/windows-w4b` → `feature/windows-w5`. Không xếp chồng quá một tầng.

## Phần 4 · Kiểm thử và bằng chứng merge

Áp dụng **6 quy tắc chống test trùng** của [plan-android-v1.md](plan-android-v1.md) Phần 4.

| Lớp | Công cụ | Chạy ở đâu | Giai đoạn | Phạm vi |
| --- | --- | --- | --- | --- |
| Lõi | xUnit | VM Windows, CI | W1 | 5 bộ oracle chung, JSON mẫu payload Windows, `Scorer`/`ExamComposer`/`ExamSession`/`ReviewItems`, bẫy C# |
| Dữ liệu | xUnit + SQLite tạm | VM Windows, CI | W2 | Schema v1, mở kho v1, tham chiếu tại chỗ (6 trạng thái, làm mới, Tìm file…, `.oef` tại chỗ), 2 đề mẫu |
| ViewModel & Màu | xUnit | VM Windows, CI | W2 | Phần ViewModel thêm, `InterfaceCulture` dưới Region khác, tương phản bảng màu sáng/tối |
| Soạn đề & Import | xUnit (`net10.0`) | VM Windows, CI | W4a, W4b | Round-trip ghi `.exam`, Undo/Redo, recovery sau crash, parser `.txt`/`.docx`/`.vce`/`.oef` + mojibake |
| Ranh giới, chuỗi, gói | Analyzer `CA13xx` + `check_windows_rules.py` | Mọi nơi | W1–W5 | ADR 0003 (`Student` không chứa `Authoring`/`Import`), đủ `.resw` `en-US`, không chữ cứng XAML, không gói ngoài ADR, chuỗi cô lập vắng ở Release |
| Smoke giao diện trực tiếp | Chạy app trên VM OSMates | VM Windows 11 | W3, W4a, W4b | Mở app thật kiểm luồng cơ bản, không crash XAML/binding trước khi giao Nt0 |
| Giao diện tự động & Trợ năng | FlaUI + Axe.Windows (chế độ cô lập) | CI hoặc VM (`local/verify-windows`) | W5 | Luồng 1–3 Học viên + luồng 4–5 & Import Admin + kiểm trợ năng mỗi màn |
| Hiệu năng | Đo tay trên **bản Release** (`EXAMSUITE_TIMING=1`) | Máy Windows / VM | W5 | Bảng ngân sách `large-exams.md`, ghi `windows-measurements.md` |

**Bằng chứng merge:**
- PR chỉ chạm `windows/**` và tài liệu (từ W2): check `windows` của `windows.yml` xanh + `local/verify` mức `none` (chỉ kiểm danh tính git).
- PR chạm `fixtures/**`, `schema/**`, đề mẫu: cả ba lõi (`local/verify` Swift, check `android`, check `windows`).
- PR W5 và cổng phát hành: thêm kết quả UI test (`windows.yml` hoặc `local/verify-windows` từ VM).

Vùng **rủi ro cao** (review độc lập): `ExamSuite.Core`, schema & `ExamStore` của `ExamSuite.Data`, `ExamSuite.Authoring.Core`, `ExamSuite.Import`, `fixtures/**`, `schema/**`.

## Phần 5 · Rủi ro

| Rủi ro | Cách xử lý |
| --- | --- |
| Ba lõi (Swift, Kotlin, C#) lệch nhau | Đổi hành vi lõi thì sửa `fixtures/` trước rồi cả ba bên cùng xanh |
| Vô tình chép code Open Exam Suite (cùng C#) | ADR 0001; không mở repo OES; review độc lập ở W1, W4a, W4b |
| Lọt code Soạn đề/Import vào bản Học viên | Tách hẳn `ExamSuite.Student` vs `ExamSuite.Admin`; `check_windows_rules.py` kiểm cả `.csproj` lẫn thư mục publish của `Student` (ADR 0003) |
| Khoá file Windows khi Admin sửa `.exam` đang tham chiếu tại chỗ (`QW5`) | Mở đọc dùng `FileShare.ReadWrite \| FileShare.Delete` và đóng stream ngay; Admin lưu atomic bằng file tạm rồi thay thế |
| Chạy nhanh W1–W3 trong 1 ngày dễ sót lỗi XAML/binding | W3 bắt buộc build & chạy mở thử app thật trên **VM Windows 11 (OSMates)** trước khi đóng PR |
| Định dạng theo Region lọt vào | `InterfaceCulture` một chỗ; `CA13xx` ở mức lỗi; test ViewModel dưới Region khác ngôn ngữ giao diện |
| Bản `.zip` không ký bị SmartScreen cảnh báo | Ghi hướng dẫn ngắn cho Nt0 khi gửi bản test; hoàn thiện `docs/install-windows.md` và cân nhắc ký mã ở W5 |
| UI test FlaUI không ổn định trên `windows-latest` (headless/WARP) | Ở W5 thử trên CI trước; không ổn định thì chuyển sang `local/verify-windows` trên VM |
| Agent đụng dữ liệu thật trên máy Windows | Bản Debug dùng `-Debug`; UI test dùng thư mục tạm; `AGENTS.md` cấm chạm `%LocalAppData%\ExamSuite\` và `%LocalAppData%\ExamSuiteAdmin\` |

## Quyết định đã chốt (Nt0 duyệt 12/12/2026)

| # | Câu hỏi | Chốt |
| --- | --- | --- |
| QW1 | Phạm vi app Windows? | **Cả hai bản Học viên + Admin** (tách theo ADR 0003); **Cách A**: hoàn thành bản Học viên trước trong hôm nay (`W1–W3`), làm tiếp bản Admin (`W4a–W4b`) ngay sau đó nếu còn thời gian |
| QW2 | C# / .NET 10 (LTS) + WinUI 3, viết lõi thứ ba kiểm qua oracle? | **Có** |
| QW3 | Nền tảng tối thiểu? | **Windows 11, `x64` và `arm64`** |
| QW4 | Cùng repo, thư mục `windows/`? | **Có**, dùng chung `schema/`, `fixtures/`, đề mẫu, `docs/product/` |
| QW5 | File đề trong Thư viện: tham chiếu tại chỗ hay chép vào app? | **Tham chiếu tại chỗ bằng đường dẫn đầy đủ** (như macOS: đủ 6 trạng thái file, Làm mới trạng thái, Tìm file…, `.oef` đọc lại mỗi lần mở, Admin bấm Sửa chỉnh thẳng file gốc) |
| QW6 | Payload lần thi? | **Định dạng riêng của Windows**, dùng chung `QuestionFingerprint` (như Android Q11) |
| QW7 | PDF kết quả, PDF đề và In? | **v1.1 (B1)**; công cụ chốt khi làm B1 |
| QW8 | Phân phối? | **Đợt 1 & 2: `.zip` self-contained** (`win-arm64` + `win-x64`) giải nén chạy ngay; **W5: thêm bộ cài Inno Setup**, GitHub Releases Pre-release tag `windows-v*`, chưa ký mã |
| QW9 | Môi trường Windows cho agent và test? | **VM Windows 11 trên OSMates đã sẵn sàng** (agent build/test/chạy thử trực tiếp trên VM); Nt0 test tay ở GW1/GW2 |
| QW10 | CI cho `windows/` và chỗ chạy UI test? | Bật `windows.yml` theo PR chạm `windows/**`, `fixtures/**`, `schema/**`, đề mẫu (rules + build + unit test + artifact `.zip`); **W5** thêm FlaUI/Axe (CI nếu ổn định, không thì `local/verify-windows` trên VM) |
| QW11 | Thư viện? | Nền tảng Microsoft (.NET BCL, Windows App SDK) không cần ADR từng cái; 1 ADR cho `Microsoft.Data.Sqlite` + `SQLitePCLRaw` và gói test (`xUnit`, `FlaUI`, `Axe.Windows`); ngoài ra phải có ADR |
| QW12 | Thư viện v1? | **Chỉ dạng danh sách**; lưới, lọc, kéo thả, Thông tin đề (`Ctrl+I`), Hiện trong File Explorer, Khôi phục đề mẫu sang **v1.1 (B2)** |
| QW13 | Đăng xuất/tắt máy khi chưa nộp/chưa lưu? | **W5**: subclass `WM_QUERYENDSESSION` + `ShutdownBlockReasonCreate` trong lúc hỏi |
| QW14 | Menu? | `MenuBar` của WinUI cùng tên mục và lệnh với macOS (Tệp, Xem, Bài làm…) |
| QW15 | Contrast themes? | **W5**: bật Contrast themes thì vùng nội dung bỏ Nền đọc, dùng màu hệ thống |

## Môi trường hiện có

- **Mac hiện chưa cài `.NET 10 SDK`**: agent build và chạy `dotnet test` trực tiếp trong **VM Windows 11 trên OSMates** (và CI `windows-latest`); có thể cài thêm `.NET 10 SDK` trên Mac sau nếu muốn chạy nhanh `ExamSuite.Portable.slnx` tại chỗ.
- **VM Windows 11 trên OSMates**: kiểm tra đầu W1 đã có `.NET 10 SDK`, Visual Studio Build Tools (workload Windows App SDK), Python 3 và Git; thiếu gì thì cài trong VM trước khi build.

## Hướng dẫn cho agent nhận plan (bắt đầu ngay W1)

1. Đọc `AGENTS.md`, `docs/WORKFLOW.md`, plan này, `docs/product/{exam-format,scoring,exam-session,exam-taking,library,accessibility-localization,large-exams}.md` (thêm `authoring.md` ở W4a, `import.md` và `docs/notes/vce-format.md` ở W4b), mọi ADR, `docs/process/review-and-merge.md`.
2. Toàn bộ bảng Quyết định `QW1–QW15` đã được Nt0 chốt ngày 12/12/2026; **bắt đầu ngay từ `W1`** trên nhánh `feature/windows-w1`, nối tiếp `W2` → `W3` để hoàn thành bản Học viên `.zip` trong hôm nay, sau đó làm tiếp `W4a` → `W4b` (bản Admin) nếu còn thời gian.
3. Mỗi vòng một PR (`feature/windows-w1`, `w2`, `w3`, `w4a`, `w4b`, `w5`); không push `main`, không tự merge; cập nhật exec-plan `docs/plans/active/windows-v1.md` trong cùng PR.
4. Tuyệt đối không mở, không đọc code Open Exam Suite (ADR 0001).
5. Không đọc/ghi/xoá `%LocalAppData%\ExamSuite\` hay `%LocalAppData%\ExamSuiteAdmin\` trên máy có dữ liệu thật; bản Debug luôn dùng hậu tố `-Debug`.
6. Trong `W3`, `W4a`, `W4b`, **bắt buộc build và chạy thử app thật trên VM Windows 11 (OSMates)** để xác nhận mở được, không crash XAML/binding và đi hết luồng cơ bản trước khi đóng PR.
7. Không kéo mục `W5` hay `v1.1` vào `W1–W4b`.
8. Báo cáo mỗi PR: lệnh đã chạy, số test, chạy ở đâu (VM/CI), đường dẫn/artifact `.zip` và danh sách mục cần Nt0 test tay.
