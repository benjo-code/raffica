<#
.SYNOPSIS
  Asks Microsoft Excel what its formulas give (Windows only, needs Excel).

.DESCRIPTION
  The input file fills the sheet "Inputs": "cell<TAB>value" per line. A value is a number with a decimal point, TRUE or FALSE, an error by its
  English name, a text behind an apostrophe, a formula behind "=" or else a text; a line "hidden<TAB>row" hides a row of that sheet.
  Each line of the case file is one formula in its file form, without "=". The script enters it into A1 of the empty sheet "Case": as an array
  formula through Range.Formula2, or, when the line starts with "=", as a normal formula through Range.Formula (which intersects ranges). It writes one line per result cell to the output file: "line<TAB>row<TAB>col<TAB>kind<TAB>value<TAB>text", row and column
  counted from 0 in the spilled range, kind number, text, bool or error, errors by their English name, text as Range.Text shows the cell
  in the General format. ExcelFunctionTests compares Raffica Sheets with that file, which is never edited by hand.

  Excel writes a decimal point and a thousands comma while the script runs; the separators of the user come back at the end. Excel runs
  hidden in an instance of the script's own; the script refuses to run while another Excel is open. The output holds counts and the line
  numbers of cases that Excel refused, nothing else. The exit code is the number of refused cases (at most 100; 101 for bad arguments, an
  Excel that cannot be used or any other failure); the output file is written only when it is 0.

.EXAMPLE
  pwsh tools/excel-function-probe.ps1
#>
param(
    [string]$Inputs = (Join-Path $PSScriptRoot '../testdata/sheets-functions/inputs.tsv'),
    [string]$Cases = (Join-Path $PSScriptRoot '../testdata/sheets-functions/cases.tsv'),
    [string]$Out = (Join-Path $PSScriptRoot '../testdata/sheets-functions/excel.tsv')
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'excel-common.ps1')

$Failed = 101
$invariant = [Globalization.CultureInfo]::InvariantCulture
$english = [Globalization.CultureInfo]::GetCultureInfo('en-US')
# Range.Value2 gives an error as this number: the code of the error on top of 0x800A0000.
$errorNames = @{
    -2146826288 = '#NULL!'; -2146826281 = '#DIV/0!'; -2146826273 = '#VALUE!'; -2146826265 = '#REF!'; -2146826259 = '#NAME?'
    -2146826252 = '#NUM!'; -2146826246 = '#N/A'; -2146826243 = '#SPILL!'; -2146826238 = '#CALC!'
}

function Stop-WithUsage { param([string]$Message) [Console]::Error.WriteLine("excel-function-probe: $Message"); exit $Failed }

function Set-ComProperty {
    param($Object, [string]$Name, $Value)
    [void][System.__ComObject].InvokeMember($Name, [Reflection.BindingFlags]::SetProperty, $null, $Object, [object[]]@($Value.PSObject.BaseObject), $english)
}

foreach ($file in $Inputs, $Cases) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { Stop-WithUsage 'an input file does not exist' }
}
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)

$inputList = [System.Collections.Generic.List[object]]::new()
$number = 0
foreach ($line in [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $Inputs).Path)) {
    $number++
    if ($line.Length -eq 0) { continue }
    $fields = $line.Split("`t")
    if ($fields.Count -ne 2) { Stop-WithUsage "line $number of the input file is no input" }
    $inputList.Add([pscustomobject]@{ Number = $number; Cell = $fields[0]; Value = $fields[1] })
}

$list = [System.Collections.Generic.List[object]]::new()
$number = 0
foreach ($line in [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $Cases).Path)) {
    $number++
    if ($line.Length -gt 0) { $list.Add([pscustomobject]@{ Number = $number; Formula = $line }) }
}
if ($list.Count -eq 0) { Stop-WithUsage 'the case file is empty' }

function Set-Input {
    param($Sheet, $Line)
    if ($Line.Cell -ceq 'hidden') {
        $rows = $Sheet.Rows
        $row = $rows.Item([int]$Line.Value)
        try { $row.Hidden = $true } finally { Release-Com $row; Release-Com $rows }
        return
    }
    $cell = $Sheet.Range($Line.Cell)
    try {
        $value = $Line.Value
        $read = 0.0
        if ($value.StartsWith('=')) { Set-ComProperty $cell 'Formula2' $value }
        elseif ($errorNames.Values -ccontains $value) {
            Set-ComProperty $cell 'Formula2' $value
            if (-not ((Get-ComProperty $cell 'Value2') -is [int])) { throw "the error in line $($Line.Number) did not arrive" }
        }
        elseif ($value -ceq 'TRUE' -or $value -ceq 'FALSE') { Set-CellValue $cell ($value -ceq 'TRUE') }
        elseif ($value.StartsWith("'")) { Set-CellValue $cell $value }   # Excel takes the apostrophe for the mark of a text
        elseif ([double]::TryParse($value, [Globalization.NumberStyles]::Float, $invariant, [ref]$read)) { Set-CellValue $cell $read }
        else { Set-CellValue $cell ("'" + $value) }
    }
    finally { Release-Com $cell }
}

