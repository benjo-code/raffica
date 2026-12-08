<#
.SYNOPSIS
  The live pass of Raffica Write on Windows (milestone 4.8): every scene of scenes.txt as a picture of the real, Native AOT app, driven by real key events.

.DESCRIPTION
  For every combination of theme, language and window size and for every scene of tools/live/scenes.txt the script starts the app with its own scratch settings
  folder (never the settings of the user and never a shared recovery folder), moves the window to the size, sends the keys of the scene (a bare Alt tap and the keys
  of the scene go to the app window, so leave the keyboard and the mouse alone while it runs), takes a picture and closes the app. A picture is the bounding box of the
  visible windows of the app's own process (the window, a flyout or a system dialog the app owns), taken with BitBlt and CAPTUREBLT (SRCCOPY with CAPTUREBLT); the desktop is never part of a picture (what lies in the bounding box outside the windows of the app, for example beside a popup that sticks out of the window, is painted grey). A scene that is a card gets a second picture "<name>-esc" after Esc: the card must be gone.
  The documents are scratch copies of the corpus files. Windows only. Run it with Windows PowerShell 5.1 (powershell.exe).

  The pictures go to <OutDir>/<theme>-<lang>-<width>x<height>/<scene>.png (git-ignored: artifacts/ is not committed) and the log to <OutDir>/live-pass.log.

.EXAMPLE
  powershell.exe -NoProfile -File tools/live/live-pass.ps1 -Exe artifacts/live-pass/publish-release/RafficaWrite.exe -DebugExe artifacts/live-pass/debug/RafficaWrite.exe -Themes light -Sizes 1280x860
#>
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string]$DebugExe = '',
    [string]$OutDir = 'artifacts/live-pass/windows',
    [string[]]$Langs = @('en', 'de'),
    [string[]]$Themes = @('light', 'dark'),
    [string[]]$Sizes = @('1280x860', '1024x600'),
    [string]$Only = '',
    [switch]$NoEsc
)

