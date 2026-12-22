# The PC part of CHECKLIST.md: starts the Native AOT grid on the real display, drives it with real input (SetCursorPos,
# mouse_event, SendKeys) and takes pictures of its window only (BitBlt with CAPTUREBLT). Stops only the process it started.
# pwsh spikes/sheets/grid/look.ps1 -Exe artifacts/spikes/sheets-grid/win-x64/sheets-grid.exe -Data artifacts/spikes/sheets -Out artifacts/spikes/sheets-grid/look
param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $Data,
    [Parameter(Mandatory)] [string] $Out
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Look
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr o);
    public static System.Drawing.Bitmap Capture(int x, int y, int w, int h)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, h);
        IntPtr old = SelectObject(mem, bmp);
        BitBlt(mem, 0, 0, w, h, screen, x, y, 0x40CC0020);
        SelectObject(mem, old);
        var image = System.Drawing.Image.FromHbitmap(bmp);
        DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen);
        return image;
    }
}
'@ -ReferencedAssemblies System.Drawing.Common, System.Drawing.Primitives
New-Item -ItemType Directory -Force $Out | Out-Null
$script:proc = $null

function Start-Grid([string] $file, [string[]] $more) {
    $args = @($file, '--width', '1280', '--height', '820') + $more
    $script:proc = Start-Process -FilePath $Exe -ArgumentList $args -PassThru
    $deadline = (Get-Date).AddSeconds(60)
    while ($script:proc.MainWindowHandle -eq 0) {
        if ((Get-Date) -gt $deadline) { throw 'no window within 60 s' }
        Start-Sleep -Milliseconds 200; $script:proc.Refresh()
    }
    $h = $script:proc.MainWindowHandle
    [Look]::SetWindowPos($h, [IntPtr]::Zero, 40, 40, 0, 0, 0x0001 -bor 0x0004) | Out-Null   # NOSIZE, NOZORDER
    [Look]::SetForegroundWindow($h) | Out-Null
    Start-Sleep -Milliseconds 800
    Click-In 300 300
}

function Window-Rect { $r = New-Object Look+RECT; [Look]::GetWindowRect($script:proc.MainWindowHandle, [ref] $r) | Out-Null; $r }

function Click-In([int] $x, [int] $y) {
    $r = Window-Rect
    [Look]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    [Look]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero); [Look]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 300
}

function Snap([string] $name) {
    Start-Sleep -Milliseconds 400
    $r = Window-Rect
    $img = [Look]::Capture($r.Left, $r.Top, $r.Right - $r.Left, $r.Bottom - $r.Top)
    $img.Save((Join-Path $Out "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png); $img.Dispose()
    Write-Host "  $name.png"
}

function Keys([string] $k, [int] $times = 1) { for ($i = 0; $i -lt $times; $i++) { [System.Windows.Forms.SendKeys]::SendWait($k) }; Start-Sleep -Milliseconds 300 }

function Wheel([int] $notches, [bool] $shift = $false) {
    $r = Window-Rect
    [Look]::SetCursorPos($r.Left + 600, $r.Top + 400) | Out-Null
    if ($shift) { [Look]::mouse_event(0x01000, 0, 0, -120 * $notches, [UIntPtr]::Zero) }   # HWHEEL
    else { for ($i = 0; $i -lt $notches; $i++) { [Look]::mouse_event(0x0800, 0, 0, -120, [UIntPtr]::Zero); Start-Sleep -Milliseconds 30 } }
    Start-Sleep -Milliseconds 300
}

function Stop-Grid {
    if ($script:proc -and -not $script:proc.HasExited) {
        $script:proc.CloseMainWindow() | Out-Null
        if (-not $script:proc.WaitForExit(5000)) { Stop-Process -Id $script:proc.Id }
    }
}

try {
    $csv = Join-Path $Data 'firewall-1m.csv'
    $rules = Join-Path $Data 'rules.xlsx'
    foreach ($scale in '1', '1.25', '1.5') {
        Write-Host "rules.xlsx at scale $scale"
        Start-Grid $rules @('--scale', $scale)
        Snap "rules-$scale"
        Stop-Grid
    }
    Write-Host 'firewall-1m.csv'
    Start-Grid $csv @()
    Snap 'csv-1-top'
    Wheel 20; Snap 'csv-2-wheel-down'
    Keys '{RIGHT}' 12; Snap 'csv-3-right'
    Keys '^{HOME}'; Keys '{RIGHT}' 8; Snap 'csv-4-merges-right'
    Keys '^{HOME}'; Keys '^{END}'; Snap 'csv-5-ctrl-end'
    Keys '^{HOME}'; Snap 'csv-6-ctrl-home'
    # drag the vertical thumb halfway down, picture while the button is down
    $r = Window-Rect
    $w = $r.Right - $r.Left
    $thumbX = $r.Left + $w - 15; $topY = $r.Top + 61   # the thumb at the top of the track (Windows 11: 7 px invisible border, 31 px caption)
    [Look]::SetCursorPos($thumbX, $topY) | Out-Null
    [Look]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    for ($i = 1; $i -le 30; $i++) { [Look]::SetCursorPos($thumbX, $topY + $i * 12) | Out-Null; Start-Sleep -Milliseconds 30 }
    Snap 'csv-7-drag-held'
    [Look]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Keys '^{HOME}'
    Keys '^+s'; Start-Sleep -Milliseconds 800; Snap 'csv-8-sorted-address'
    Keys '^+r'; Keys '^+f'; Start-Sleep -Milliseconds 500; Snap 'csv-9-filtered'
    Keys '^+r'; Snap 'csv-10-reset'
    Stop-Grid
    foreach ($scale in '1.25', '1.5') {
        Write-Host "firewall-1m.csv at scale $scale"
        Start-Grid $csv @('--scale', $scale)
        Snap "csv-scale-$scale"
        Stop-Grid
    }
}
finally { Stop-Grid }
