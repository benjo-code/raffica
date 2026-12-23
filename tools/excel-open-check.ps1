<#
.SYNOPSIS
  Opens workbooks in Microsoft Excel and says for each whether Excel accepted it without repair (Windows only, needs Excel).

.DESCRIPTION
  The check for "Excel opens a file Raffica Sheets saved, with no repair prompt" without clicking. Each file is copied to a temporary folder
  and opened read-only through Excel's COM automation with CorruptLoad = xlNormalLoad, so Excel repairs nothing on its own. A file fails when
  the open throws, when the workbook says it was repaired (its name or its window title), when Excel wrote a repair log during the open, when
  an expected value is not there or when it differs from its baseline. The exit code is the number of files that failed (at most 100; 101 for
  bad arguments or an Excel that cannot be used). The output holds file names, sheet numbers and cells, never what a cell holds.

  Excel runs hidden with macros off in an instance of the script's own; the script refuses to run while another Excel is open.

.PARAMETER Files
  The files; a pattern such as saved\*.xls? is resolved here.
.PARAMETER Expect
  Values that every one of the files must hold once Excel has calculated: Sheet!Cell=value, compared with Value2. A value is a number with a
  decimal point, TRUE or FALSE, an error such as #N/A, or a text. Several are given one after the other, with or without a comma; without
  one a value may hold a space.
.PARAMETER Baseline
  A folder with a file of the same name for each file: every sheet must have the used range, the formulas and the values Excel finds there.

.EXAMPLE
  pwsh tools/excel-open-check.ps1 saved.xlsx -Expect 'Data!D2=100' 'Summary!B8=Total: 868'
