<#
.SYNOPSIS
  Asks Microsoft Excel what it shows for a value under a number format (Windows only, needs Excel).

.DESCRIPTION
  Each line of the case file is "value<TAB>code<TAB>date1904": a number with a decimal point, or a text behind an apostrophe, a number
  format in its file form and 0 or 1.
  The script puts the value into a cell of a column 60 wide, sets Range.NumberFormat and writes the line with Range.Text behind it to the
  output file. ExcelAgreementTests compares Raffica Sheets with that file.

  A code with a "$" and some that equal a built-in format of the regional settings come back in the currency and the form of those settings:
  testdata/sheets-formats/README.md says how such a case is written.

  Excel writes a decimal point and a thousands comma while the script runs; the separators of the user come back at the end. Excel runs
  hidden in an instance of the script's own; the script refuses to run while another Excel is open. The output holds counts and the line
  numbers of cases that Excel refused, nothing else. The exit code is the number of refused cases (at most 100; 101 for bad arguments, an
  Excel that cannot be used or any other failure); the output file is written only when it is 0.

.EXAMPLE
  pwsh tools/excel-format-probe.ps1
#>
param(
    [string]$Cases = (Join-Path $PSScriptRoot '../testdata/sheets-formats/cases.tsv'),
    [string]$Out = (Join-Path $PSScriptRoot '../testdata/sheets-formats/excel.tsv')
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'excel-common.ps1')

$Failed = 101
$invariant = [Globalization.CultureInfo]::InvariantCulture
$english = [Globalization.CultureInfo]::GetCultureInfo('en-US')   # the language of the codes: Excel reads and writes a format in the one of the call

function Stop-WithUsage { param([string]$Message) [Console]::Error.WriteLine("excel-format-probe: $Message"); exit $Failed }

function Set-ComProperty {
    param($Object, [string]$Name, $Value)
    [void][System.__ComObject].InvokeMember($Name, [Reflection.BindingFlags]::SetProperty, $null, $Object, [object[]]@($Value.PSObject.BaseObject), $english)
}

if (-not (Test-Path -LiteralPath $Cases -PathType Leaf)) { Stop-WithUsage 'the case file does not exist' }
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)

$list = [System.Collections.Generic.List[object]]::new()
$number = 0
foreach ($line in [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $Cases).Path)) {
    $number++
    if ($line.Length -eq 0) { continue }
    $fields = $line.Split("`t")
    $value = 0.0
    $isText = $fields[0].StartsWith("'")
    if ($fields.Count -ne 3 -or $fields[2] -notin '0', '1' -or -not ($isText -or [double]::TryParse($fields[0], [Globalization.NumberStyles]::Float, $invariant, [ref]$value))) {
        Stop-WithUsage "line $number is no case"
    }
    if ($isText) { $value = $fields[0] }   # Excel takes the apostrophe for the mark of a text, too
    $list.Add([pscustomobject]@{ Number = $number; Line = $line; Value = $value; Code = $fields[1]; Date1904 = $fields[2] -eq '1'; Text = $null })
}
if ($list.Count -eq 0) { Stop-WithUsage 'the case file is empty' }

# A workbook takes only about 200 custom formats and refuses every one after that, so the cases go through several workbooks.
$CasesPerWorkbook = 100

function Read-Texts {
    <# Fills in what Excel shows for some cases of one date system, in a workbook of their own, and returns the line numbers of the refused ones. #>
    param($App, [object[]]$Batch, [bool]$Date1904)
    $workbooks = $null; $workbook = $null; $sheets = $null; $sheet = $null; $columns = $null; $cells = $null
    try {
        $workbooks = $App.Workbooks
        $workbook = $workbooks.Add()
        Set-ComProperty $workbook 'Date1904' $Date1904
        $sheets = $workbook.Worksheets
        $sheet = $sheets.Item(1)
        $columns = $sheet.Range('A:A')
        Set-ComProperty $columns 'ColumnWidth' ([double]60)
        $cells = $sheet.Cells
        $row = 0
        foreach ($case in $Batch) {
            $row++
            $cell = $cells.Item($row, 1)
            try {
                Set-CellValue $cell $case.Value
                try { Set-ComProperty $cell 'NumberFormat' $case.Code } catch { $case.Number; continue }
                $case.Text = [string](Get-ComProperty $cell 'Text')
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

try { $instance = Start-ExcelInstance } catch { Stop-WithUsage $_.Exception.Message }
$refused = @()
$kept = @()   # the settings of the user that could not be put back
try {
    'Excel {0}' -f (Get-ExcelVersionText $instance.App)
    $settings = [ordered]@{}
    foreach ($name in 'DecimalSeparator', 'ThousandsSeparator', 'UseSystemSeparators') { $settings[$name] = Get-ComProperty $instance.App $name }
    try {
        Set-ComProperty $instance.App 'DecimalSeparator' '.'
        Set-ComProperty $instance.App 'ThousandsSeparator' ','
        Set-ComProperty $instance.App 'UseSystemSeparators' $false
        foreach ($date1904 in $false, $true) {
            $group = @($list | Where-Object { $_.Date1904 -eq $date1904 })
            for ($i = 0; $i -lt $group.Count; $i += $CasesPerWorkbook) {
                $refused += @(Read-Texts $instance.App $group[$i..[Math]::Min($i + $CasesPerWorkbook - 1, $group.Count - 1)] $date1904)
            }
        }
    }
    finally {
        # Each on its own: one that fails must not keep the others from coming back.
        foreach ($name in $settings.Keys) {
            try { Set-ComProperty $instance.App $name $settings[$name] } catch { $kept += $name }
        }
        if ($kept.Count -gt 0) { [Console]::Error.WriteLine("excel-format-probe: could not put back in Excel's options: $($kept -join ', ')") }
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
try { [IO.File]::WriteAllText($Out, (($list | ForEach-Object { $_.Line + "`t" + $_.Text + "`n" }) -join ''), [Text.UTF8Encoding]::new($false)) }
catch { Stop-WithUsage "could not write the output file: $($_.Exception.Message)" }
'refused by Excel: 0'
exit 0