function Read-Cell {
    <# The kind, the value and the shown text of a cell. #>
    param($Cell)
    Set-ComProperty $Cell 'NumberFormat' 'General'
    $value = Get-ComProperty $Cell 'Value2'
    $text = [string](Get-ComProperty $Cell 'Text')
    if ($value -is [int]) {
        if (-not $errorNames.ContainsKey($value)) { throw "an error value without a name: $value" }
        return 'error', $errorNames[$value], $text
    }
    if ($value -is [bool]) { return 'bool', $(if ($value) { 'TRUE' } else { 'FALSE' }), $text }
    if ($value -is [double]) { return 'number', $value.ToString('R', $invariant), $text }
    if ($value -is [string]) { return 'text', $value, $text }
    return 'empty', '', $text
}

try { $instance = Start-ExcelInstance } catch { Stop-WithUsage $_.Exception.Message }
$refused = @()
$kept = @()   # the settings of the user that could not be put back
$results = [System.Text.StringBuilder]::new()
try {
    'Excel {0}' -f (Get-ExcelVersionText $instance.App)
    $settings = [ordered]@{}
    foreach ($name in 'DecimalSeparator', 'ThousandsSeparator', 'UseSystemSeparators') { $settings[$name] = Get-ComProperty $instance.App $name }
    $workbooks = $null; $workbook = $null; $sheets = $null; $inputSheet = $null; $caseSheet = $null
    try {
        Set-ComProperty $instance.App 'DecimalSeparator' '.'
        Set-ComProperty $instance.App 'ThousandsSeparator' ','
        Set-ComProperty $instance.App 'UseSystemSeparators' $false
        $workbooks = $instance.App.Workbooks
        $workbook = $workbooks.Add()
        $sheets = $workbook.Worksheets
        $inputSheet = $sheets.Item(1)
        $inputSheet.Name = 'Inputs'
        $caseSheet = $sheets.Add([Type]::Missing, $inputSheet)
        $caseSheet.Name = 'Case'
        foreach ($line in $inputList) { Set-Input $inputSheet $line }
        foreach ($case in $list) {
            $used = $caseSheet.UsedRange
            [void]$used.Clear()
            Release-Com $used
            $anchor = $caseSheet.Range('A1')
            try {
                Set-ComProperty $anchor 'ColumnWidth' ([double]60)
                $normal = $case.Formula.StartsWith('=')
                $property = if ($normal) { 'Formula' } else { 'Formula2' }
                # The names of a LET are typed without the mark that a file has for them; Excel writes it again.
                $formula = $(if ($normal) { $case.Formula } else { '=' + $case.Formula }) -creplace '_xlpm\.', ''
                try { Set-ComProperty $anchor $property $formula } catch { $refused += $case.Number; continue }
                $rows = 1; $columns = 1
                if (Get-ComProperty $anchor 'HasSpill') {
                    $spill = Get-ComProperty $anchor 'SpillingToRange'
                    $spillRows = $spill.Rows; $spillColumns = $spill.Columns
                    $rows = $spillRows.Count; $columns = $spillColumns.Count
                    Release-Com $spillRows; Release-Com $spillColumns; Release-Com $spill
                }
                $cells = $caseSheet.Cells
                for ($r = 0; $r -lt $rows; $r++) {
                    for ($c = 0; $c -lt $columns; $c++) {
                        $cell = $cells.Item($r + 1, $c + 1)
                        try {
                            $kind, $value, $text = Read-Cell $cell
                            if ("$value$text" -match "[`t`r`n]") { throw "the result of line $($case.Number) holds a tab or a line break" }
                            [void]$results.Append("$($case.Number)`t$r`t$c`t$kind`t$value`t$text`n")
                        }
                        finally { Release-Com $cell }
                    }
                }
                Release-Com $cells
            }
            finally { Release-Com $anchor }
        }
    }
    finally {
        Release-Com $caseSheet; Release-Com $inputSheet; Release-Com $sheets
        if ($null -ne $workbook) { try { $workbook.Close($false) } catch { } }
        Release-Com $workbook; Release-Com $workbooks
        # Each on its own: one that fails must not keep the others from coming back.
        foreach ($name in $settings.Keys) {
            try { Set-ComProperty $instance.App $name $settings[$name] } catch { $kept += $name }
        }
        if ($kept.Count -gt 0) { [Console]::Error.WriteLine("excel-function-probe: could not put back in Excel's options: $($kept -join ', ')") }
    }
}
catch {
    # Without this PowerShell would end with 1, which stands for one refused case.
    Stop-WithUsage "stopped: $($_.Exception.Message)"
}
finally { Stop-ExcelInstance $instance }
if ($kept.Count -gt 0) { exit $Failed }

"cases: $($list.Count)"
if ($refused.Count -gt 0) {
    "refused by Excel: $($refused.Count) (line $($refused -join ', '))"
    exit [Math]::Min($refused.Count, 100)
}
try { [IO.File]::WriteAllText($Out, $results.ToString(), [Text.UTF8Encoding]::new($false)) }
catch { Stop-WithUsage "could not write the output file: $($_.Exception.Message)" }
'refused by Excel: 0'
exit 0
