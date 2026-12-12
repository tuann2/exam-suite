# Phát hành bản Windows

Cách đóng và phát hành bản Windows (plan-windows-v1.md W5, QW8). Bản Windows phát hành từ CI: job `release` của
`.github/workflows/windows.yml` chạy khi Nt0 đẩy tag `windows-v*`. Agent không đẩy tag.

## Trước khi gắn tag

1. PR của phiên bản đã merge vào `main` bằng merge commit. Check `windows` của CI xanh trên SHA cuối. Phần UI test chạy
   trên VM (`check_windows.ps1 -UI`, mục Kiểm chứng của exec-plan) đã đạt.
2. `<Version>` trong `windows/src/ExamSuite.Student/ExamSuite.Student.csproj` và
   `windows/src/ExamSuite.Admin/ExamSuite.Admin.csproj` bằng phiên bản sắp phát hành, giống nhau ở cả hai file.
3. `CHANGELOG-windows.md` có mục `## [<phiên bản>] – …`. Job `release` lấy mục này làm ghi chú của Release.
4. Đã thử cài bộ cài lấy từ artifact của CI trên một máy Windows sạch: cài, mở `.exam` từ File Explorer, gỡ cài.

## Gắn tag

```
git switch main && git pull
git tag windows-v0.1.0
git push origin windows-v0.1.0
```

Job `release` dừng trước khi build nếu tag không khớp `<Version>` của hai app. Nếu khớp, job đóng 8 file (bản Học viên
và bản Admin, x64 và arm64, mỗi loại có `.zip` và `-setup.exe`) rồi tạo GitHub Release dạng **Pre-release**.

## Đóng tại chỗ (không phát hành)

Trên máy Windows có .NET 10 SDK, Python 3 và Inno Setup 6:

```
pwsh windows/scripts/check_windows.ps1 -Rid win-x64 -Package -Installer
```

File ra nằm ở `windows/artifacts/`. Thiếu Inno Setup thì chạy `windows/scripts/install_inno.ps1` (cần Chocolatey).

## Ký mã

Chưa ký (QW8), nên SmartScreen cảnh báo và Smart App Control có thể chặn. Ký mã cần chứng chỉ và một quyết định riêng của
Nt0. Khi có, ký `.exe` của app trước khi đóng bộ cài, rồi ký bộ cài.
