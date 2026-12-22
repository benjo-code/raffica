# Shared helpers of the Excel spike scripts (dot-sourced; not run alone). Windows only, needs Microsoft Excel.
#
# House rules (as tools/word-open-check.ps1): Excel runs hidden with alerts off, every instance is quit in a finally, COM objects are
# released, and a process is never killed. An Excel the owner has open is left alone: a script starts its own instance and refuses to
# go on when the instance it got is one that already ran.

Add-Type -Namespace SheetsSpike -Name Win -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern uint GetWindowThreadProcessId(System.IntPtr hWnd, out uint processId);
'@

function Get-ExcelProcessIds { @(Get-Process -Name EXCEL -ErrorAction SilentlyContinue | ForEach-Object { $_.Id }) }

function Start-ExcelInstance {
    <# Starts a hidden Excel of its own. Returns an object with .App (Excel.Application) and .Pid.
       The check "is this a new process?" runs FIRST and reads only Hwnd. When COM handed out an Excel that was already running
       (the owner's), nothing of it is changed: no Visible, no DisplayAlerts, no Quit. The COM reference is released and the call throws. #>
    $before = Get-ExcelProcessIds
    $app = New-Object -ComObject Excel.Application
    $procId = [uint32]0
    try {
        [void][SheetsSpike.Win]::GetWindowThreadProcessId([IntPtr]$app.Hwnd, [ref]$procId)
    }
    catch {
        # The process could not be identified: do not touch the instance (it may be the owner's); let go of it and refuse.
        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($app)
        $Error.Clear()
        throw 'Could not tell which Excel process COM returned; nothing was changed and Excel was not quit.'
    }
    if ($before -contains [int]$procId) {
        # An Excel that was running before this script: refuse, and leave it exactly as it was (no property set, no Quit).
        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($app)
        $Error.Clear()
        throw "COM handed out an Excel that was already running (process $procId). It was left untouched. Close it or run the script when no Excel is open."
    }
    # A process that did not exist a moment ago is ours: now it may be hidden and quieted.
    try {
        $app.Visible = $false
        $app.DisplayAlerts = $false
        $app.ScreenUpdating = $false
        $app.EnableEvents = $false
        $app.AskToUpdateLinks = $false
    }
    catch {
        # Ours (new process): quit it, release it, never kill it.
        try { $app.Quit() } catch { }
        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($app)
        throw
    }
    [pscustomobject]@{ App = $app; Pid = [int]$procId }
}

function Stop-ExcelInstance {
    <# Closes every workbook without saving, quits Excel, releases the COM object and waits for the process to end. Never kills. #>
    param([Parameter(Mandatory)]$Instance)
    $app = $Instance.App
    try {
        try { $app.DisplayAlerts = $false } catch { }
        try { while ($app.Workbooks.Count -gt 0) { $app.Workbooks.Item(1).Close($false) } } catch { }
        try { $app.Quit() } catch { }
    }
    finally {
        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($app)
        $Error.Clear()   # error records hold COM objects, which would keep Excel alive
        [GC]::Collect(); [GC]::WaitForPendingFinalizers(); [GC]::Collect()
    }
    $p = Get-Process -Id $Instance.Pid -ErrorAction SilentlyContinue
    if ($p) {
        if (-not $p.WaitForExit(60000)) { Write-Warning "Excel process $($Instance.Pid) is still running 60 s after Quit; it was not killed." }
    }
}

function Set-CellValue {
    <# Range.Value2 = value through InvokeMember: PowerShell's COM adapter caches the type of the first value it assigned to a property
       (an int, then a string fails with "Unable to cast String to Int32"), so a script that assigns values of different types uses this. #>
    param($Range, $Value)
    [void][System.__ComObject].InvokeMember('Value2', [Reflection.BindingFlags]::SetProperty, $null, $Range, @($Value))
}

function Open-CsvExplicit {
    <# Workbooks.Open(path, ReadOnly, Format) with the separator named and the number rules chosen: Format 2 = comma with Local = false (US
       number rules, the decimal point), Format 4 = semicolon with Local = true (the system's rules: this PC is German, the decimal comma).
       The encoding is still Excel's guess (the Origin argument of Open takes no code page). Called through InvokeMember because PowerShell
       cannot skip the optional arguments in the middle. #>
    param($App, [string]$Path, [ValidateSet(2, 4)][int]$Format)
    $m = [Type]::Missing
    $local = $Format -eq 4
    $arguments = @($Path, 0, $true, $Format, $m, $m, $m, $m, $m, $m, $m, $m, $m, $local)   # ... Origin, Delimiter, Editable, Notify, Converter, AddToMru, Local
    [System.__ComObject].InvokeMember('Open', [Reflection.BindingFlags]::InvokeMethod, $null, $App.Workbooks, $arguments)
}

function Release-Com {
    param($Object)
    if ($null -ne $Object -and [Runtime.InteropServices.Marshal]::IsComObject($Object)) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($Object) }
}

function Get-MachineLabel { 'Windows Intel Core i5-9500T' }

function Get-OsLabel {
    $v = Get-CimInstance Win32_OperatingSystem
    '{0} {1}' -f $v.Caption.Trim(), $v.Version
}

function Get-ShortCommit {
    param([string]$Commit)
    if ($Commit) { return $Commit }
    $c = (& git -C $PSScriptRoot rev-parse --short HEAD 2>$null)
    if ($LASTEXITCODE -ne 0 -or -not $c) { return 'unknown' }
    $c.Trim()
}

function Get-ExcelVersionText {
    <# "16.0 build 20625" from a running instance. #>
    param($App)
    '{0} build {1}' -f $App.Version, $App.Build
}

function Get-Stats {
    param([double[]]$Values)
    $s = $Values | Sort-Object
    $n = $s.Count
    $median = if ($n % 2 -eq 1) { $s[($n - 1) / 2] } else { ($s[$n / 2 - 1] + $s[$n / 2]) / 2 }
    [pscustomobject]@{ Median = $median; Min = $s[0]; Max = $s[$n - 1] }
}

function Format-ResultRow {
    <# One line of a result CSV: date,machine,os,engine,metric,median,min,max,unit,commit. Metrics hold no comma or quote. #>
    param([string]$Date, [string]$Machine, [string]$Os, [string]$Metric, [double]$Median, [double]$Min, [double]$Max, [string]$Unit, [string]$Commit)
    $inv = [Globalization.CultureInfo]::InvariantCulture
    '{0},{1},{2},excel,{3},{4},{5},{6},{7},{8}' -f $Date, $Machine, $Os, $Metric,
        $Median.ToString('0.###', $inv), $Min.ToString('0.###', $inv), $Max.ToString('0.###', $inv), $Unit, $Commit
}

$script:ResultHeader = 'date,machine,os,engine,metric,median,min,max,unit,commit'

function Write-LfFile {
    <# Writes text with LF line ends and no BOM. #>
    param([string]$Path, [string[]]$Lines, [switch]$Append)
    $text = ($Lines -join "`n") + "`n"
    if ($Append) { [IO.File]::AppendAllText($Path, $text, [Text.UTF8Encoding]::new($false)) }
    else { [IO.File]::WriteAllText($Path, $text, [Text.UTF8Encoding]::new($false)) }
}
