$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $scriptDir "src"
$outExe = Join-Path $scriptDir "XepPhoi.exe"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "Khong tim thay C# compiler tai $csc"
}

$srcFiles = Get-ChildItem -Path $srcDir -Filter "*.cs" | ForEach-Object { $_.FullName }

$refs = @(
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/r:Microsoft.CSharp.dll"
)

$iconPath = Join-Path $scriptDir "assets\xep_phoi.ico"
$iconArgs = @()
if (Test-Path $iconPath) {
    $iconArgs += "/win32icon:$iconPath"
}

Write-Host "Dang bien dich XepPhoi.exe..." -ForegroundColor Cyan
& $csc /nologo /target:winexe /optimize+ /out:$outExe $iconArgs $refs $srcFiles

if ($LASTEXITCODE -ne 0) {
    throw "Bien dich that bai (exit code $LASTEXITCODE)"
}

Write-Host "Thanh cong! Da tao: $outExe" -ForegroundColor Green
