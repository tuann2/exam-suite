<#
.SYNOPSIS
  Kiểm bản Windows: luật repo (check_windows_rules.py), build và test (plan-windows-v1.md Phần 4).
  Đúng các bước của job `windows` trong .github/workflows/windows.yml. Không ghi commit status.

.PARAMETER Portable
  Chỉ build và test ExamSuite.Portable.slnx (project net10.0 thuần), dùng khi máy không phải Windows.
#>
param([switch]$Portable)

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

$onWindows = $env:OS -eq 'Windows_NT'
$solution = if ($Portable -or -not $onWindows) { 'ExamSuite.Portable.slnx' } else { 'ExamSuite.slnx' }
dotnet test $solution --nologo -c Debug
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "check_windows: đạt ($solution)"
