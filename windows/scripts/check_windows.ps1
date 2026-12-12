<#
.SYNOPSIS
  Kiểm bản Windows (plan-windows-v1.md Phần 4): luật repo (check_windows_rules.py, strings.py --check), test các project
  net10.0 thuần, build app WinUI (Windows), kiểm ranh giới ADR 0003 trên thư mục build. Đúng các bước của job `windows`
  trong .github/workflows/windows.yml. Không ghi commit status.

.PARAMETER Portable
  Chỉ luật và test (không build app WinUI): dùng khi máy không phải Windows.
.PARAMETER Rid
  Runtime của app WinUI khi build (win-x64 mặc định, hoặc win-arm64).
.PARAMETER Package
  Đóng thêm .zip tự chứa (Release) của bản Học viên và bản Admin vào windows/artifacts/.
.PARAMETER UI
  Chỉ chạy UI test (tests/ExamSuite.UITests: FlaUI + Axe.Windows) trên app Debug ở chế độ cô lập; cần Windows có màn hình
  đã đăng nhập. Build hai app Debug trước. Thư mục tạm của test: biến EXAMSUITE_UITEST_ROOT (VM: C:\src\uitest).
.PARAMETER Installer
  Cùng -Package: đóng thêm bộ cài Inno Setup của hai bản (windows/installer/ExamSuite.iss) vào windows/artifacts/.
  Cần Inno Setup 6 (ISCC.exe trên PATH hoặc ở Program Files (x86)\Inno Setup 6).
#>
param([switch]$Portable, [string]$Rid = 'win-x64', [switch]$Package, [switch]$Installer, [switch]$UI)

$ErrorActionPreference = 'Stop'
$windows = Split-Path -Parent $PSScriptRoot
Set-Location $windows
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:PYTHONUTF8 = '1'

# Chạy được cả Windows PowerShell 5.1 (VM) lẫn PowerShell 7 (CI, macOS).
$python = Get-Command python3 -ErrorAction SilentlyContinue
if (-not $python) { $python = Get-Command python -ErrorAction SilentlyContinue }
if (-not $python) { throw 'Cần Python 3 để chạy windows/scripts/check_windows_rules.py' }
& $python.Source (Join-Path $PSScriptRoot 'check_windows_rules.py')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $python.Source (Join-Path $PSScriptRoot 'strings.py') --check
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if ($UI) {
    $platform = if ($Rid -eq 'win-arm64') { 'ARM64' } else { 'x64' }
    foreach ($p in 'src/ExamSuite.Student/ExamSuite.Student.csproj', 'src/ExamSuite.Admin/ExamSuite.Admin.csproj') {
        dotnet build $p --nologo -c Debug -r $Rid -p:Platform=$platform
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    dotnet test tests/ExamSuite.UITests/ExamSuite.UITests.csproj --nologo -c Debug
    exit $LASTEXITCODE
}

dotnet test ExamSuite.Portable.slnx --nologo -c Debug
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$onWindows = $env:OS -eq 'Windows_NT'
if ($Portable -or -not $onWindows) {
    Write-Host 'check_windows: đạt (luật + test project thuần)'
    exit 0
}

$platform = if ($Rid -eq 'win-arm64') { 'ARM64' } else { 'x64' }
dotnet build src/ExamSuite.Student/ExamSuite.Student.csproj --nologo -c Debug -r $Rid -p:Platform=$platform
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$output = Join-Path $windows "src/ExamSuite.Student/bin/$platform/Debug/net10.0-windows10.0.22621.0/$Rid"
& $python.Source (Join-Path $PSScriptRoot 'check_windows_rules.py') --publish-dir $output
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet build src/ExamSuite.Admin/ExamSuite.Admin.csproj --nologo -c Debug -r $Rid -p:Platform=$platform
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if ($Package) {
    # Bản Học viên (kiểm thêm ranh giới ADR 0003 trên thư mục publish) và bản Admin, mỗi bản một .zip tự chứa.
    foreach ($app in @(@{ Project = 'ExamSuite.Student'; Name = 'ExamSuite'; Student = $true }, @{ Project = 'ExamSuite.Admin'; Name = 'ExamSuiteAdmin'; Student = $false })) {
        $csproj = "src/$($app.Project)/$($app.Project).csproj"
        $version = ([xml](Get-Content $csproj)).Project.PropertyGroup.Version | Select-Object -First 1
        $publish = Join-Path $windows "artifacts/publish/$($app.Name)-$version-$Rid"
        if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
        dotnet publish $csproj --nologo -c Release -r $Rid -p:Platform=$platform -o $publish
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        if ($app.Student) {
            & $python.Source (Join-Path $PSScriptRoot 'check_windows_rules.py') --publish-dir $publish --release-dir $publish
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }
        $zip = Join-Path $windows "artifacts/$($app.Name)-$version-$Rid.zip"
        if (Test-Path $zip) { Remove-Item -Force $zip }
        Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $zip
        Write-Host "check_windows: đã đóng $zip"
        foreach ($license in @('LICENSE.txt', 'NOTICE.txt', 'THIRD_PARTY_NOTICES.txt')) {
            if (-not (Test-Path (Join-Path $publish $license))) { throw "Thiếu $license trong $publish" }
        }
        if ($Installer) {
            $iscc = Get-Command ISCC.exe -ErrorAction SilentlyContinue
            $isccPath = if ($iscc) { $iscc.Source } else { Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe' }
            if (-not (Test-Path $isccPath)) { throw 'Cần Inno Setup 6 (ISCC.exe) để đóng bộ cài' }
            $kind = if ($app.Student) { 'Student' } else { 'Admin' }
            & $isccPath /Q "/DApp=$kind" "/DRid=$Rid" "/DVersion=$version" "/DSource=$publish" "/DOutput=$(Join-Path $windows 'artifacts')" (Join-Path $windows 'installer/ExamSuite.iss')
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
            Write-Host "check_windows: đã đóng bộ cài $($app.Name)-$version-$Rid-setup.exe"
        }
    }
}
