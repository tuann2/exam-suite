# Số đo đề lớn, bản Windows

Đề chuẩn của [large-exams.md](../product/large-exams.md): 2.000 câu, 200 ảnh, gói 60 MB, sinh bằng `python3
scripts/gen_large_exam.py --out <thư mục>` (dấu vân tay khớp `fixtures/large-exam.digest`). Đo trên bản **Release** tối ưu,
build với `-p:ExamSuiteIsolation=true` để bật chế độ cô lập (kho trong thư mục tạm, không ghi `%LocalAppData%`). Bản phát
hành không có chế độ cô lập; code đo thời gian giống hệt. Ngân sách lấy từ cột "Ngân sách Release" của large-exams.md; riêng
dòng đổi câu dùng cột "Main actor chặn tối đa" (16 ms). Số chỉ để ghi, không chặn merge. Mục mới nhất ở trên.

Cách đo: chạy app với `EXAMSUITE_TIMING=1`, app ghi dòng `Timing: <mã> <ms>` vào `startup.log` trong thư mục dữ liệu
(`Infrastructure/Timing.cs`). Bộ nhớ là working set của tiến trình (`Get-Process`). Lượt đi: mở app kèm file đề chuẩn →
Luyện tập → Bắt đầu → đổi câu bằng →/← và chọn đáp án bằng phím chữ → Rà soát & nộp → Nộp → Xem lại bài.

| Mã | Thao tác | Đo trên luồng |
| --- | --- | --- |
| `app.ready` | Từ lúc tiến trình bắt đầu tới khi Thư viện dựng xong | giao diện |
| `library.add` | Thêm đề (đọc nghiêm trên nền, ghi kho) tới khi thẻ Sẵn sàng | cả thao tác |
| `preExam.read` | Đọc lại nghiêm đề để mở Trước khi thi | cả thao tác |
| `attempt.start` | Bắt đầu: tạo đề, phiên, mở cửa sổ làm bài | giao diện |
| `attempt.render.<màn>` | Dựng màn (`attempt`: đổi câu hay chọn đáp án; `review`, `results`, `answers`) | giao diện |
| `attempt.submit` | Nộp: chấm, lưu lần thi, dựng Kết quả | giao diện |
| `history.open` | Mở Kết quả của lần thi cũ | giao diện |
| `authoring.read`, `authoring.open` | Bản Admin: đọc đề (nền), dựng cửa sổ soạn đề | nền / giao diện |
| `authoring.validate`, `authoring.save` | Bản Admin: kiểm đề (nền), lưu đề có ảnh | nền / giao diện |

## 2026-12-12 — W5, VM `meetnote-win` (Windows 11 24H2 arm64 trên Apple silicon), bản Học viên

| Thao tác | Đo được | Ngân sách | Ghi chú |
| --- | --- | --- | --- |
| `app.ready`, lần đầu (kho mới, cài đề mẫu) | 7.524 ms | ≤ 1 s | Vượt. Gồm khởi động .NET và Windows App Runtime tự chứa, chưa ReadyToRun |
| `app.ready`, lần sau | 4.383 ms; 1.814 ms | ≤ 1 s | Vượt; dao động theo cache của hệ điều hành |
| `library.add` | 493 ms | ≤ 1,5 s | Đạt |
| `preExam.read` | 288–384 ms | — | |
| `attempt.start` | 166–210 ms | ≤ 1,5 s | Đạt |
| `attempt.render.attempt` trước khi sửa | 190–206 ms | ≤ 16 ms | Vượt: mỗi lần đổi câu dựng lại cả bảng câu hỏi 2.000 ô |
| `attempt.render.attempt` sau khi sửa | 5–13 ms | ≤ 16 ms | Đạt: bảng câu hỏi dựng một lần, chỉ sửa ô đổi trạng thái (W5) |
| `attempt.render.review` | 318 ms | — | Rà soát & nộp liệt kê 1.999 câu chưa làm |
| `attempt.submit` (gồm dựng Kết quả 287 ms) | 379 ms | ≤ 500 ms | Đạt |
| `attempt.render.answers` (Xem lại bài) | 278 ms | — | |
| Bộ nhớ khi đang ở Xem lại bài | 349 MB | ≤ 400 MB | Đạt |

Còn mở: `app.ready` vượt ngân sách. Hướng xử lý là bật ReadyToRun khi publish và đo lại trên máy Windows thật (VM chạy
trên Apple silicon, không phải máy của người dùng). Ghi ở exec-plan.
