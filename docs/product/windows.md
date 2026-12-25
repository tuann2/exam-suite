# Bản Windows: chỗ khác bản macOS

Thẩm quyền: ADR 0015, 0016; kế hoạch [plan-windows-v1.md](plan-windows-v1.md) (Nt0 chốt QW1–QW15 ngày 2026-12-12).
Mọi hành vi không ghi ở đây theo đúng tài liệu macOS: [overview.md](overview.md), [library.md](library.md),
[exam-taking.md](exam-taking.md), [exam-session.md](exam-session.md), [exam-format.md](exam-format.md),
[scoring.md](scoring.md), [authoring.md](authoring.md), [import.md](import.md),
[accessibility-localization.md](accessibility-localization.md), [large-exams.md](large-exams.md). Luật mobile của
[mobile.md](mobile.md) không áp cho Windows.

## Phạm vi

- Hai bản app từ một codebase (ADR 0003): **Exam Suite** (Học viên) và **Exam Suite Admin** (thêm Soạn đề, Import đề…).
- v1.1 (chưa làm): Xuất PDF và In, Thư viện dạng lưới, lọc, kéo thả file vào Thư viện, Thông tin đề (Ctrl+I), Hiện
  trong File Explorer, Khôi phục đề mẫu, rà Narrator sâu.

## Khác biệt

| Chủ đề | macOS | Windows |
| --- | --- | --- |
| Phím tắt | ⌘ | Ctrl; menu có phím truy cập Alt. Phóng to nhận cả phím chính (`=`/`+`, `-`) lẫn bàn phím số; chọn lựa chọn A–Z không nhận phím khi ô chữ hay menu đang giữ bàn phím |
| Menu | Thanh menu của hệ thống | `MenuBar` của WinUI trên cửa sổ Thư viện, cửa sổ làm bài và cửa sổ soạn đề, cùng tên mục và lệnh với macOS (Tệp, Xem, Bài làm…) |
| File đề trong Thư viện | Tham chiếu tại chỗ bằng bookmark | Tham chiếu tại chỗ bằng **đường dẫn đầy đủ** (app không bị sandbox). Đổi tên hay dời file thì thành Không tìm thấy file, **Tìm file…** chọn lại; Làm mới trạng thái khi mở app và khi cửa sổ Thư viện được kích hoạt lại (so kích thước và thời gian sửa với lần đọc trước). `.oef` đọc và chuyển đổi mỗi lần mở (plan-oef.md QO9) |
| Đề mẫu | Trong bundle app | Dùng chung `Samples/` của repo; lần đầu mở, app đóng gói thành `.exam` trong thư mục dữ liệu (`Samples\`) rồi tham chiếu như đề thường. Ảnh câu 7 của đề "Làm quen" vẽ phím ⌘ của macOS: trên Windows đọc là Ctrl |
| Dữ liệu cục bộ | SwiftData theo bundle ID | SQLite ở `%LocalAppData%\ExamSuite\` (Học viên), `%LocalAppData%\ExamSuiteAdmin\` (Admin). Bản Debug thêm hậu tố `-Debug` nên không bao giờ dùng chung kho với bản cài |
| Đồng hồ và máy ngủ | `SuspendingClock`; nghe thông báo máy sắp ngủ | Đồng hồ `QueryUnbiasedInterruptTime` (không đếm lúc ngủ, ngủ đông). Từ W5: nghe `PBT_APMSUSPEND` để tự tạm dừng (`systemSleep`) |
| Đóng cửa sổ, thoát app | Đóng Thư viện thì app thoát (bản Học viên); đóng khi chưa nộp/chưa lưu thì hỏi | Giữ nguyên; Alt+F4 như đóng cửa sổ. Từ W5: đăng xuất, khởi động lại, tắt máy khi chưa nộp/chưa lưu thì chặn tắt máy kèm lý do (`ShutdownBlockReasonCreate`) trong lúc hỏi; Windows vẫn cho người dùng ép tắt, khi đó bài chưa nộp mất |
| Mở file từ File Explorer (W5) | macOS gửi file vào app đang chạy; `.oef` là `Alternate` | Bộ cài (cho người dùng hiện tại, HKCU) đăng ký bản Học viên là mặc định của `.exam`; `.oef` chỉ ở "Open with" của bản Học viên (không cướp mặc định của Open Exam Suite, QO11); bản Admin chỉ ở "Open with" của `.exam`. Mở file khi app đang chạy thì file vào Thư viện của tiến trình đang chạy, cửa sổ Thư viện lên trước (`AppInstance`, mỗi thư mục dữ liệu một khoá). Bản `.zip` không gắn file |
| Khôi phục sau crash (Admin) | `DocumentGroup` của macOS | Tự lưu nháp vào `%LocalAppData%\ExamSuiteAdmin\Recovery\<cửa sổ>\` (vài giây sau mỗi thay đổi; mỗi cửa sổ giữ khoá độc quyền trên thư mục của nó), hỏi Khôi phục / Bỏ nháp / Để sau khi mở lại. Lưu xong thì xoá nháp, đóng sạch thì xoá thư mục |
| Đóng cửa sổ soạn đề (Admin) | Đề đã có file: tự lưu tại chỗ, không hỏi (Versions giữ bản trước; authoring.md phương án 15) | Windows không có Versions, nên **mọi** đề có thay đổi chưa lưu (kể cả đề đã có file) hỏi Lưu / Không lưu / Huỷ khi đóng (Ctrl+W, nút đóng, Alt+F4, thoát app); Huỷ giữ cửa sổ. Không thay đổi thì đóng luôn |
| Phím của Soạn đề (Admin) | ⌘N, ⇧⌘O, ⌘E, ⌘S, ⇧⌘S, ⌘Z, ⇧⌘Z, ⌘R, ⌥⌘N, ⌥⌘↩, ⌃⌘I, ⌘F | Ctrl+N, Ctrl+Shift+O, Ctrl+E, Ctrl+S, Ctrl+Shift+S, Ctrl+Z, **Ctrl+Y** (và Ctrl+Shift+Z), Ctrl+R, Ctrl+Alt+N, Ctrl+Alt+Enter, Ctrl+Alt+I, Ctrl+F, Ctrl+W; thêm Alt+↑/↓ đưa phần/câu lên xuống (thay kéo thả bằng bàn phím), Delete xoá dòng đang chọn trên cây đề. Ctrl+Z/Ctrl+Y trong ô chữ là Hoàn tác của đề |
| Contrast themes (W5) | Increase Contrast kiểm tay | Bật Contrast themes thì vùng nội dung câu bỏ Nền đọc, dùng màu hệ thống |
| Phân phối | DMG ký ad-hoc | `.zip` tự chứa (x64, arm64); W5 thêm bộ cài Inno Setup, chưa ký mã (SmartScreen cảnh báo; xem `docs/install-windows.md` khi có) |
