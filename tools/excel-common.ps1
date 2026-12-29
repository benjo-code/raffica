# Shared helpers of the Excel scripts (dot-sourced; not run alone). Windows only, needs Microsoft Excel.
#
# House rules: Excel runs hidden with alerts and macros off in an instance of the script's own, which is quit in a finally and never killed.
# An Excel that is already running is the user's: the script refuses to start and leaves it alone.

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

namespace RafficaTools
{
    [ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IOleMessageFilter
    {
        [PreserveSig] int HandleInComingCall(int callType, IntPtr caller, int tickCount, IntPtr info);
        [PreserveSig] int RetryRejectedCall(IntPtr callee, int tickCount, int rejectType);
        [PreserveSig] int MessagePending(IntPtr callee, int tickCount, int pendingType);
    }

    /// <summary>Excel rejects a call while it is busy (RPC_E_CALL_REJECTED); this asks again after 100 ms, for up to two minutes.</summary>
    public sealed class ExcelCalls : IOleMessageFilter
    {
        private static readonly ExcelCalls s_filter = new ExcelCalls();

        [DllImport("ole32.dll")]
        private static extern int CoRegisterMessageFilter(IOleMessageFilter filter, out IOleMessageFilter previous);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        public static bool RetryWhenBusy()
        {
            IOleMessageFilter previous;
            return CoRegisterMessageFilter(s_filter, out previous) == 0;
        }

        public int HandleInComingCall(int callType, IntPtr caller, int tickCount, IntPtr info) { return 0; }

        public int RetryRejectedCall(IntPtr callee, int tickCount, int rejectType) { return tickCount < 120000 ? 100 : -1; }

        public int MessagePending(IntPtr callee, int tickCount, int pendingType) { return 2; }
    }
}
'@

function Release-Com {
    <# Lets go of an object of Excel for good, however often it was asked for: one that is left keeps the process alive after Quit. #>
    param($Object)
    if ($null -ne $Object -and [Runtime.InteropServices.Marshal]::IsComObject($Object)) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($Object) }
}

function Start-ExcelInstance {
    <# Starts a hidden Excel of its own and returns an object with .App (Excel.Application) and .Pid. It throws when an Excel is running. #>
    $before = @(Get-Process -Name EXCEL -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
    if ($before.Count -gt 0) { throw "Excel is already running (process $($before -join ', ')). It was left alone; close it and run the script again." }
    if (-not [RafficaTools.ExcelCalls]::RetryWhenBusy()) { Write-Warning 'A call that a busy Excel rejects is not repeated (the thread is not a single-threaded apartment).' }
    $app = New-Object -ComObject Excel.Application
    $procId = [uint32]0
    try { [void][RafficaTools.ExcelCalls]::GetWindowThreadProcessId([IntPtr]$app.Hwnd, [ref]$procId) } catch { }
    if ($procId -eq 0) {
        # It may be an Excel the user started a moment ago: let go of it without a change.
        Release-Com $app
        $Error.Clear()
        throw 'Could not tell which Excel process answered. Nothing was changed and Excel was not quit.'
    }
    try {
        $app.Visible = $false
        $app.DisplayAlerts = $false
        $app.ScreenUpdating = $false
        $app.EnableEvents = $false
        $app.AutomationSecurity = 3   # msoAutomationSecurityForceDisable: no macro of a file runs
    }
    catch {
        try { $app.Quit() } catch { }
        Release-Com $app
        throw
    }
    [pscustomobject]@{ App = $app; Pid = [int]$procId }
}

function Stop-ExcelInstance {
    <# Closes every workbook without saving, quits Excel, releases it and waits for the process to end. Never kills. #>
    param([Parameter(Mandatory)]$Instance)
    $app = $Instance.App
    try {
        $workbooks = $app.Workbooks
        try { while ($workbooks.Count -gt 0) { $workbook = $workbooks.Item(1); $workbook.Close($false); Release-Com $workbook } } catch { }
        Release-Com $workbooks
        try { $app.Quit() } catch { Write-Warning 'Excel did not take Quit.' }
    }
    finally {
        Release-Com $app
        $Error.Clear()   # error records hold COM objects as well
    }
    $process = Get-Process -Id $Instance.Pid -ErrorAction SilentlyContinue
    for ($i = 0; $process -and -not $process.HasExited -and $i -lt 60; $i++) {
        [GC]::Collect(); [GC]::WaitForPendingFinalizers()
        [void]$process.WaitForExit(1000)
    }
    if ($process -and -not $process.HasExited) { Write-Warning "The Excel of this script (process $($Instance.Pid)) still runs 60 s after Quit; it was not killed." }
}

function Get-ExcelVersionText {
    param($App)
    '{0} build {1}' -f $App.Version, $App.Build
}

function Get-ComProperty {
    <# Reads a property of an object of Excel and throws when Excel gives none. "$object.Name" is not enough where $null would be taken for an
       answer: PowerShell swallows the failure of a getter and gives $null. #>
    param([Parameter(Mandatory)]$Object, [Parameter(Mandatory)][string]$Name)
    $value = [System.__ComObject].InvokeMember($Name, [Reflection.BindingFlags]::GetProperty, $null, $Object.PSObject.BaseObject, $null)
    Write-Output -InputObject $value -NoEnumerate
}

function Set-CellValue {
    <# Range.Value2 through InvokeMember: the COM adapter of PowerShell keeps the type of the first value it assigned to a property, so a text
       after a number fails with a plain assignment. The value goes without PowerShell's wrapper, which Excel would take for a text. #>
    param($Range, $Value)
    [void][System.__ComObject].InvokeMember('Value2', [Reflection.BindingFlags]::SetProperty, $null, $Range, [object[]]@($Value.PSObject.BaseObject))
}

function Wait-Calculated {
    <# Waits until Excel has calculated everything; $false when it has not after the timeout. A workbook that iterates and has a circle stays "pending" for good,
       also after Calculate (asked 2026-12-29): one that has been so for ten seconds, without calculating in between, is as calculated as it gets. #>
    param($App, [int]$TimeoutSeconds = 600)
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $calculating, $pending = 1, 2
    $since = [Diagnostics.Stopwatch]::StartNew()
    while (($state = $App.CalculationState) -ne 0) {
        if ($state -eq $calculating) { $since.Restart() }
        if ($state -eq $pending -and $since.Elapsed.TotalSeconds -gt 10 -and $App.Iteration) { return $true }
        if ($watch.Elapsed.TotalSeconds -gt $TimeoutSeconds) { return $false }
        Start-Sleep -Milliseconds 100
    }
    $true
}