$ErrorActionPreference = 'Stop'
# With -File a comma list arrives as one string (-Themes light,dark): cut it here.
$Langs = @($Langs | ForEach-Object { $_ -split ',' } | Where-Object { $_ -ne '' })
$Themes = @($Themes | ForEach-Object { $_ -split ',' } | Where-Object { $_ -ne '' })
$Sizes = @($Sizes | ForEach-Object { $_ -split ',' } | Where-Object { $_ -ne '' })
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, System.IO.Compression, System.IO.Compression.FileSystem

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static class LiveWin
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hDc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hDc);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out RECT rect, int size);

    // A copy of a screen rectangle as a GDI bitmap: SRCCOPY with CAPTUREBLT (0x40CC0020), so layered windows and popups are in it. The caller deletes the bitmap.
    public static IntPtr Capture(int left, int top, int width, int height)
    {
        IntPtr screen = GetDC(IntPtr.Zero);
        IntPtr memory = CreateCompatibleDC(screen);
        IntPtr bitmap = CreateCompatibleBitmap(screen, width, height);
        IntPtr old = SelectObject(memory, bitmap);
        BitBlt(memory, 0, 0, width, height, screen, left, top, 0x40CC0020);
        SelectObject(memory, old);
        DeleteDC(memory);
        ReleaseDC(IntPtr.Zero, screen);
        return bitmap;
    }

    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);

    public static uint ProcessOf(IntPtr hWnd) { uint pid; GetWindowThreadProcessId(hWnd, out pid); return pid; }

    // The visible top-level windows of a process (a popup of Avalonia is a window of its own), as the frame the user sees (without the invisible resize border).
    public static List<RECT> VisibleWindows(uint pid)
    {
        var found = new List<RECT>();
        EnumWindows(delegate (IntPtr h, IntPtr l)
        {
            if (!IsWindowVisible(h)) { return true; }
            if (ProcessOf(h) != pid) { return true; }
            RECT r;
            if (DwmGetWindowAttribute(h, 9, out r, Marshal.SizeOf(typeof(RECT))) != 0) { return true; }
            if (r.Right - r.Left < 40 || r.Bottom - r.Top < 20) { return true; }
            found.Add(r);
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
'@

[void][LiveWin]::SetProcessDPIAware()

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$exePath = (Resolve-Path $Exe).Path
$debugPath = if ($DebugExe) { (Resolve-Path $DebugExe).Path } else { '' }
$outRoot = if ([System.IO.Path]::IsPathRooted($OutDir)) { $OutDir } else { Join-Path $repo $OutDir }
New-Item -ItemType Directory -Force -Path $outRoot | Out-Null
$logPath = Join-Path $outRoot 'live-pass.log'

function Write-Log([string]$text) {
    $line = (Get-Date).ToString('HH:mm:ss') + ' ' + $text
    Add-Content -Path $logPath -Value $line
    Write-Output $line
}

# ---- scenes -------------------------------------------------------------------------------------------------------------------------------------------------
function Read-Scenes {
    $list = @()
    foreach ($raw in Get-Content -Encoding UTF8 (Join-Path $PSScriptRoot 'scenes.txt')) {
        $line = $raw.Trim()
        if ($line -eq '' -or $line.StartsWith('#')) { continue }
        $parts = $line -split '\s\|\s'
        if ($parts.Count -ne 3) { throw "scenes.txt: not name | needs | steps: $line" }
        $list += [pscustomobject]@{ Name = $parts[0].Trim(); Needs = @($parts[1].Trim() -split ',' | ForEach-Object { $_.Trim() }); Steps = @($parts[2] -split ';' | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' }) }
    }
    return $list
}

function Pick([string]$text, [string]$lang) {
    if ($text.Contains('=')) {
        $sides = $text.Split('=')
        if ($lang -eq 'de') { return $sides[1].Trim() } else { return $sides[0].Trim() }
    }
    return $text
}

# ---- input --------------------------------------------------------------------------------------------------------------------------------------------------
function Escape-SendKeys([string]$text) {
    $sb = New-Object System.Text.StringBuilder
    foreach ($c in $text.ToCharArray()) {
        if ('+^%~(){}[]'.IndexOf($c) -ge 0) { [void]$sb.Append('{' + $c + '}') } else { [void]$sb.Append($c) }
    }
    return $sb.ToString()
}

function Tap-Alt {
    [LiveWin]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [LiveWin]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
}

function Send-KeySpec([string]$spec) {
    switch -Regex ($spec) {
        '^alt$' { Tap-Alt }
        '^Escape$' { [System.Windows.Forms.SendKeys]::SendWait('{ESC}') }
        '^Return$' { [System.Windows.Forms.SendKeys]::SendWait('{ENTER}') }
        '^Tab$' { [System.Windows.Forms.SendKeys]::SendWait('{TAB}') }
        '^F6$' { [System.Windows.Forms.SendKeys]::SendWait('{F6}') }
        '^Down$' { [System.Windows.Forms.SendKeys]::SendWait('{DOWN}') }
        '^mod\+(.)$' { [System.Windows.Forms.SendKeys]::SendWait('^' + $Matches[1]) }
        '^(.)$' { [System.Windows.Forms.SendKeys]::SendWait((Escape-SendKeys $Matches[1])) }
        default { throw "unknown key spec '$spec'" }
    }
}

# The keys go to the foreground window: before every group of keys make sure it is a window of the app (a stray key would land in another program).
function Ensure-Foreground($process) {
    for ($i = 0; $i -lt 10; $i++) {
        $foreground = [LiveWin]::GetForegroundWindow()
        if ([LiveWin]::ProcessOf($foreground) -eq [uint32]$process.Id) { return $true }
        # The Alt key lets a process take the foreground (the documented work-around of SetForegroundWindow).
        [LiveWin]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
        [void][LiveWin]::SetForegroundWindow($process.MainWindowHandle)
        [LiveWin]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 250
    }
    return $false
}

# ---- pictures -----------------------------------------------------------------------------------------------------------------------------------------------
function Save-Shot($process, [string]$path) {
    $rects = [LiveWin]::VisibleWindows([uint32]$process.Id)
    if ($rects.Count -eq 0) { return $false }
    $left = ($rects | ForEach-Object { $_.Left } | Measure-Object -Minimum).Minimum
    $top = ($rects | ForEach-Object { $_.Top } | Measure-Object -Minimum).Minimum
    $right = ($rects | ForEach-Object { $_.Right } | Measure-Object -Maximum).Maximum
    $bottom = ($rects | ForEach-Object { $_.Bottom } | Measure-Object -Maximum).Maximum
    $left = [int]$left; $top = [int]$top
    $width = [int]($right - $left)
    $height = [int]($bottom - $top)
    $handle = [LiveWin]::Capture($left, $top, $width, $height)
    try {
        $bitmap = [System.Drawing.Image]::FromHbitmap($handle)
        try {
            # The rectangle around the windows can hold desktop that belongs to nobody here (a popup that sticks out of the window): everything outside the windows of the app is painted grey.
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            $outside = New-Object System.Drawing.Region((New-Object System.Drawing.Rectangle(0, 0, $width, $height)))
            foreach ($r in $rects) { $outside.Exclude((New-Object System.Drawing.Rectangle(($r.Left - $left), ($r.Top - $top), ($r.Right - $r.Left), ($r.Bottom - $r.Top)))) }
            $graphics.FillRegion((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 128, 128, 128))), $outside)
            $graphics.Dispose()
            $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
        }
        finally { $bitmap.Dispose() }
    }
    finally {
        [void][LiveWin]::DeleteObject($handle)
    }
    return $true
}

# ---- documents ----------------------------------------------------------------------------------------------------------------------------------------------
function New-UnsafePackage([string]$path) {
    # A package with an entry name that climbs out of the folder: the app refuses it as not safe.
    $zip = [System.IO.Compression.ZipFile]::Open($path, 'Create')
    foreach ($name in @('[Content_Types].xml', '../escape.xml')) {
        $entry = $zip.CreateEntry($name)
        $writer = New-Object System.IO.StreamWriter($entry.Open())
        $writer.Write('<x/>')
        $writer.Dispose()
    }
    $zip.Dispose()
}

function New-RecoveryCopy([string]$settingsFolder, [string]$source) {
    $folder = Join-Path $settingsFolder 'recovery'
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    $id = '0123456789abcdef0123456789abcdef'
    Copy-Item $source (Join-Path $folder ($id + '.docx'))
    $bytes = (Get-Item (Join-Path $folder ($id + '.docx'))).Length
    $written = (Get-Date).ToUniversalTime().AddMinutes(-3).ToString('o')
    $started = (Get-Date).ToUniversalTime().AddHours(-1).ToString('o')
    # The owner is a process id that no longer exists: the copy is not a live process's and is offered.
    $json = '{"Id":"' + $id + '","Title":"Quarterly report.docx","OriginalPath":null,"Written":"' + $written + '","Bytes":' + $bytes + ',"OwnerProcessId":999999,"OwnerStarted":"' + $started + '"}'
    [System.IO.File]::WriteAllText((Join-Path $folder ($id + '.json')), $json, (New-Object System.Text.UTF8Encoding($false)))
}

function Corpus([string]$id) {
    $dir = Join-Path $repo ('testdata\write-corpus\' + $id)
    return (Get-ChildItem -Path $dir -Filter '*.docx' | Select-Object -First 1).FullName
}

# ---- one run ------------------------------------------------------------------------------------------------------------------------------------------------
function Invoke-Scene($scene, [string]$theme, [string]$lang, [string]$size) {
    $needs = $scene.Needs
    $isCrash = $needs -contains 'crash'
    if ($isCrash -and -not $debugPath) { Write-Log "skip $($scene.Name): needs -DebugExe"; return }
    $width, $height = $size.Split('x') | ForEach-Object { [int]$_ }

    $run = Join-Path ([System.IO.Path]::GetTempPath()) ('raffica-live-' + [Guid]::NewGuid().ToString('N'))
    $settingsFolder = Join-Path $run 's'
    New-Item -ItemType Directory -Force -Path $settingsFolder | Out-Null
    # A fresh folder would offer to become the default app (a card over the scene) and look for an update on the network: both are off in a scene.
    Set-Content -Path (Join-Path $settingsFolder 'write-settings.json') -Value '{"DefaultAppPrompt":"Never","UpdateCheck":false}' -Encoding utf8NoBOM
    $picDir = Join-Path $outRoot ("$theme-$lang-$size")
    New-Item -ItemType Directory -Force -Path $picDir | Out-Null
    $process = $null
    try {
        $arguments = @('--settings-file', (Join-Path $settingsFolder 'settings.json'), '--lang', $lang, '--theme', $theme)
        if ($isCrash) { $arguments += '--simulate-crash' }
        $docNeed = $needs | Where-Object { $_ -like 'doc:*' } | Select-Object -First 1
        if ($docNeed) {
            $kind = $docNeed.Substring(4)
            $target = Join-Path $run 'document.docx'
            switch ($kind) {
                'thesis' { Copy-Item (Corpus 'thesis') $target }
                'revisions' { Copy-Item (Corpus 'generated-revisions') $target }
                'comments' { Copy-Item (Corpus 'poi-comment') $target }
                'rtl' { Copy-Item (Corpus 'generated-rtl') $target }
                'unsafe' { New-UnsafePackage $target }
                default { throw "unknown document need $docNeed" }
            }
            $arguments += $target
        }
        if ($needs -contains 'recovery') { New-RecoveryCopy $settingsFolder (Corpus 'poi-60316') }

        $quoted = $arguments | ForEach-Object { '"' + $_ + '"' }
        $program = if ($isCrash) { $debugPath } else { $exePath }
        $process = Start-Process -FilePath $program -ArgumentList $quoted -PassThru
        $deadline = (Get-Date).AddSeconds(40)
        while ($process.MainWindowHandle -eq [IntPtr]::Zero -and -not $process.HasExited -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 150; $process.Refresh() }
        if ($process.HasExited) { Write-Log "FAIL $($scene.Name) ${theme}-${lang}-${size}: the app exited at start (code $($process.ExitCode))"; return }
        if ($process.MainWindowHandle -eq [IntPtr]::Zero) { Write-Log "FAIL $($scene.Name) ${theme}-${lang}-${size}: no window"; return }

        # The size is in device-independent pixels: on a screen with a scale above 100 percent the window is larger in pixels.
        $dpi = [LiveWin]::GetDpiForWindow($process.MainWindowHandle)
        $scale = if ($dpi -gt 0) { $dpi / 96.0 } else { 1.0 }
        [void][LiveWin]::SetWindowPos($process.MainWindowHandle, [IntPtr]::Zero, 40, 30, [int]($width * $scale), [int]($height * $scale), 0x0040)
        Start-Sleep -Milliseconds $(if ($isCrash) { 6000 } elseif ($docNeed) { 2800 } else { 1800 })
        if (-not (Ensure-Foreground $process)) { Write-Log "FAIL $($scene.Name) ${theme}-${lang}-${size}: the app never got the foreground"; return }

        foreach ($step in $scene.Steps) {
            $verb, $argument = $step -split '\s+', 2
            switch ($verb) {
                'wait' { Start-Sleep -Milliseconds ([int]$argument) }
                'key' { if (-not (Ensure-Foreground $process)) { throw 'lost the foreground' }; Send-KeySpec $argument; Start-Sleep -Milliseconds 500 }
                'type' { if (-not (Ensure-Foreground $process)) { throw 'lost the foreground' }; [System.Windows.Forms.SendKeys]::SendWait((Escape-SendKeys (Pick $argument $lang))); Start-Sleep -Milliseconds 400 }
                { $_ -in 'search', 'searchtype' } {
                    if (-not (Ensure-Foreground $process)) { throw 'lost the foreground' }
                    $text = Pick $argument $lang
                    $down = 0
                    if ($text -match '^(.*?)\s*#(\d+)$') { $text = $Matches[1]; $down = [int]$Matches[2] }
                    [System.Windows.Forms.SendKeys]::SendWait('%q')
                    Start-Sleep -Milliseconds 500
                    [System.Windows.Forms.SendKeys]::SendWait((Escape-SendKeys $text))
                    Start-Sleep -Milliseconds 600
                    if ($verb -eq 'search') {
                        for ($i = 0; $i -lt $down; $i++) { [System.Windows.Forms.SendKeys]::SendWait('{DOWN}'); Start-Sleep -Milliseconds 150 }
                        [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
                        Start-Sleep -Milliseconds 1100
                    }
                }
                'shot' { [void](Save-Shot $process (Join-Path $picDir ($scene.Name + '-' + $argument + '.png'))) }
                default { throw "unknown step '$step'" }
            }
        }

        Start-Sleep -Milliseconds 500
        if ($process.HasExited) { Write-Log "FAIL $($scene.Name) ${theme}-${lang}-${size}: the app exited during the scene (code $($process.ExitCode))"; return }
        $ok = Save-Shot $process (Join-Path $picDir ($scene.Name + '.png'))
        Write-Log ("shot $($scene.Name) ${theme}-${lang}-${size}: " + $(if ($ok) { 'ok' } else { 'NO WINDOW' }))

        if ($needs -contains 'card' -and -not $NoEsc) {
            if (Ensure-Foreground $process) {
                [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
                Start-Sleep -Milliseconds 900
                if (-not $process.HasExited) {
                    $null = Save-Shot $process (Join-Path $picDir ($scene.Name + '-esc.png'))
                    Write-Log "shot $($scene.Name)-esc ${theme}-${lang}-${size}"
                }
            }
        }
    }
    catch {
        Write-Log "FAIL $($scene.Name) ${theme}-${lang}-${size}: $($_.Exception.Message)"
    }
    finally {
        if ($process -ne $null -and -not $process.HasExited) {
            $null = $process.CloseMainWindow()
            if (-not $process.WaitForExit(4000)) {
                # An unsaved question or a crash card keeps it open; it is our own process on a scratch copy, so end it.
                Stop-Process -Id $process.Id -Force
                $null = $process.WaitForExit(4000)
            }
        }
        Start-Sleep -Milliseconds 300
        Remove-Item -Recurse -Force $run -ErrorAction SilentlyContinue
    }
}

$scenes = Read-Scenes
if ($Only) { $scenes = $scenes | Where-Object { $_.Name -match $Only } }
Write-Log "live pass: $($scenes.Count) scenes, themes $($Themes -join ','), languages $($Langs -join ','), sizes $($Sizes -join ',')"
foreach ($theme in $Themes) {
    foreach ($lang in $Langs) {
        foreach ($size in $Sizes) {
            foreach ($scene in $scenes) {
                Invoke-Scene $scene $theme $lang $size
            }
        }
    }
}
Write-Log 'live pass done'
