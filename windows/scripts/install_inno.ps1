<#
.SYNOPSIS
  Cài Inno Setup 6 trên runner CI nếu chưa có (công cụ đóng bộ cài, không vào app; ADR 0016). Máy đã có ISCC.exe thì
  không làm gì. Dùng Chocolatey có sẵn trên runner windows-latest.
#>
$ErrorActionPreference = 'Stop'
$iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
if ((Get-Command ISCC.exe -ErrorAction SilentlyContinue) -or (Test-Path $iscc)) {
    Write-Host 'Inno Setup đã có'
    exit 0
}
choco install innosetup --yes --no-progress
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if (-not (Test-Path $iscc)) { throw "Cài Inno Setup xong mà không thấy $iscc" }
