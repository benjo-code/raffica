<#
.SYNOPSIS
  Asks Microsoft Excel what an edit does (Windows only, needs Excel).

.DESCRIPTION
  -Entry asks what a typed text becomes. Each line of the case file is "typed<TAB>code<TAB>date1904": what is typed, the number format the
  cell has before (in its file form) and 0 or 1. The script gives each cell of a new workbook its format, enters the text through
  Range.FormulaLocal, which reads it as the formula bar does, with the regional settings of the user, and writes the line to the output file
  with four fields behind it: the kind (number, text, bool, error, formula, empty, or refused), the value, the number format the cell has
  then and what it shows in a column 60 wide. Numbers have a decimal point and all their digits, errors and formulas their English form.
  EntryTests compares Raffica Sheets with that file, which is never edited by hand. testdata/sheets-entry/README.md says more.

  Excel runs hidden in an instance of the script's own; the script refuses to run while another Excel is open. The output holds counts, nothing
  else. The exit code is 0, or 101 for bad arguments, an Excel that cannot be used or any other failure; the output file is written only when
  it is 0.

.EXAMPLE
  pwsh tools/excel-edit-probe.ps1 -Entry
#>
param(
    [switch]$Entry,
    [string]$Cases = (Join-Path $PSScriptRoot '../testdata/sheets-entry/inputs.tsv'),
    [string]$Out = (Join-Path $PSScriptRoot '../testdata/sheets-entry/excel.tsv')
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
$CannotEnter = -2146827284   # what Excel answers to an entry it does not take

function Stop-WithUsage { param([string]$Message) [Console]::Error.WriteLine("excel-edit-probe: $Message"); exit $Failed }

function Set-ComProperty {
    param($Object, [string]$Name, $Value, [Globalization.CultureInfo]$Culture = $english)
    [void][System.__ComObject].InvokeMember($Name, [Reflection.BindingFlags]::SetProperty, $null, $Object, [object[]]@($Value.PSObject.BaseObject), $Culture)
}

function Get-EnglishProperty {
    param($Object, [string]$Name)
    [System.__ComObject].InvokeMember($Name, [Reflection.BindingFlags]::GetProperty, $null, $Object, $null, $english)
}

function Enter-Text {
    <# Enters a text as if it was typed; $false when Excel does not take it. #>
    param($Cell, [string]$Text)
    try { Set-ComProperty $Cell 'FormulaLocal' $Text ([Globalization.CultureInfo]::CurrentCulture); $true }
    catch {
        $cause = $_.Exception
        while ($null -ne $cause.InnerException) { $cause = $cause.InnerException }
        if ($cause.HResult -ne $CannotEnter) { throw }
        $false
    }
}

function Read-Entry {
    <# The kind, the value, the number format and the shown text of a cell. #>
    param($Cell)
    $code = [string](Get-EnglishProperty $Cell 'NumberFormat')
    $text = [string](Get-ComProperty $Cell 'Text')
    if (Get-ComProperty $Cell 'HasFormula') { return 'formula', [string](Get-EnglishProperty $Cell 'Formula'), $code, $text }
    $value = Get-ComProperty $Cell 'Value2'
    if ($value -is [int]) {
        if (-not $errorNames.ContainsKey($value)) { return 'error', "$value", $code, $text }
        return 'error', $errorNames[$value], $code, $text
    }
    if ($value -is [bool]) { return 'bool', $(if ($value) { 'TRUE' } else { 'FALSE' }), $code, $text }
    if ($value -is [double]) { return 'number', $value.ToString('R', $invariant), $code, $text }
    if ($value -is [string]) { return 'text', $value, $code, $text }
    return 'empty', '', $code, $text
}

function Read-Entries {
    <# Fills in what becomes of some cases of one date system, in a workbook of their own. #>
    param($App, [object[]]$Batch, [bool]$Date1904)
    $workbooks = $null; $workbook = $null; $sheets = $null; $sheet = $null; $columns = $null; $cells = $null
    try {
        $workbooks = $App.Workbooks
        $workbook = $workbooks.Add()
        Set-ComProperty $workbook 'Date1904' $Date1904
        $sheets = $workbook.Worksheets
        $sheet = $sheets.Item(1)
        $columns = $sheet.Range('B:B')
        Set-ComProperty $columns 'ColumnWidth' ([double]60)
        $cells = $sheet.Cells
        $row = 0
        foreach ($case in $Batch) {
            $row++
            $cell = $cells.Item($row, 2)   # A1 stays empty for the formulas that read it
            try {
                if ($case.Code -cne 'General') { Set-ComProperty $cell 'NumberFormat' $case.Code }
                $case.Answer = if (Enter-Text $cell $case.Typed) { Read-Entry $cell } else { 'refused', '', '', '' }
            }
            finally { Release-Com $cell }
        }
    }
    finally {
        Release-Com $cells; Release-Com $columns; Release-Com $sheet; Release-Com $sheets
        if ($null -ne $workbook) { try { $workbook.Close($false) } catch { } }
        Release-Com $workbook; Release-Com $workbooks
    }
}

if (-not $Entry) { Stop-WithUsage 'say what to ask: -Entry' }
if (-not (Test-Path -LiteralPath $Cases -PathType Leaf)) { Stop-WithUsage 'the case file does not exist' }
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)

$list = [System.Collections.Generic.List[object]]::new()
$number = 0
foreach ($line in [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $Cases).Path)) {
    $number++
    if ($line.Length -eq 0) { continue }
    $fields = $line.Split("`t")
    if ($fields.Count -ne 3 -or $fields[0].Length -eq 0 -or $fields[1].Length -eq 0 -or $fields[2] -notin '0', '1') { Stop-WithUsage "line $number is no case" }
    $list.Add([pscustomobject]@{ Line = $line; Typed = $fields[0]; Code = $fields[1]; Date1904 = $fields[2] -eq '1'; Answer = $null })
}
if ($list.Count -eq 0) { Stop-WithUsage 'the case file is empty' }

try { $instance = Start-ExcelInstance } catch { Stop-WithUsage $_.Exception.Message }
try {
    'Excel {0}, {1}' -f (Get-ExcelVersionText $instance.App), [Globalization.CultureInfo]::CurrentCulture.Name
    if (-not (Get-ComProperty $instance.App 'UseSystemSeparators')) { throw 'Excel does not use the separators of the system' }
    foreach ($date1904 in $false, $true) {
        $group = @($list | Where-Object { $_.Date1904 -eq $date1904 })
        if ($group.Count -gt 0) { Read-Entries $instance.App $group $date1904 }
    }
}
catch { Stop-WithUsage "stopped: $($_.Exception.Message)" }
finally { Stop-ExcelInstance $instance }

"cases: $($list.Count)"
"refused by Excel: $(@($list | Where-Object { $_.Answer[0] -ceq 'refused' }).Count)"
try { [IO.File]::WriteAllText($Out, (($list | ForEach-Object { $_.Line + "`t" + ($_.Answer -join "`t") + "`n" }) -join ''), [Text.UTF8Encoding]::new($false)) }
catch { Stop-WithUsage "could not write the output file: $($_.Exception.Message)" }
exit 0
