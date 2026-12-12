# Execution Plan: Exam Suite cho Windows, v1 (bản Học viên và bản Admin)

Date: 2026-12-12

## Status

Active. W1 (PR #17) và W2 (PR #18) đã xong và đạt re-review độc lập; W3 đã dựng xong trên nhánh `feature/windows-w3` (đã gộp bản sửa W2, chờ PR #17 merge để mở PR theo luật xếp chồng tối đa một tầng). Lộ trình ở [plan-windows-v1.md](../../product/plan-windows-v1.md)
Phần 3 (Cách A).

## Outcome

Hai app Windows 11 (x64, arm64) từ một codebase: **Exam Suite** (Học viên) mở `.exam` và `.oef` tham chiếu tại chỗ,
Thư viện, Trước khi thi, Làm bài trong cửa sổ riêng, Rà soát & nộp, Kết quả, Xem lại bài, Luyện lại câu sai, Làm lại,
Lịch sử thi, phím tắt desktop, Nền đọc, Cỡ chữ nội dung, sáng/tối, tiếng Việt và tiếng Anh; **Exam Suite Admin** thêm
Soạn đề và Import đề…. Lõi C# cùng kết luận với lõi Swift và Kotlin trên oracle chung. Phát hành 0.1.0 qua cổng GW3.

## Context

- Kế hoạch: [plan-windows-v1.md](../../product/plan-windows-v1.md) (Nt0 chốt QW1–QW15 ngày 2026-12-12).
- Chỗ khác macOS: [windows.md](../../product/windows.md). Hợp đồng còn lại: `docs/product/*.md` của macOS.
- Quyết định: [ADR 0015](../../decisions/0015-windows-dotnet-winui.md), [ADR 0016](../../decisions/0016-windows-thu-vien.md);
  ADR 0001 (không chép code Open Exam Suite), 0003 (hai bản app), 0014 (`.oef`).
- Quy trình: [review-and-merge.md](../../process/review-and-merge.md).

## Scope

In scope: W1–W5 của plan-windows-v1.md Phần 3, mỗi vòng một PR.

Out of scope: v1.1 (PDF và In, Thư viện lưới, lọc, kéo thả, Thông tin đề, Hiện trong File Explorer, Khôi phục đề mẫu,
rà Narrator sâu); đồng bộ giữa máy; ký mã; Microsoft Store.

## Approach

W1 (khung, ADR, CI, lõi) → W2 (dữ liệu tham chiếu tại chỗ, ViewModel) → W3 (giao diện Học viên, chạy thử trên VM, `.zip`)
→ cổng GW1 → W4a (Soạn đề) → W4b (Import) → cổng GW2 → W5 (hoàn thiện, UI test, đo, bộ cài) → cổng GW3. Lõi chuyển từ
lõi Kotlin của `android/core` (cùng repo, Apache-2.0, đã đạt mọi oracle), không đọc code Open Exam Suite.

Vòng làm việc: agent viết code trên Mac, gom `windows/` thành zip, chép sang VM Windows 11 arm64 `meetnote-win` của
OSMates (.NET SDK 10.0.405 cài ở `C:\Program Files\dotnet`), giải nén vào `C:\src\exam-suite\windows` (`C:\src\sync.ps1`),
chạy `C:\src\test.ps1` rồi lấy log về. Oracle (`fixtures/`, `schema/`, đề mẫu) chép một lần vào `C:\src\exam-suite`.

## Risks And Recovery

- Ba lõi lệch nhau: đổi luật lõi thì sửa oracle trước; `windows.yml` chạy cả khi PR chạm `fixtures/**`.
- Chép nhầm code Open Exam Suite: lõi chuyển từ lõi Kotlin của repo; review độc lập W1 (AGY) đối chiếu nguồn gốc.
- Lưu đè file đề đang được mở: Windows từ chối thay file đang mở dù có `FileShare.Delete`; bộ ghi thử lại tối đa ~2 giây.
- VM dùng chung với dự án khác (`meetnote-win`): OSMates tự chụp snapshot "Before claude-code" lúc bắt đầu; chỉ ghi vào
  `C:\src\` và `C:\Program Files\dotnet`.

## Progress

- [ ] W1 · Khung, ADR, CI và lõi `ExamSuite.Core`
  - [x] ADR 0015, 0016; `docs/product/windows.md`; exec-plan này
  - [x] Khung `windows/` (`Directory.Build.props`, `Directory.Packages.props`, `.editorconfig` với CA13xx mức lỗi, `global.json`)
  - [x] `ExamSuite.Core`: model, JSON nghiêm, kiểm đề có mã, đọc gói nghiêm và dễ, ghi gói nguyên tử, `.oef` đọc nghiêm,
        dấu vân tay, chấm điểm, chọn câu, phiên thi, Xem lại, payload, Markdown
  - [x] `ExamSuite.Core.Tests` trên VM: oracle chung, phiên thi, payload, Xem lại, gói, `.oef` bền vững
  - [x] `ExamSuite.slnx`, `ExamSuite.Portable.slnx`, `check_windows_rules.py`, `check_windows.ps1`, `.github/workflows/windows.yml`
  - [x] `scripts/verify_scope.py` (mức `none` cho `windows/**`), AGENTS.md, review-and-merge.md, index ADR
  - [x] PR #17; review độc lập (AGY): 9 phát hiện, đã sửa (commit `9750e55`, 2 mục nhỏ `4eb9ac6`), re-review độc lập đạt (APPROVE)
- [ ] W2 · `ExamSuite.Data` (tham chiếu tại chỗ) và `ExamSuite.ViewModels`
  - [x] `ExamSuite.Data`: kho SQLite v1, tham chiếu tại chỗ, phân loại hai lần đọc, trùng id, Tìm file…, Hoàn tác, làm mới,
        đề mẫu, lần thi, cài đặt (21 test)
  - [x] `ExamSuite.ViewModels`: `InterfaceCulture`, tìm không dấu, bảng màu + tương phản, cỡ chữ nội dung, Thư viện,
        Trước khi thi, làm bài, Kết quả, Xem lại (29 test)
  - [x] Review độc lập phần Data và ViewModels (AGY, 11 phát hiện): đã sửa toàn bộ và bổ sung unit test trên PR #18; re-review độc lập đạt (APPROVE), chờ merge PR #17 → #18
- [ ] W3 · `ExamSuite.UI`, `ExamSuite.Student`, chạy thử trên VM, `.zip` → cổng GW1
  - [x] Khung WinUI 3 (Windows App SDK 2.7.2, không đóng gói, tự chứa) build bằng `dotnet` CLI trên VM arm64
  - [x] Thư viện, Trước khi thi, cửa sổ làm bài (lựa chọn A–Z, bảng câu hỏi, đồng hồ, Tạm dừng, Kiểm tra đáp án, Nền đọc,
        cỡ chữ, MenuBar), Rà soát & nộp, Kết quả, Xem lại, Làm lại, Luyện lại câu sai, Lịch sử thi; chữ vi/en (`strings.py`)
  - [x] Chạy thử trên VM qua UI Automation: thêm đề mẫu, Luyện tập → Kiểm tra đáp án → Rà soát → xác nhận nộp → Kết quả →
        Xem lại; bản Release tự chứa chạy được từ thư mục publish
  - [x] `.zip` tự chứa x64 và arm64 (~94 MB); `check_windows.ps1 -Package`, workflow tải `.zip` làm artifact
  - [ ] PR (sau khi #17 merge: xếp chồng tối đa một tầng)
- [ ] W4a · Soạn đề (nhánh `feature/windows-w4a`, xếp chồng trên W3) → W4b · Import → cổng GW2
  - [x] `ExamSuite.Authoring.Core`: đề đang soạn (thay đổi nguyên thuỷ có thay đổi ngược), Hoàn tác/Làm lại gộp đoạn gõ,
        vị trí lỗi, mở đọc dễ kèm ảnh, lưu nguyên tử, nháp khôi phục (`RecoveryStore`); 28 test `ExamSuite.Authoring.Tests`
  - [x] `ExamSuite.Admin`: Thư viện đọc dễ + Đề mới, Mở để sửa…, Sửa (tắt với `.oef`); cửa sổ soạn đề 3 cột (cây đề có dấu
        lỗi, kéo thả, menu chuột phải; trình soạn đề/phần/câu, ảnh chọn file hoặc kéo thả; xem trước Luyện tập/Thi với Nền
        đọc và cỡ chữ; thanh lỗi bấm nhảy tới trường), Lưu/Lưu thành, hỏi lưu khi đóng, Thử đề này, hỏi khôi phục nháp
  - [x] Chạy thử trên VM qua UI Automation: Đề mới → sửa tên, Thêm câu, nội dung, lựa chọn, đáp án đúng, xoá lựa chọn, xoá
        câu, Hoàn tác, Làm lại → Thử đề này (hỏi chỗ lưu, đề vào Thư viện, mở Trước khi thi); app bị tắt ngang → mở lại hỏi
        khôi phục, khôi phục đúng nội dung và file gốc; Ctrl+W khi có thay đổi → Lưu ghi đúng file, nháp được dọn; Sửa từ
        Thư viện mở đúng file
  - [x] `check_windows.ps1` build và đóng `.zip` cả bản Admin
  - [x] Review độc lập (AGY, 11 phát hiện, 2 chặn merge): đã sửa hết. Nháp ghi theo số thế hệ (ghi nền chậm không dựng lại
        nháp cũ sau khi lưu hay ghi đè nháp mới); Hoàn tác về bản đã lưu thì xoá nháp; huỷ thoát giữ nháp của cửa sổ đã chọn
        Không lưu; hộp thoại của một cửa sổ xếp hàng (`Ui.ShowDialogAsync`) và chống hỏi lặp; file mở kèm xử lý xong mới hỏi
        khôi phục; `ReadWithMedia` một lượt giải nén; `info.json` ghi có thử lại, thiếu thì vẫn cứu nháp; kéo phần xuống cuối;
        kéo thả ảnh lỗi không làm sập app; báo ảnh thiếu/sai tên trong khung ảnh; tên file gợi ý tránh tên thiết bị; không mở
        hai cửa sổ cùng file khi khôi phục hay Lưu thành. Test 31 (`ExamSuite.Authoring.Tests`)
  - [x] Re-review độc lập (AGY): APPROVE, 11/11 đạt, không lỗi mới (commit `841ca49`)
  - [ ] Kéo thả trên cây đề và ảnh chưa thử bằng chuột thật (cổng GW2)
  - [ ] PR (sau khi #19 merge)
- [ ] W4b · Import đề… (nhánh `feature/windows-w4b`, rẽ từ `origin/feature/windows-w4a`)
  - [x] `ExamSuite.Core`: thêm chế độ đọc dễ (`ReadMode.Lenient`, `OefNote`) vào `OefReader` khớp `fixtures/oef/expected.json` phần đọc dễ (292 test `ExamSuite.Core.Tests`)
  - [x] `ExamSuite.Import` (`net10.0` thuần, chỉ bản Admin tham chiếu theo ADR 0003, không NuGet ngoài ADR 0016): `.txt`, `.docx` (`System.IO.Compression` + `XmlReader` chống DTD/XXE/zip bomb/độ sâu/path traversal), `.vce` (ADR 0009, đọc nhị phân + RVF, cắt cụt và đột biến có tính lại CRC chỉ ra lỗi có mã), `.oef` đọc dễ (giữ id dẫn xuất), sửa mojibake, báo cáo import có mã (giới hạn 1.000 mục/mã + tóm tắt); 12 test `ExamSuite.Import.Tests`
  - [x] `ExamSuite.Admin`: menu Tệp › Import đề… (Thư viện và cửa sổ soạn đề), cửa sổ riêng "Import đề" (`ImportWindow`: tiến độ + Huỷ, hộp xác nhận 4 ô có viền không placeholder, đóng là Huỷ), mở đề chưa lưu `AuthoringDocument.Unsaved` + bảng Báo cáo import ẩn/hiện được bấm nhảy tới câu; chữ vi/en trong bảng `A` của `strings.py` (213 khoá)
  - [x] Kiểm chứng trên VM `meetnote-win`: `ExamSuite.Portable.slnx` 385/385 test xanh; build `ExamSuite.Student` (ARM64, 0 tệp Authoring/Import theo ADR 0003) và `ExamSuite.Admin` (ARM64 + x64) 0 cảnh báo 0 lỗi; chạy thử luồng Import → Xác nhận → Cửa sổ soạn đề chưa lưu → bấm mục báo cáo nhảy tới câu qua UI Automation
  - [x] Review độc lập (subagent `research`, 9 phát hiện: 1 nhóm chặn merge ở `AdminMessages`/`strings.py`, 4 nên sửa, 4 nhỏ): đã sửa toàn bộ, bổ sung test DoS `.docx` và đột biến `.vce` có tính lại CRC, chạy lại xanh trên VM
  - [x] PR #21 (merge 2026-12-12)
- [ ] W5 · Hoàn thiện, UI test, đo, bộ cài → cổng GW3 (nhánh `feature/windows-w5`)
  - [x] Một tiến trình (`AppLaunch`, `AppInstance` theo thư mục dữ liệu): lần mở sau chuyển file sang tiến trình đang chạy
  - [x] Máy ngủ (`PBT_APMSUSPEND` + `RegisterSuspendResumeNotification`) tự tạm dừng; đăng xuất/tắt máy
    (`WM_QUERYENDSESSION` + `ShutdownBlockReasonCreate`) chặn kèm lý do và hỏi như khi thoát; thử trên VM bằng thông điệp giả lập
  - [x] Contrast themes: `ReadingPalette.Contrast`, đọc `SPI_GETHIGHCONTRAST`, vẽ lại khi đổi; thử bật/tắt trên VM
  - [x] Chế độ cô lập (`--ExamSuiteUITest`, `--ExamSuiteUITestChosenFile`) chỉ Debug và bản đo `-p:ExamSuiteIsolation=true`
  - [x] UI test `tests/ExamSuite.UITests` (FlaUI + Axe.Windows): luồng 1, 3 (Học viên), luồng 4, Import `.txt` (Admin);
    `check_windows.ps1 -UI`; chạy trên VM (CI chưa bật)
  - [x] Đo đề chuẩn trên bản Release: `docs/notes/windows-measurements.md`; đổi câu từ ~200 ms xuống 5–13 ms
  - [x] Bộ cài Inno Setup (`windows/installer/ExamSuite.iss`), `install_inno.ps1`, job `release` theo tag `windows-v*`,
    `windows/CHANGELOG.md`, `docs/install-windows.md`, `docs/process/windows-release.md`, `windows/THIRD_PARTY_NOTICES.md`
  - [ ] Sửa lỗi từ test tay GW1/GW2 (chờ Nt0)
  - [ ] `app.ready` vượt ngân sách 1 s (1,8–7,5 s trên VM): thử ReadyToRun, đo trên máy Windows thật

## Bàn giao W1–W3 (2026-12-12, đã xong; giữ để tra cứu)

Trạng thái nhánh và PR:
- PR #17 `feature/windows-w1` (W1): AGY duyệt (9/9 mục review đạt), check `windows` của CI xanh. Còn thiếu
  `scripts/verify_local.sh` mức full (PR chạm `scripts/verify_scope.py`, `.gitattributes`): cần OrbStack đang chạy và
  jsonschema hoặc `uv` (hỏi Nt0). Merge do Nt0.
- PR #18 `feature/windows-w2` (W2, base `feature/windows-w1`): review AGY phần Data đang chờ kết quả (file
  `review-w2-agy.md` trong thư mục nháp của phiên Claude, có thể đã mất: chạy lại review nếu cần). Sửa theo review rồi
  gộp W1 vào bằng `git merge`, không force-push.
- `feature/windows-w3` (W3, rẽ từ W2, đã đẩy, chưa PR): mở PR sau khi #17 merge. Đã chạy trọn luồng Luyện tập trên VM qua
  UI Automation; bản Release tự chứa chạy được; `.zip` x64/arm64 ở VM `C:\src\artifacts\`.

W3 còn lại trước cổng GW1:
- Kiểm chế độ Thi (đếm giờ, cảnh báo 5/1 phút, hết giờ sang Rà soát khoá), hỏi "Bỏ bài?" khi đóng cửa sổ làm bài và khi
  đóng Thư viện, phím A–Z/←/→/Ctrl+D/Ctrl+./Ctrl+Enter gõ thật (`input_actions`), giao diện tiếng Việt, Tìm file…,
  Xoá + Hoàn tác, mở Kết quả từ Lịch sử thi.
- Khởi động bản Release mất ~7 giây ở bước mở kho lần đầu trên VM: đo lại, xem có cần ReadyToRun.
- Nhật ký khởi động `StartupLog` (`%LocalAppData%\ExamSuite-Log\startup.log`) chỉ để gỡ lỗi; cân nhắc chỉ bật ở Debug.

Vòng làm việc trên VM `meetnote-win` (OSMates):
- Gom `windows/` thành zip trong thư mục nháp của phiên (quyền chép của OSMates cấp theo thư mục trên Mac), chép sang
  `C:\src\win.zip`, chạy `powershell -ExecutionPolicy Bypass -File C:\src\test.ps1 [-Project …]` (test, log ở
  `C:\src\test.log`, UTF-8) hoặc `C:\src\build.ps1` (build app arm64 Debug, log `C:\src\build.log`).
  `C:\src\sync.ps1` giải nén và robocopy vào `C:\src\exam-suite\windows` (giữ bin/obj).
- Chạy app: `vm_exec` với `desktop: true`, `user: tuann2`, `background: true`. Ảnh chụp màn hình bị kẹt khung cũ: kiểm
  bằng `screen_elements` / `element_action`.
- VM không có Python; luật repo chạy trên Mac: `python3 windows/scripts/check_windows_rules.py`,
  `python3 windows/scripts/strings.py --check` (sửa chữ giao diện ở `strings.py` rồi chạy không `--check`).

Bẫy đã gặp: ký tự Unicode vô hình (U+2028, U+FEFF…) trong chuỗi C# phải viết dạng escape `\uXXXX`; khoá `.resw` có dấu
chấm tra bằng `/` (`App/Name`); `AppWindow.Resize` tính pixel vật lý (dùng `WindowSizing.Apply`); `dotnet publish`
không chép `ExamSuite.pri` (đã có target chép).

## Decisions

- 2026-12-12: VM của plan là `meetnote-win` (máy Windows duy nhất trên OSMates, Windows 11 Pro 24H2 arm64). Mạng ra
  Internet hoạt động (NuGet trả 200) dù OSMates báo không tới được máy chủ tên của Mac.
- 2026-12-12: W1 chỉ có đọc `.oef` **nghiêm** (bản Học viên); đọc dễ kèm ghi chú (oracle `lenient` của
  `fixtures/oef/expected.json`) làm ở W4b cùng Import đề…, nơi duy nhất cần nó. Đọc gói `.exam` có cả nghiêm và dễ từ W1.
- 2026-12-12: Đề chuẩn 2.000 câu (`large-exam.digest`, `gen_large_exam.py`) chuyển sang W5 cùng bước đo; W1 không cần.
- 2026-12-12: Payload lần thi của Windows dùng đúng bố cục JSON của payload Android; JSON mẫu
  `windows/tests/ExamSuite.Core.Tests/Resources/attempt-payload-v1.json` trùng từng byte với bản Android (cùng phiên trên
  fixture `kien-thuc-chung`).
- 2026-12-12: `Microsoft.Data.Sqlite` 10.0.16 (SQLitePCLRaw 2.1.14): bản 10.0.0 kéo SQLitePCLRaw 2.1.11 có lỗ hổng mức
  cao GHSA-2m69-gcr7-jv3q, restore bị chặn (cảnh báo NuGet là lỗi).
- 2026-12-12: Trạng thái file không lưu trong kho: mở app thì mọi mục là Đang kiểm tra tới khi Làm mới xong (thông tin
  thẻ lưu để hiện ngay). Lý do có mã (`FileProblem` giữ `ExamFileError`), giao diện dựng câu từ `.resw`.
- 2026-12-12: Bảng màu tương phản đo trên nền cửa sổ/thẻ của Windows 11 (sáng `#FFFFFF`–`#EBEBEB`, tối `#202020`–`#323232`);
  "Theo hệ thống" của Nền đọc dùng nền thẻ của Windows 11.
- 2026-12-12 (W4a): Đóng cửa sổ soạn đề hỏi Lưu / Không lưu / Huỷ với mọi đề có thay đổi chưa lưu, kể cả đề đã có file:
  Windows không có Versions/Hoàn lại như macOS nên tự lưu tại chỗ (authoring.md phương án 15) sẽ mất bản trước không đường
  lui; windows.md "đóng khi chưa lưu thì hỏi". Ghi ở windows.md (Khác biệt).
- 2026-12-12 (W4a): Phím Soạn đề theo quy ước ⌘ → Ctrl, ⌥ → Alt (Ctrl+Alt+N, Ctrl+Alt+Enter, Ctrl+Alt+I), Làm lại Ctrl+Y như
  plan; thêm Alt+↑/↓ thay kéo thả bằng bàn phím. Ghi ở windows.md.
- 2026-12-12 (W4a): `Window.Close()` gọi từ code không phát `AppWindow.Closing`: menu Đóng (Ctrl+W) của cửa sổ soạn đề và menu
  Thoát của Thư viện tự hỏi trước khi đóng (`RequestCloseAsync`, `AppShell.RequestExitAsync`). Menu Thoát của W3 trước đó
  thoát luôn khi còn bài chưa nộp: đã sửa trong W4a.
- 2026-12-12 (W4a): Lưu đề chạy trên luồng giao diện (ghi file tạm rồi thay); đề 2.000 câu 60 MB ảnh có thể khựng lúc lưu: đo ở W5.
- 2026-12-12 (W4b): `ExamSuite.Import` là project `net10.0` thuần chỉ `ExamSuite.Admin` tham chiếu (ADR 0003); `.docx` đọc qua `System.IO.Compression` + `XmlReader` (`DtdProcessing.Prohibit`, giới hạn độ sâu, tổng giải nén, kiểm CRC-32), không thêm gói NuGet ngoài ADR 0016. Chế độ đọc dễ `.oef` nằm trong `OefReader` của `ExamSuite.Core` để dùng chung quy tắc và oracle `fixtures/oef/expected.json`.
- 2026-12-12 (W4a): Bản Admin không cho `ExamSuite.UI` tham chiếu phần Soạn đề: UI khai báo `IAppExtensions` (menu, nút, phím,
  hỏi lưu khi thoát), `ExamSuite.Admin` cài đặt; chữ riêng của Admin ở `ExamSuite.Admin/Strings` (bảng `A` của `strings.py`).
- 2026-12-12: Giao diện WinUI dựng bằng C# (XAML chỉ cho `App` và theme): build qua `dotnet` CLI trên VM ổn định hơn,
  luật "không chuỗi tiếng Việt viết cứng trong code giao diện" của `check_windows_rules.py` thay cho kiểm `x:Uid`.
  Chữ giao diện sinh từ một nguồn `windows/scripts/strings.py` (vi-VN nguồn, en-US), `--check` trong `check_windows.ps1`.
- 2026-12-12: `dotnet publish` của app không đóng gói không chép `ExamSuite.pri`: target `CopyAppPriToPublish` chép từ
  thư mục build; `Loc` có đường lùi đọc thẳng `ExamSuite.UI.pri`.
- 2026-12-12: Ảnh chụp màn hình của OSMates trên `meetnote-win` bị kẹt khung hình cũ; kiểm giao diện qua UI Automation
  (`screen_elements`, `element_action`). Kiểm bằng mắt (bố cục, màu) là việc của cổng GW1.
- 2026-12-12: Solution dùng định dạng `.slnx` (mặc định của .NET 10): `ExamSuite.slnx` và `ExamSuite.Portable.slnx` thay
  cho `.sln` + `.slnf` của bản nháp plan.
- 2026-12-12 (W5): Bộ cài cài cho người dùng hiện tại (`PrivilegesRequired=lowest`, `%LocalAppData%\Programs`, liên kết
  file ở HKCU): không cần quyền quản trị, không UAC. Bản Học viên là mặc định của `.exam`; `.oef` và bản Admin chỉ ở Open
  with. Gỡ cài giữ dữ liệu như bản macOS.
- 2026-12-12 (W5): `AccessibilitySettings` của WinRT làm app không đóng gói sập (lỗi khởi tạo kiểu khi mở cửa sổ làm bài):
  Contrast themes đọc bằng `SystemParametersInfo(SPI_GETHIGHCONTRAST)`, nghe đổi bằng `UISettings.ColorValuesChanged`.
- 2026-12-12 (W5): Bản Release để đo build với `-p:ExamSuiteIsolation=true` để không ghi `%LocalAppData%` của VM; bản phát
  hành không bật (`check_windows_rules.py --release-dir`).
- 2026-12-12 (W5): Changelog ở `windows/CHANGELOG.md` (như `android/CHANGELOG.md`) thay `CHANGELOG-windows.md` của plan: file
  ở gốc repo làm `verify_local.sh` chạy mức full (build macOS, iOS) cho PR chỉ chạm `windows/`.
- 2026-12-12 (W5): UI test chạy trên VM qua `check_windows.ps1 -UI` (VM không có Python: `C:\src\uitest.ps1`), chưa vào CI
  (QW10: thử CI sau khi ổn định).
- 2026-12-12: Thứ tự chạy test: lõi chạy được trên Mac nếu cài .NET 10 SDK, nhưng Mac chưa cài (plan); W1 chạy trên VM.

## Validation

- Focused proof: `dotnet test tests/ExamSuite.Core.Tests` trên VM Windows 11 arm64.
- Integration or end-to-end proof: W3 chạy app thật trên VM; W5 UI test FlaUI.
- Repository-required checks: check `windows` của `windows.yml`; `local/verify` theo `verify_scope.py`.

## Result

Chưa xong.
