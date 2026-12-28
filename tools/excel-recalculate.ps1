<#
.SYNOPSIS
  Lets Microsoft Excel calculate workbooks anew and saves a copy of each with its results (Windows only, needs Excel).

.DESCRIPTION
  The reference for the engine of Raffica Sheets: "sheets-corpus calculate --in <file> --expect <copy>" compares the copy with what the engine
  calculates. Each file is opened read-only through Excel's COM automation with CorruptLoad = xlNormalLoad (Excel repairs nothing on its own)
  and without an update of links, calculated in full whatever it says about its results, and saved under its own name in another folder. The
  file itself is not changed. A file fails when Excel does not open, calculate or save it; the exit code is the number of files that failed (at
  most 100; 101 for bad arguments or an Excel that cannot be used). The output holds file names, never what a cell holds.

  A copy holds the name of the user of Excel in its properties: it stays under artifacts/ and never goes into the corpus.

  Excel runs hidden with macros off in an instance of the script's own for each file; the script refuses to run while another Excel is open.

.PARAMETER Files
  The files; a pattern such as testdata\sheets-corpus\generated-*\*.xlsx is resolved here. No two may have the same name.
.PARAMETER Out
  The folder for the copies. A copy that is there already is replaced.

.EXAMPLE
  pwsh tools/excel-recalculate.ps1 testdata/sheets-corpus/generated-formulas/generated-formulas.xlsx
#>
param(
    [Parameter(Position = 0, ValueFromRemainingArguments = $true)][string[]]$Files,
    [string]$Out = (Join-Path $PSScriptRoot '..' 'artifacts' 'sheets-corpus' 'recalculated')
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'excel-common.ps1')

$BadArguments = 101

function Stop-WithUsage { param([string]$Message) [Console]::Error.WriteLine("excel-recalculate: $Message"); exit $BadArguments }

$paths = [System.Collections.Generic.List[string]]::new()
foreach ($file in $Files) {
    $found = if (Test-Path -LiteralPath $file -PathType Leaf) { Resolve-Path -LiteralPath $file } else { Resolve-Path -Path $file -ErrorAction SilentlyContinue | Where-Object { Test-Path -LiteralPath $_.Path -PathType Leaf } }
    if (-not $found) { Stop-WithUsage "no such file: $file" }
    foreach ($f in $found) { $paths.Add($f.Path) }
}
if ($paths.Count -eq 0) { Stop-WithUsage 'give one or more workbooks' }
if (@($paths | ForEach-Object { Split-Path $_ -Leaf } | Group-Object | Where-Object Count -gt 1).Count -gt 0) { Stop-WithUsage 'two of the files have the same name' }

$folder = (New-Item -ItemType Directory -Path $Out -Force).FullName
if (@($paths | Where-Object { [IO.Path]::GetFullPath((Split-Path $_ -Parent)).TrimEnd('\') -eq $folder.TrimEnd('\') }).Count -gt 0) { Stop-WithUsage 'a copy would replace its own file' }

function Get-Problem {
    <# Calculates one file and saves the copy. Returns what went wrong, or nothing. #>
    param($App, [string]$Path)
    $target = Join-Path $folder (Split-Path $Path -Leaf)
    Remove-Item -LiteralPath $target -Force -ErrorAction SilentlyContinue
    $workbooks = $App.Workbooks
    $workbook = $null
    $step = 'open'
    try {
        # Named arguments through IDispatch: PowerShell cannot leave out the ones in the middle. CorruptLoad 0 is xlNormalLoad.
        $workbook = [System.__ComObject].InvokeMember('Open', [Reflection.BindingFlags]::InvokeMethod, $null, $workbooks,
            [object[]]@($Path, 0, $true, $true, $false, $false, 0),
            $null, $null, [string[]]@('Filename', 'UpdateLinks', 'ReadOnly', 'IgnoreReadOnlyRecommended', 'Notify', 'AddToMru', 'CorruptLoad'))
        $step = 'calculate'
        [void]$App.CalculateFull()
        if (-not (Wait-Calculated $App)) { return 'Excel did not finish calculating' }
        $step = 'save'
        [void]$workbook.SaveCopyAs($target)
    }
    catch {
        $inner = $_.Exception
        while ($inner.InnerException) { $inner = $inner.InnerException }
        return 'Excel did not {0} it (0x{1:X8})' -f $step, $inner.HResult
    }
    finally {
        if ($null -ne $workbook) { try { [void]$workbook.Close($false) } catch { }; Release-Com $workbook }
        Release-Com $workbooks
    }
    if (-not (Test-Path -LiteralPath $target -PathType Leaf)) { 'there is no copy' }
}

$failed = 0
foreach ($path in $paths) {
    # An Excel of its own for each file: Excel keeps the way it calculates (iteration, manual or not) of a file that is closed already for the next one.
    try { $instance = Start-ExcelInstance } catch { Stop-WithUsage $_.Exception.Message }
    try {
        if ($path -eq $paths[0]) { 'Excel {0}' -f (Get-ExcelVersionText $instance.App) }
        $problem = Get-Problem $instance.App $path
    }
    finally { Stop-ExcelInstance $instance }
    if ($problem) { $failed++ }
    '{0}: {1}' -f (Split-Path $path -Leaf), $(if ($problem) { "FAILED, $problem" } else { 'calculated' })
}
"files: $($paths.Count)"
"failed: $failed"
exit [Math]::Min($failed, 100)
