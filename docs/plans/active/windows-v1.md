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
- [ ] W4a · Soạn đề → W4b · Import → cổng GW2
- [ ] W5 · Hoàn thiện, UI test, đo, bộ cài → cổng GW3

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
- 2026-12-12: Giao diện WinUI dựng bằng C# (XAML chỉ cho `App` và theme): build qua `dotnet` CLI trên VM ổn định hơn,
  luật "không chuỗi tiếng Việt viết cứng trong code giao diện" của `check_windows_rules.py` thay cho kiểm `x:Uid`.
  Chữ giao diện sinh từ một nguồn `windows/scripts/strings.py` (vi-VN nguồn, en-US), `--check` trong `check_windows.ps1`.
- 2026-12-12: `dotnet publish` của app không đóng gói không chép `ExamSuite.pri`: target `CopyAppPriToPublish` chép từ
  thư mục build; `Loc` có đường lùi đọc thẳng `ExamSuite.UI.pri`.
- 2026-12-12: Ảnh chụp màn hình của OSMates trên `meetnote-win` bị kẹt khung hình cũ; kiểm giao diện qua UI Automation
  (`screen_elements`, `element_action`). Kiểm bằng mắt (bố cục, màu) là việc của cổng GW1.
- 2026-12-12: Solution dùng định dạng `.slnx` (mặc định của .NET 10): `ExamSuite.slnx` và `ExamSuite.Portable.slnx` thay
  cho `.sln` + `.slnf` của bản nháp plan.
- 2026-12-12: Thứ tự chạy test: lõi chạy được trên Mac nếu cài .NET 10 SDK, nhưng Mac chưa cài (plan); W1 chạy trên VM.

## Validation

- Focused proof: `dotnet test tests/ExamSuite.Core.Tests` trên VM Windows 11 arm64.
- Integration or end-to-end proof: W3 chạy app thật trên VM; W5 UI test FlaUI.
- Repository-required checks: check `windows` của `windows.yml`; `local/verify` theo `verify_scope.py`.

## Result

Chưa xong.
