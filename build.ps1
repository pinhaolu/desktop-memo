# Build script: compiles src\DesktopMemo.cs into DesktopMemo.exe using the
# .NET Framework 4.x compiler that ships with Windows (no extra install needed).
# Usage:  powershell -ExecutionPolicy Bypass -File build.ps1 [-Install]
#   -Install  also creates the desktop shortcut and the startup-folder shortcut, then launches the widget.
param([switch]$Install)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path $fw)) { $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$csc  = Join-Path $fw 'csc.exe'
$wpf  = Join-Path $fw 'WPF'
$ico  = Join-Path $root 'src\app.ico'
$out  = Join-Path $root 'DesktopMemo.exe'

# ---- icon (generated once) ----
if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    $sizes = 16, 24, 32, 48, 256
    $pngs = @()
    foreach ($s in $sizes) {
        $bmp = New-Object System.Drawing.Bitmap $s, $s
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = 'AntiAlias'
        $g.Clear([System.Drawing.Color]::Transparent)
        $k = $s / 256.0
        $bg = New-Object System.Drawing.Drawing2D.GraphicsPath
        $r = 56 * $k; $w = $s - 1
        $bg.AddArc(0, 0, $r, $r, 180, 90); $bg.AddArc($w - $r, 0, $r, $r, 270, 90)
        $bg.AddArc($w - $r, $w - $r, $r, $r, 0, 90); $bg.AddArc(0, $w - $r, $r, $r, 90, 90)
        $bg.CloseFigure()
        $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 45, 51, 82))), $bg)
        $white  = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
        $yellow = [System.Drawing.Color]::FromArgb(255, 255, 209, 102)
        $pw = [Math]::Max(1.2, 14 * $k)
        for ($i = 0; $i -lt 3; $i++) {
            $y = (62 + $i * 58) * $k
            $col = if ($i -eq 0) { $yellow } else { $white }
            $pen = New-Object System.Drawing.Pen $col, $pw
            $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
            $g.DrawRectangle($pen, [single](44 * $k), [single]$y, [single](40 * $k), [single](40 * $k))
            if ($i -eq 0) {
                $g.DrawLines($pen, [System.Drawing.PointF[]]@(
                    (New-Object System.Drawing.PointF ([single](52 * $k)), ([single]($y + 20 * $k))),
                    (New-Object System.Drawing.PointF ([single](62 * $k)), ([single]($y + 30 * $k))),
                    (New-Object System.Drawing.PointF ([single](78 * $k)), ([single]($y + 8 * $k)))))
            }
            $lp = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(230, 255, 255, 255)), $pw
            $lp.StartCap = 'Round'; $lp.EndCap = 'Round'
            $g.DrawLine($lp, [single](108 * $k), [single]($y + 20 * $k), [single](212 * $k), [single]($y + 20 * $k))
        }
        $g.Dispose()
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngs += , $ms.ToArray()
        $bmp.Dispose()
    }
    $fs = [System.IO.File]::Create($ico)
    $bw = New-Object System.IO.BinaryWriter $fs
    $bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]; $dim = if ($s -ge 256) { 0 } else { $s }
        $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([UInt16]1); $bw.Write([UInt16]32)
        $bw.Write([UInt32]$pngs[$i].Length); $bw.Write([UInt32]$offset)
        $offset += $pngs[$i].Length
    }
    foreach ($p in $pngs) { $bw.Write($p) }
    $bw.Close()
    Write-Host "Icon created: $ico"
}

# ---- stop a running copy so the exe can be overwritten ----
Get-Process DesktopMemo -ErrorAction SilentlyContinue | ForEach-Object {
    if ($_.Path -eq $out) { Stop-Process -Id $_.Id -Force; Start-Sleep -Milliseconds 500 }
}

# ---- compile ----
& $csc /nologo /target:winexe /optimize+ /codepage:65001 `
    "/out:$out" "/win32icon:$ico" `
    "/r:$wpf\PresentationFramework.dll" "/r:$wpf\PresentationCore.dll" "/r:$wpf\WindowsBase.dll" `
    /r:System.Xaml.dll /r:System.Runtime.Serialization.dll /r:System.Core.dll `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    (Join-Path $root 'src\DesktopMemo.cs')
if ($LASTEXITCODE -ne 0) { throw "Compile failed ($LASTEXITCODE)" }
Write-Host "Built: $out"

if ($Install) {
    Start-Process -FilePath $out -ArgumentList '--install' -WorkingDirectory $root
    Write-Host 'Shortcuts created and widget launched.'
}
