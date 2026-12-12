# Changelog bản Windows

Theo [Keep a Changelog](https://keepachangelog.com/vi/1.1.0/), phiên bản theo semver; tag `windows-v<phiên bản>` (tag `v*`
là của bản macOS). Bản macOS ghi ở `CHANGELOG.md`, bản Android ở `android/CHANGELOG.md`, bản iOS ở `CHANGELOG-ios.md`.
Cài đặt: `docs/install-windows.md`; phát hành: `docs/process/windows-release.md`.

## [Unreleased]

## [0.1.0] – bản Windows đầu tiên

Bản Windows đầu tiên của Exam Suite, gồm bản **Học viên** và bản **Admin**. Chạy trên Windows 11, máy x64 hoặc arm64. Có
bộ cài (cài cho tài khoản đang dùng, không cần quyền quản trị) và bản `.zip` giải nén là chạy. Bản này chưa ký mã nên
SmartScreen sẽ cảnh báo. Hành vi theo tài liệu của bản macOS; những chỗ khác ghi ở `docs/product/windows.md`.

### Added

- **Thư viện** dạng danh sách: tham chiếu file `.exam` và `.oef` ngay tại chỗ, đủ trạng thái file, Làm mới trạng thái, Tìm
  file…, hai đề mẫu, Lịch sử thi.
- **Làm bài** Luyện tập và Thi: Trước khi thi, đồng hồ không đếm lúc máy ngủ, Rà soát & nộp, Kết quả, Xem lại bài, Nền đọc,
  cỡ chữ nội dung, đủ phím tắt bàn phím.
- **Soạn đề** (bản Admin): cây đề kéo thả được, Hoàn tác/Làm lại, kiểm đề chạy nền, ảnh của câu, xem trước, nháp khôi
  phục sau khi app tắt đột ngột, Thử đề này.
- **Import đề…** (bản Admin) từ `.txt`, `.docx`, `.vce`, `.oef`, kèm báo cáo import.
- Mở file từ File Explorer: bộ cài gắn `.exam` với bản Học viên, đưa `.oef` vào mục Open with. App đang mở thì file chuyển
  vào cửa sổ đang mở, không mở thêm app thứ hai.
- Máy ngủ khi đang làm bài thì bài tự tạm dừng. Đăng xuất hay tắt máy khi còn bài chưa nộp hoặc đề chưa lưu thì app chặn
  tắt máy kèm lý do và hỏi như khi thoát.
- Bật Contrast themes thì vùng nội dung câu dùng màu của chủ đề tương phản.
- Giao diện tiếng Việt và tiếng Anh, theo ngôn ngữ hiển thị của Windows.

### Chưa có (để v1.1)

Xuất PDF và In, Thư viện dạng lưới và bộ lọc, kéo thả file vào Thư viện, Thông tin đề, Hiện trong File Explorer, Khôi
phục đề mẫu.
