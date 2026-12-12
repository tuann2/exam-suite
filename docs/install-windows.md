# Cài Exam Suite trên Windows (bản thử)

Bản thử của W3 (plan-windows-v1.md). Bộ cài và hướng dẫn đầy đủ (gỡ cài, cập nhật, mở file từ File Explorer) có ở W5.

## Cần có

- Windows 11, máy x64 (Intel/AMD) hoặc arm64 (Snapdragon).
- Không cần cài .NET hay Windows App Runtime: bản `.zip` đã chứa sẵn.

## Cài

1. Tải file đúng loại máy (bản Học viên `ExamSuite-…`, bản Admin có Soạn đề `ExamSuiteAdmin-…`):
   - `…-0.1.0-win-x64.zip` cho máy Intel/AMD;
   - `…-0.1.0-win-arm64.zip` cho máy Snapdragon.
   Không biết máy loại nào: mở **Settings › System › About**, xem dòng **System type**.
2. Bấm chuột phải vào file `.zip` › **Extract All…** › chọn thư mục, ví dụ `C:\Users\<tên>\Apps\ExamSuite`.
3. Mở thư mục vừa giải nén, chạy **ExamSuite.exe** (bản Admin: **ExamSuiteAdmin.exe**).
4. Bản thử chưa ký mã nên Windows có thể hiện **Windows protected your PC**: bấm **More info** › **Run anyway**.
   Máy bật **Smart App Control** có thể chặn hẳn app chưa ký; khi đó dùng máy khác để thử, hoặc chờ bản có chữ ký.

## Dùng thử

- Lần đầu mở có sẵn hai đề mẫu. Chọn một đề › **Luyện tập** hoặc **Thi**.
- **Thêm đề…** (Ctrl+O) để chọn file `.exam` hay `.oef`. File được tham chiếu tại chỗ: dời hay đổi tên file thì đề hiện
  **Không tìm thấy file**, chọn **Tìm file…** để trỏ lại.
- Ngôn ngữ giao diện theo ngôn ngữ hiển thị của Windows (tiếng Việt hoặc tiếng Anh).

## Dữ liệu

Thư viện và Lịch sử thi ở `%LocalAppData%\ExamSuite\` (bản Admin: `%LocalAppData%\ExamSuiteAdmin\`, kèm nháp khôi phục của
Soạn đề trong `Recovery\`). Xoá thư mục ứng dụng không xoá dữ liệu này.
