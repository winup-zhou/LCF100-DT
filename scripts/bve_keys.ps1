param(
    [Parameter(Mandatory = $true)][string]$Keys,
    [int]$WaitMs = 800
)

$ErrorActionPreference = 'Stop'
$p = Get-Process -Name BveTs -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { throw 'BVE is not running.' }

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class BveKeyPost
{
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
'@

$h = $p.MainWindowHandle
foreach ($ch in $Keys.ToCharArray())
{
    $vk = switch ($ch)
    {
        '[' { 0xDB }
        ']' { 0xDD }
        default { [int][char]::ToUpper($ch) }
    }
    [BveKeyPost]::PostMessage($h, 0x0100, [IntPtr]$vk, [IntPtr]1) | Out-Null
    Start-Sleep -Milliseconds 70
    [BveKeyPost]::PostMessage($h, 0x0101, [IntPtr]$vk, [IntPtr]0xC0000001) | Out-Null
    Start-Sleep -Milliseconds 180
}
Start-Sleep -Milliseconds $WaitMs
