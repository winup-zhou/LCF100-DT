param(
    [Parameter(Mandatory = $true)][string]$Keys,
    [int]$WaitMs = 600,
    [int]$IntervalMs = 120
)

# Real keyboard input (keybd_event) for BVE native controls such as the
# one-handle master controller.  Plugin-level keys (K/B/E/R/O/I, [/]) also work
# through PostMessage (scripts\bve_keys.ps1), but BVE's built-in handle input
# reads the physical keyboard state and needs these real key events.
$ErrorActionPreference = 'Stop'
$p = Get-Process -Name BveTs -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { throw 'BVE is not running.' }

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class BveRealInput
{
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
}
'@

function Get-Vk([char]$ch)
{
    switch ($ch)
    {
        '[' { return 0xDB }
        ']' { return 0xDD }
        ',' { return 0xBC }
        '.' { return 0xBE }
        '/' { return 0xBF }
        ' ' { return 0x20 }
        '^' { return 0x26 }   # Up arrow (reverser forward in Compact preset)
        'v' { return 0x28 }   # Down arrow (reverser reverse)
        '<' { return 0x25 }
        '>' { return 0x27 }
        default { return [int][char]::ToUpper($ch) }
    }
}

$h = $p.MainWindowHandle
$taken = $false
for ($attempt = 0; $attempt -lt 6 -and -not $taken; $attempt++)
{
    [BveRealInput]::ShowWindow($h, 9) | Out-Null
    [BveRealInput]::SetWindowPos($h, [IntPtr](-1), 300, 150, 1914, 1050, 0x0040) | Out-Null
    $fg = [BveRealInput]::GetForegroundWindow()
    $fgPid = [uint32]0
    $fgThread = [BveRealInput]::GetWindowThreadProcessId($fg, [ref]$fgPid)
    $curThread = [BveRealInput]::GetCurrentThreadId()
    [BveRealInput]::AttachThreadInput($curThread, $fgThread, $true) | Out-Null
    [BveRealInput]::SetForegroundWindow($h) | Out-Null
    [BveRealInput]::AttachThreadInput($curThread, $fgThread, $false) | Out-Null
    [BveRealInput]::SetCursorPos(1100, 300) | Out-Null
    [BveRealInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [BveRealInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 300
    if ([BveRealInput]::GetForegroundWindow() -eq $h) { $taken = $true }
}
if (-not $taken) { throw 'BVE did not take the foreground.' }

foreach ($ch in $Keys.ToCharArray())
{
    $vk = [byte](Get-Vk $ch)
    $scan = [byte][BveRealInput]::MapVirtualKey([uint32]$vk, 0)
    [BveRealInput]::keybd_event($vk, $scan, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 70
    [BveRealInput]::keybd_event($vk, $scan, 2, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds $IntervalMs
}
Start-Sleep -Milliseconds $WaitMs
