param(
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [int]$X = 300,
    [int]$Y = 150,
    [int]$Width = 1914,
    [int]$Height = 1050
)

$ErrorActionPreference = 'Stop'
$p = Get-Process -Name BveTs -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { throw 'BVE is not running.' }

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class BveCaptureNative
{
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hgt, bool repaint);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@

[BveCaptureNative]::SetProcessDPIAware() | Out-Null
$h = $p.MainWindowHandle
[BveCaptureNative]::ShowWindow($h, 9) | Out-Null
[BveCaptureNative]::MoveWindow($h, $X, $Y, $Width, $Height, $true) | Out-Null
Start-Sleep -Milliseconds 1200

$r = New-Object BveCaptureNative+RECT
[BveCaptureNative]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.Right - $r.Left
$hgt = $r.Bottom - $r.Top

Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap $w, $hgt
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
$ok = [BveCaptureNative]::PrintWindow($h, $hdc, 2)
$g.ReleaseHdc($hdc)
$g.Dispose()
if (-not $ok) {
    $bmp.Dispose()
    throw 'PrintWindow failed.'
}
$dir = Split-Path -Parent $OutputPath
if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
$bmp.Save($OutputPath, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Host "Captured BVE window ${w}x${hgt} to $OutputPath"