.EXAMPLE
  pwsh tools/excel-open-check.ps1 kept/rewritten/*.xls? -Baseline kept/plain
#>
param(
    [Parameter(Position = 0, ValueFromRemainingArguments = $true)][string[]]$Files,
    [string[]]$Expect = @(),
    [string]$Baseline
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'excel-common.ps1')

$BadArguments = 101
$expectForm = '^(?<sheet>[^\\/:*?\[\]!=]+)!(?<cell>\$?[A-Za-z]{1,3}\$?[0-9]{1,7})=(?<value>.*)$'
$errorNames = @{ '#NULL!' = 2000; '#DIV/0!' = 2007; '#VALUE!' = 2015; '#REF!' = 2023; '#NAME?' = 2029; '#NUM!' = 2036; '#N/A' = 2042; '#SPILL!' = 2045; '#CALC!' = 2050 }

function Stop-WithUsage { param([string]$Message) [Console]::Error.WriteLine("excel-open-check: $Message"); exit $BadArguments }

# The list after -Expect: in "pwsh file.ps1 ... -Expect 'a' 'b'" only the first is bound to it, and "'a','b'" arrives as one text with its quotes.
function Split-List { param([string]$Text) if ($Text.StartsWith("'")) { $Text.Trim("'", ',') -split "','" } else { $Text } }

$paths = [System.Collections.Generic.List[string]]::new()
$wanted = [System.Collections.Generic.List[string]]::new()
foreach ($e in $Expect) { foreach ($part in Split-List $e) { $wanted.Add($part) } }
foreach ($file in $Files) {
    if (Test-Path -LiteralPath $file -PathType Leaf) { $paths.Add((Resolve-Path -LiteralPath $file).Path); continue }
    $parts = @(Split-List $file)
    if ($parts[0] -match $expectForm) { foreach ($part in $parts) { $wanted.Add($part) }; continue }
    $found = @(Resolve-Path -Path $file -ErrorAction SilentlyContinue | Where-Object { Test-Path -LiteralPath $_.Path -PathType Leaf })
    if ($found.Count -eq 0) { Stop-WithUsage "no such file: $file" }
    foreach ($f in $found) { $paths.Add($f.Path) }
}
if ($paths.Count -eq 0) { Stop-WithUsage 'give one or more workbooks' }

$expectations = foreach ($text in $wanted) {
    if ($text -notmatch $expectForm) { Stop-WithUsage 'an expectation has the form Sheet!Cell=value' }
    [pscustomobject]@{ Sheet = $Matches.sheet; Cell = $Matches.cell; Value = $Matches.value }
}
if ($Baseline -and -not (Test-Path -LiteralPath $Baseline -PathType Container)) { Stop-WithUsage 'the baseline is no folder' }

$tempRoot = [IO.Path]::GetTempPath()
$work = Join-Path $tempRoot ('excel-open-check-' + [guid]::NewGuid().ToString('N'))

function Get-RepairLogs { @(Get-ChildItem -LiteralPath $tempRoot -Filter 'error*.xml' -File -ErrorAction SilentlyContinue | ForEach-Object { '{0}|{1}' -f $_.FullName, $_.LastWriteTimeUtc.Ticks }) }

function Open-Copy {
    <# Opens a copy of a file. Returns the workbook and what is wrong with it ($null when nothing is). #>
    param($App, [string]$Path)
    $copy = Join-Path $work ([guid]::NewGuid().ToString('N') + [IO.Path]::GetExtension($Path))
    Copy-Item -LiteralPath $Path -Destination $copy
    $logs = Get-RepairLogs
    $workbooks = $App.Workbooks
    try {
        # Named arguments through IDispatch: PowerShell cannot leave out the ones in the middle. CorruptLoad 0 is xlNormalLoad.
        $workbook = [System.__ComObject].InvokeMember('Open', [Reflection.BindingFlags]::InvokeMethod, $null, $workbooks,
            [object[]]@($copy, 0, $true, $true, $false, $false, 0),
            $null, $null, [string[]]@('Filename', 'UpdateLinks', 'ReadOnly', 'IgnoreReadOnlyRecommended', 'Notify', 'AddToMru', 'CorruptLoad'))
    }
    catch {
        $inner = $_.Exception
        while ($inner.InnerException) { $inner = $inner.InnerException }
        return [pscustomobject]@{ Workbook = $null; Problem = 'Excel did not open it (0x{0:X8})' -f $inner.HResult }
    }
    finally { Release-Com $workbooks }

    $windows = $null; $window = $null
    try {
        $windows = Get-ComProperty $workbook 'Windows'
        $window = $windows.Item(1)
        $title = '{0} {1}' -f (Get-ComProperty $workbook 'Name'), (Get-ComProperty $window 'Caption')
    }
    catch { Close-Workbook $workbook; throw }
    finally { Release-Com $window; Release-Com $windows }
    $repaired = $title -match 'Repaired|Repariert' -or @(Get-RepairLogs | Where-Object { $logs -notcontains $_ }).Count -gt 0
    [pscustomobject]@{ Workbook = $workbook; Problem = $(if ($repaired) { 'Excel repaired it' }) }
}

function Close-Workbook { param($Workbook) if ($null -ne $Workbook) { try { $Workbook.Close($false) } catch { }; Release-Com $Workbook } }

function Test-Value {
    param($Actual, [string]$Expected)
    $number = 0.0
    if ($errorNames.ContainsKey($Expected)) { return $Actual -is [int] -and $Actual -eq (-2146828288 + $errorNames[$Expected]) }
    if ($Expected -ceq 'TRUE' -or $Expected -ceq 'FALSE') { return $Actual -is [bool] -and $Actual -eq ($Expected -ceq 'TRUE') }
    if ([double]::TryParse($Expected, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$number)) {
        return $Actual -is [double] -and [Math]::Abs($Actual - $number) -le 1e-9 * [Math]::Max(1, [Math]::Abs($number))
    }
    $Actual -is [string] -and $Actual -ceq $Expected
}

function Get-MissingValue {
    <# The first expectation the workbook does not meet, or $null. #>
    param($Workbook)
    foreach ($e in $expectations) {
        $sheets = $Workbook.Worksheets; $sheet = $null; $range = $null
        try {
            try { $sheet = $sheets.Item($e.Sheet) } catch { return "there is no sheet for $($e.Sheet)!$($e.Cell)" }
            $range = $sheet.Range($e.Cell)
            $actual = Get-ComProperty $range 'Value2'
            if (-not (Test-Value $actual $e.Value)) {
                $kind = if ($null -eq $actual) { 'nothing' } elseif ($actual -is [int]) { 'an error' } elseif ($actual -is [bool]) { 'a logical value' } elseif ($actual -is [double]) { 'a number' } else { 'a text' }
                return "$($e.Sheet)!$($e.Cell) does not hold the expected value (Excel has $kind)"
            }
        }
        finally { Release-Com $range; Release-Com $sheet; Release-Com $sheets }
    }
}

$script:compared = 0
$script:splits = 0      # ranges Excel did not give as a whole
$script:longTexts = 0   # cells without a formula, compared by their value alone

function Get-Cells {
    <# A property of every cell of a range as a table with the shape of the range. It throws when Excel gives anything else. #>
    param($Range, [string]$Member, [int]$Rows, [int]$Columns)
    $value = Get-ComProperty $Range $Member
    if ($Rows * $Columns -eq 1) {
        if ($value -is [Array]) { throw "Excel gave a table for the $Member of one cell" }
        $table = [Array]::CreateInstance([object], [int[]]@(1, 1), [int[]]@(1, 1))
        $table[1, 1] = $value
        $value = $table
    }
    if ($value -isnot [Array] -or $value.Rank -ne 2 -or $value.GetLength(0) -ne $Rows -or $value.GetLength(1) -ne $Columns) { throw "Excel gave no table for the $Member of a range" }
    Write-Output -InputObject $value -NoEnumerate
}

function Get-Size {
    param($Range)
    $r = $null; $c = $null
    try { $r = Get-ComProperty $Range 'Rows'; $c = Get-ComProperty $Range 'Columns'; [int](Get-ComProperty $r 'Count'); [int](Get-ComProperty $c 'Count') } finally { Release-Com $r; Release-Com $c }
}

function Get-RangeDifference {
    <# The first cell of two ranges of the same shape where a property differs, or $null. What Excel does not give for the whole range is read row by
       row and then cell by cell; a cell it does not give either is a failure of the check, never an equal one. #>
    param($Range, $Other, [string]$Member)
    $rows, $columns = Get-Size $Range
    $otherRows, $otherColumns = Get-Size $Other
    if ($rows -ne $otherRows -or $columns -ne $otherColumns) { return 'the ranges have not the same shape' }
    $top = [int](Get-ComProperty $Range 'Row'); $left = [int](Get-ComProperty $Range 'Column')
    $a = $null; $b = $null
    try { $a = Get-Cells $Range $Member $rows $columns; $b = Get-Cells $Other $Member $rows $columns }
    catch {
        if ($rows * $columns -eq 1) {
            # Excel gives no Formula2 for a text of 32,767 characters; one a little over 8,192 is cut off without an error, and its Value2 is not. A cell that says
            # it has no formula is compared by its value.
            if ($Member -eq 'Formula2' -and (Get-ComProperty $Range 'HasFormula') -eq $false -and (Get-ComProperty $Other 'HasFormula') -eq $false) { $script:longTexts++; return }
            return "$Member of row $top, column $left cannot be read"
        }
        $script:splits++
        $parts = if ($rows -gt 1) { $rows } else { $columns }
        for ($i = 1; $i -le $parts; $i++) {
            $pa = $null; $pb = $null
            try {
                if ($rows -gt 1) { $pa = $Range.Rows.Item($i); $pb = $Other.Rows.Item($i) } else { $pa = $Range.Cells.Item(1, $i); $pb = $Other.Cells.Item(1, $i) }
                if ($found = Get-RangeDifference $pa $pb $Member) { return $found }
            }
            finally { Release-Com $pa; Release-Com $pb }
        }
        return
    }
    for ($r = 1; $r -le $rows; $r++) {
        for ($c = 1; $c -le $columns; $c++) {
            if (-not [object]::Equals($a[$r, $c], $b[$r, $c])) { return "$Member of row $($top + $r - 1), column $($left + $c - 1) differs from the baseline" }
        }
    }
    $script:compared += $rows * $columns
}

function Get-FilledAreas {
    <# The addresses of the areas a sheet is compared in: the used range, or for a large one only the cells with something in them. #>
    param($App, $Used)
    if ((Get-ComProperty $Used 'CountLarge') -le 2000000) { return Get-ComProperty $Used 'Address' }
    $filled = 0
    foreach ($type in 2, -4123) {   # xlCellTypeConstants, xlCellTypeFormulas
        $cells = $null; $areas = $null
        # Excel throws when there is no such cell, with the same number as for other failures and a text in its own language: the count below decides.
        try { $cells = $Used.SpecialCells($type) } catch { continue }
        try {
            $areas = Get-ComProperty $cells 'Areas'
            $count = Get-ComProperty $areas 'Count'
            for ($i = 1; $i -le $count; $i++) {
                $area = $areas.Item($i)
                try { Get-ComProperty $area 'Address'; $filled += Get-ComProperty $area 'CountLarge' } finally { Release-Com $area }
            }
        }
        finally { Release-Com $areas; Release-Com $cells }
    }
    $functions = Get-ComProperty $App 'WorksheetFunction'
    try { $expected = $functions.CountA($Used) } finally { Release-Com $functions }
    if ($expected -isnot [double] -or $filled -ne $expected) { throw 'the filled cells of a large sheet could not all be found' }
}

function Get-Difference {
    <# The first place where two open workbooks differ in used range, formula or value, or $null. #>
    param($App, $Workbook, $Other)
    $a = Get-ComProperty $Workbook 'Worksheets'; $b = Get-ComProperty $Other 'Worksheets'
    try {
        $count = Get-ComProperty $a 'Count'
        if ($count -ne (Get-ComProperty $b 'Count')) { return 'another number of sheets than the baseline' }
        for ($i = 1; $i -le $count; $i++) {
            $sa = $a.Item($i); $sb = $b.Item($i); $ua = $null; $ub = $null
            try {
                $ua = Get-ComProperty $sa 'UsedRange'; $ub = Get-ComProperty $sb 'UsedRange'
                if ((Get-ComProperty $ua 'Address') -cne (Get-ComProperty $ub 'Address')) { return "sheet ${i}: another used range than the baseline" }
                $areas = @(Get-FilledAreas $App $ua)
                if (($areas -join ' ') -cne (@(Get-FilledAreas $App $ub) -join ' ')) { return "sheet ${i}: other filled cells than the baseline" }
                foreach ($address in $areas) {
                    $ra = $sa.Range($address); $rb = $sb.Range($address)
                    try {
                        foreach ($member in 'Formula2', 'Value2') { if ($found = Get-RangeDifference $ra $rb $member) { return "sheet ${i}: $found" } }
                    }
                    finally { Release-Com $ra; Release-Com $rb }
                }
            }
            finally { Release-Com $ua; Release-Com $ub; Release-Com $sa; Release-Com $sb }
        }
    }
    finally { Release-Com $a; Release-Com $b }
}

function Get-Problem {
    param($App, [string]$Path)
    $mine = $null; $other = $null
    try {
        $mine = Open-Copy $App $Path
        if ($mine.Problem) { return $mine.Problem }
        if (-not (Wait-Calculated $App)) { return 'Excel did not finish calculating' }
        if ($expectations -and ($missing = Get-MissingValue $mine.Workbook)) { return $missing }
        if ($Baseline) {
            $same = Join-Path $Baseline (Split-Path $Path -Leaf)
            if (-not (Test-Path -LiteralPath $same -PathType Leaf)) { return 'it has no baseline' }
            $other = Open-Copy $App $same
            if ($other.Problem) { return "the baseline: $($other.Problem)" }
            if (-not (Wait-Calculated $App)) { return 'Excel did not finish calculating' }
            return Get-Difference $App $mine.Workbook $other.Workbook
        }
    }
    finally {
        if ($other) { Close-Workbook $other.Workbook }
        if ($mine) { Close-Workbook $mine.Workbook }
    }
}

$failed = 0
try { $instance = Start-ExcelInstance } catch { Stop-WithUsage $_.Exception.Message }
try {
    New-Item -ItemType Directory -Path $work | Out-Null
    'Excel {0}' -f (Get-ExcelVersionText $instance.App)
    foreach ($path in $paths) {
        $name = Split-Path $path -Leaf
        try { $problem = Get-Problem $instance.App $path } catch { $problem = "the check failed ($($_.Exception.GetType().Name) 0x$($_.Exception.HResult.ToString('X8')), line $($_.InvocationInfo.ScriptLineNumber))" }
        if ($problem) { $failed++; "${name}: FAILED, $problem" } else { "${name}: ok" }
    }
}
finally {
    Stop-ExcelInstance $instance
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
"files: $($paths.Count)"
if ($Baseline) { "formulas and values compared: $script:compared (ranges read in parts: $script:splits, long texts compared by value only: $script:longTexts)" }
"failed: $failed"
exit [Math]::Min($failed, 100)
