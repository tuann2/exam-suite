# Cài Exam Suite trên Windows

Exam Suite cho Windows có hai bản: bản **Học viên** (`ExamSuite`) để luyện thi và bản **Admin** (`ExamSuiteAdmin`), có
thêm Soạn đề và Import đề…. Hai bản cài và chạy độc lập, dữ liệu để riêng.

## Cần có

- Windows 11, máy x64 (Intel/AMD) hoặc arm64 (Snapdragon).
- Không cần cài .NET hay Windows App Runtime vì app đã có sẵn cả hai.

Chưa biết máy mình loại nào thì mở **Settings › System › About** và xem dòng **System type**.

## Tải về

Vào trang [Releases](https://github.com/tuann2/exam-suite/releases), mở bản có tag `windows-v…` và tải file đúng loại máy:

| Bạn cần | Máy Intel/AMD | Máy Snapdragon |
| --- | --- | --- |
| Bộ cài bản Học viên | `ExamSuite-<phiên bản>-win-x64-setup.exe` | `ExamSuite-<phiên bản>-win-arm64-setup.exe` |
| Bộ cài bản Admin | `ExamSuiteAdmin-<phiên bản>-win-x64-setup.exe` | `ExamSuiteAdmin-<phiên bản>-win-arm64-setup.exe` |
| Bản giải nén là chạy (không cài) | `…-win-x64.zip` | `…-win-arm64.zip` |

Nên dùng bộ cài. Chỉ bộ cài mới gắn file đề với app, để bấm đúp vào file trong File Explorer là mở được.

## Cài bằng bộ cài

1. Chạy file `…-setup.exe` vừa tải.
2. Bản này chưa ký mã nên Windows có thể hiện **Windows protected your PC**. Bấm **More info** rồi **Run anyway**. Máy bật
   **Smart App Control** có thể chặn hẳn app chưa ký; khi đó chỉ dùng được trên máy khác.
3. Làm theo các bước của bộ cài. Bộ cài chỉ cài cho tài khoản Windows đang dùng nên không hỏi quyền quản trị. App nằm ở
   `%LocalAppData%\Programs\ExamSuite\` (bản Admin: `…\ExamSuiteAdmin\`), lối tắt ở menu Start.

Bộ cài bản Học viên gắn file:

- `.exam`: bấm đúp là mở bằng Exam Suite.
- `.oef` (đề của Open Exam Suite): có trong mục **Open with**, không thay app mặc định của file `.oef`.

Bộ cài bản Admin chỉ thêm Exam Suite Admin vào mục **Open with** của file `.exam`.

## Chạy bản .zip (không cài)

1. Bấm chuột phải vào file `.zip`, chọn **Extract All…** rồi chọn một thư mục, ví dụ `C:\Users\<tên>\Apps\ExamSuite`.
2. Mở thư mục đó, chạy **ExamSuite.exe** (bản Admin: **ExamSuiteAdmin.exe**). Nếu Windows cảnh báo, làm như bước 2 ở trên.

Bản `.zip` không gắn file đề. Muốn mở đề thì dùng **Thêm đề…** (Ctrl+O) trong app.

## Dùng

- Lần đầu mở app có sẵn hai đề mẫu. Chọn một đề rồi bấm **Luyện tập** hoặc **Thi**.
- **Thêm đề…** (Ctrl+O) chọn file `.exam` hay `.oef`. App đọc file ngay tại chỗ, không chép vào app. Dời hay đổi tên file
  thì đề hiện **Không tìm thấy file**; bấm **Tìm file…** để chỉ lại chỗ file.
- App đang mở mà bấm đúp vào một file đề khác, file đó vào luôn Thư viện của cửa sổ đang mở, không mở thêm app thứ hai.
- Máy ngủ khi đang làm bài thì bài tự tạm dừng, thời gian ngủ không bị trừ.
- Đăng xuất hay tắt máy khi còn bài chưa nộp (bản Admin: đề chưa lưu) thì Windows báo Exam Suite đang chặn tắt máy, và app
  hỏi như khi thoát. Nếu chọn **Shut down anyway** trên màn hình của Windows, bài chưa nộp sẽ mất.
- Ngôn ngữ giao diện theo ngôn ngữ hiển thị của Windows (tiếng Việt hoặc tiếng Anh).
- Bật **Contrast themes** (Settings › Accessibility) thì vùng nội dung câu dùng màu của chủ đề tương phản; lựa chọn Nền đọc
  có lại khi tắt chủ đề tương phản.

## Cập nhật

Chạy bộ cài của bản mới. Bộ cài thay app cũ, giữ nguyên Thư viện và Lịch sử thi. App đang mở thì bộ cài đề nghị đóng app
trước. Dùng bản `.zip` thì giải nén bản mới vào thư mục cũ, chọn ghi đè.

## Gỡ cài

Vào **Settings › Apps › Installed apps**, tìm **Exam Suite** (hoặc **Exam Suite Admin**) rồi chọn **Uninstall**. Gỡ cài
xoá app, lối tắt và phần gắn file, nhưng giữ dữ liệu (xem mục dưới). Bản `.zip` thì chỉ cần xoá thư mục đã giải nén.

## Dữ liệu

Thư viện, Lịch sử thi và cài đặt nằm ở `%LocalAppData%\ExamSuite\`. Bản Admin dùng `%LocalAppData%\ExamSuiteAdmin\`, trong
đó có thêm thư mục `Recovery\` chứa nháp khôi phục của Soạn đề. Gỡ cài hay xoá thư mục app đều không xoá dữ liệu này. Muốn
xoá hẳn thì xoá thư mục đó sau khi gỡ cài. File đề `.exam` và `.oef` của bạn vẫn nằm ở chỗ bạn để, app không đụng tới.
