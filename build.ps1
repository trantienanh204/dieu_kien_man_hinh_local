$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}

$binDir = Join-Path $root "bin"
New-Item -ItemType Directory -Force -Path $binDir | Out-Null

$srcFiles = Get-ChildItem -Path (Join-Path $root "src") -Filter "*.cs" -Recurse | ForEach-Object { $_.FullName }
$exeOut = Join-Path $binDir "NexLink.exe"

Write-Host "Building NexLink.exe..."
& $csc /nologo /target:exe /optimize+ /out:$exeOut `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    /reference:System.Web.Extensions.dll `
    /reference:System.IO.Compression.dll `
    /reference:System.IO.Compression.FileSystem.dll `
    $srcFiles

if ($LASTEXITCODE -ne 0) {
    throw "Build failed for NexLink.exe"
}

$webDest = Join-Path $binDir "web"
if (Test-Path (Join-Path $root "web")) {
    New-Item -ItemType Directory -Force -Path $webDest | Out-Null
    Copy-Item -Path (Join-Path $root "web\*") -Destination $webDest -Recurse -Force
}

$testSrc = Join-Path $root "tests\NexLink.Tests.cs"
if (Test-Path $testSrc) {
    $libSrc = $srcFiles | Where-Object { $_ -notmatch "Program\.cs$" }
    $testExe = Join-Path $binDir "NexLink.Tests.exe"
    Write-Host "Building NexLink.Tests.exe..."
    & $csc /nologo /target:exe /optimize+ /out:$testExe `
        /reference:System.dll `
        /reference:System.Core.dll `
        /reference:System.Drawing.dll `
        /reference:System.Windows.Forms.dll `
        /reference:System.Web.Extensions.dll `
        /reference:System.IO.Compression.dll `
        /reference:System.IO.Compression.FileSystem.dll `
        $libSrc $testSrc
    if ($LASTEXITCODE -ne 0) {
        throw "Build failed for NexLink.Tests.exe"
    }
}

Write-Host "Build succeeded: $exeOut"
