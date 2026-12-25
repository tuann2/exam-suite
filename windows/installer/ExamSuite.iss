; Bộ cài Inno Setup của bản Windows (plan-windows-v1.md W5, QW8; windows.md "Mở file từ File Explorer").
; Một kịch bản cho cả hai bản app, chọn bằng /DApp=Student|Admin, cùng /DRid=win-x64|win-arm64, /DVersion=…,
; /DSource=<thư mục publish> và /DOutput=<thư mục ra>. check_windows.ps1 -Installer gọi ISCC với các tham số này.
; Cài cho người dùng hiện tại (không cần quyền quản trị, không UAC): app vào %LocalAppData%\Programs, liên kết file ở
; HKCU\Software\Classes. Gỡ cài xoá app và liên kết file, giữ dữ liệu ở %LocalAppData%\ExamSuite(Admin)\ (như bản macOS).
; Chưa ký mã (QW8): SmartScreen cảnh báo, xem docs/install-windows.md.

#ifndef App
  #error Thiếu /DApp=Student hoặc /DApp=Admin
#endif
#ifndef Rid
  #error Thiếu /DRid=win-x64 hoặc /DRid=win-arm64
#endif
#ifndef Version
  #error Thiếu /DVersion
#endif
#ifndef Source
  #error Thiếu /DSource (thư mục dotnet publish)
#endif
#ifndef Output
  #define Output "."
#endif

#if App == "Student"
  #define AppName "Exam Suite"
  #define ExeName "ExamSuite.exe"
  #define AppKey "ExamSuite"
  ; AppId cố định để bản sau cài đè đúng bản trước.
  #define AppGuid "{{6B0E3D52-6A55-4E57-9C2B-2F2F0B7E1A01}"
#elif App == "Admin"
  #define AppName "Exam Suite Admin"
  #define ExeName "ExamSuiteAdmin.exe"
  #define AppKey "ExamSuiteAdmin"
  #define AppGuid "{{6B0E3D52-6A55-4E57-9C2B-2F2F0B7E1A02}"
#else
  #error App phải là Student hoặc Admin
#endif

#if Rid == "win-arm64"
  #define Arch "arm64"
#elif Rid == "win-x64"
  #define Arch "x64compatible"
#else
  #error Rid phải là win-x64 hoặc win-arm64
#endif

[Setup]
AppId={#AppGuid}
AppName={#AppName}
AppVersion={#Version}
AppVerName={#AppName} {#Version}
AppPublisher=Nt0
AppPublisherURL=https://github.com/tuann2/exam-suite
AppSupportURL=https://github.com/tuann2/exam-suite/issues
DefaultDirName={localappdata}\Programs\{#AppKey}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed={#Arch}
ArchitecturesInstallIn64BitMode={#Arch}
ChangesAssociations=yes
UninstallDisplayIcon={app}\{#ExeName}
UninstallDisplayName={#AppName}
LicenseFile={#Source}\LICENSE.txt
OutputDir={#Output}
OutputBaseFilename={#AppKey}-{#Version}-{#Rid}-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
SetupLogging=yes
MinVersion=10.0.22000

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#ExeName}"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#ExeName}"; Tasks: desktopicon

[Registry]
; Liên kết file (windows.md, plan-oef.md QO11): bản Học viên là app mặc định của .exam và chỉ ở "Open with" của .oef
; (không cướp mặc định của Open Exam Suite); bản Admin chỉ ở "Open with" của .exam.
Root: HKCU; Subkey: "Software\Classes\{#AppKey}.Exam"; ValueType: string; ValueName: ""; ValueData: "Exam Suite Exam"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\{#AppKey}.Exam\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#ExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\{#AppKey}.Exam\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#ExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\.exam\OpenWithProgids"; ValueType: string; ValueName: "{#AppKey}.Exam"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#ExeName}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#AppName}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Applications\{#ExeName}\SupportedTypes"; ValueType: string; ValueName: ".exam"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Applications\{#ExeName}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#ExeName}"" ""%1"""
#if App == "Student"
Root: HKCU; Subkey: "Software\Classes\.exam"; ValueType: string; ValueName: ""; ValueData: "{#AppKey}.Exam"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.exam"; ValueType: string; ValueName: "Content Type"; ValueData: "application/vnd.examsuite.exam"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\{#AppKey}.Oef"; ValueType: string; ValueName: ""; ValueData: "Open Exam Suite (.oef)"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\{#AppKey}.Oef\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#ExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\{#AppKey}.Oef\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#ExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\.oef\OpenWithProgids"; ValueType: string; ValueName: "{#AppKey}.Oef"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#ExeName}\SupportedTypes"; ValueType: string; ValueName: ".oef"; ValueData: ""
#endif

[Run]
Filename: "{app}\{#ExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
