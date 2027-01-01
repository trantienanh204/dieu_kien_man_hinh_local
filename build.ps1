param([switch]$Rollback)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}

$binDir = Join-Path $root "bin"
New-Item -ItemType Directory -Force -Path $binDir | Out-Null

$target = Join-Path $binDir "NexLink.exe"
$previous = Join-Path $binDir "NexLink.previous"
function Assert-NexLinkStopped {
    if (Get-Process -Name NexLink -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $target }) {
        throw "NexLink is running. Choose Settings > Exit NexLink first."
    }
}
Assert-NexLinkStopped
if ($Rollback) {
    if (!(Test-Path -LiteralPath $previous -PathType Leaf)) { throw "No previous build available." }
    [IO.File]::Replace($previous, $target, "$target.replaced")
    Write-Host "Restored $target"
    return
}

$icoPath = Join-Path $binDir "nexlink.ico"
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap(64, 64)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$bgRect = New-Object System.Drawing.Rectangle(2, 2, 60, 60)
$grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush($bgRect, [System.Drawing.Color]::FromArgb(0, 229, 255), [System.Drawing.Color]::FromArgb(139, 92, 246), 45)
$g.FillEllipse($grad, $bgRect)
$pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(6, 10, 19), 4)
$g.DrawRectangle($pen, 15, 18, 22, 28)
$g.DrawLine($pen, 37, 28, 49, 28)
$g.DrawLine($pen, 43, 22, 49, 28)
$g.DrawLine($pen, 43, 34, 49, 28)
$pen.Dispose(); $grad.Dispose(); $g.Dispose()
$ms = New-Object System.IO.MemoryStream
$bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
$pngBytes = $ms.ToArray()
$ms.Dispose()

$fs = [System.IO.File]::Open($icoPath, [System.IO.FileMode]::Create)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]1)
$bw.Write([Byte]64); $bw.Write([Byte]64); $bw.Write([Byte]0); $bw.Write([Byte]0)
$bw.Write([UInt16]1); $bw.Write([UInt16]32)
$bw.Write([UInt32]$pngBytes.Length); $bw.Write([UInt32]22)
$bw.Write($pngBytes)
$bw.Close(); $fs.Close()

$webRoot = Join-Path $root "web"
$resArgs = @()
if (Test-Path $webRoot) {
    $webFiles = Get-ChildItem -Path $webRoot -File -Recurse
    foreach ($wf in $webFiles) {
        $rel = $wf.FullName.Substring($webRoot.Length + 1).Replace("\", ".").Replace("/", ".")
        $resArgs += ("/resource:" + $wf.FullName + ",web." + $rel)
    }
}

$srcFiles = Get-ChildItem -Path (Join-Path $root "src") -Filter "*.cs" -Recurse | ForEach-Object { $_.FullName }
$stage = Join-Path $binDir "staged"
New-Item -ItemType Directory -Force -Path $stage | Out-Null
$exeOut = Join-Path $stage "NexLink.exe"

Write-Host "Building standalone Windows App: NexLink.exe..."
& $csc /nologo /target:winexe /optimize+ /win32icon:$icoPath /out:$exeOut `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    /reference:System.Web.Extensions.dll `
    /reference:System.IO.Compression.dll `
    /reference:System.IO.Compression.FileSystem.dll `
    /reference:System.Security.dll `
    $resArgs $srcFiles

if ($LASTEXITCODE -ne 0) {
    throw "Build failed for NexLink.exe"
}

$webDest = Join-Path $binDir "web"
if (Test-Path $webRoot) {
    New-Item -ItemType Directory -Force -Path $webDest | Out-Null
    Copy-Item -Path (Join-Path $webRoot "*") -Destination $webDest -Recurse -Force
}

$testSrc = Join-Path $root "tests\NexLink.Tests.cs"
if (Test-Path $testSrc) {
    $libSrc = $srcFiles | Where-Object { $_ -notmatch "Program\.cs$" }
    $testExe = Join-Path $binDir "NexLink.Tests.exe"
    $testSrc = Get-ChildItem -Path (Join-Path $root "tests") -Filter "*.cs" -File | ForEach-Object { $_.FullName }
    Write-Host "Building NexLink.Tests.exe..."
    & $csc /nologo /target:exe /optimize+ /out:$testExe `
        /reference:System.dll `
        /reference:System.Core.dll `
        /reference:System.Drawing.dll `
        /reference:System.Windows.Forms.dll `
        /reference:System.Web.Extensions.dll `
        /reference:System.IO.Compression.dll `
        /reference:System.IO.Compression.FileSystem.dll `
        /reference:System.Security.dll `
        $resArgs $libSrc $testSrc
    if ($LASTEXITCODE -ne 0) {
        throw "Build failed for NexLink.Tests.exe"
    }
}

Assert-NexLinkStopped
if (Test-Path -LiteralPath $target) {
    [IO.File]::Replace($exeOut, $target, $previous)
} else {
    [IO.File]::Move($exeOut, $target)
}
Write-Host "Build succeeded: $target"
