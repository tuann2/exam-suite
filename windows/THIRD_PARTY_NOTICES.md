# Thông báo bên thứ ba của bản Windows (Third-party notices, Windows)

Exam Suite cho Windows, cả bản Học viên và bản Admin (Copyright 2026 Nt0, giấy phép Apache-2.0, xem `LICENSE.txt` và
`NOTICE.txt` cạnh file chạy), đóng kèm trong thư mục app (bản `.zip` tự chứa và bộ cài) các thành phần mã nguồn mở dưới
đây. Gói NuGet theo ADR 0016 và `windows/Directory.Packages.props`. Thư viện chỉ dùng khi build hay test (xUnit,
Microsoft.NET.Test.Sdk, FlaUI, Axe.Windows, Microsoft.Windows.SDK.BuildTools, Inno Setup) không vào app.

Exam Suite for Windows (Student and Admin apps) ships the open-source components below next to the executable.
Build-time and test-only tools are not included.

| Thành phần (component) | Giấy phép (license) | Nguồn (source) |
| --- | --- | --- |
| .NET runtime (tự chứa, self-contained), gồm thông báo bên thứ ba của chính nó | MIT | https://github.com/dotnet/runtime |
| Windows App SDK và WinUI 3 (Windows App Runtime tự chứa) | MIT | https://github.com/microsoft/WindowsAppSDK, https://github.com/microsoft/microsoft-ui-xaml |
| C#/WinRT (`WinRT.Runtime`) | MIT | https://github.com/microsoft/CsWinRT |
| Microsoft.Data.Sqlite | MIT | https://github.com/dotnet/efcore |
| SQLitePCLRaw (`SQLitePCLRaw.core`, `bundle_e_sqlite3`, `provider.e_sqlite3`, `lib.e_sqlite3`) | Apache-2.0 (toàn văn: `LICENSE.txt`) | https://github.com/ericsink/SQLitePCL.raw |
| SQLite (`e_sqlite3.dll`) | Public domain | https://sqlite.org/copyright.html |

## MIT License

Áp dụng cho các thành phần ghi MIT ở bảng trên (applies to the components marked MIT above):

```
Copyright (c) .NET Foundation and Contributors
Copyright (c) Microsoft Corporation

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## SQLitePCLRaw

Copyright 2014-2024 SourceGear, LLC. Giấy phép Apache-2.0, cùng giấy phép với Exam Suite (toàn văn: `LICENSE.txt`).
