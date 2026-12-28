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

  -References asks what inserted, deleted and moved cells make of the references in formulas and names. The folder has the sheets of the
  workbook (sheets.txt, one name a line), the formulas (formulas.tsv, "set<TAB>home<TAB>formula") and the shifts (shifts.tsv,
  "kind<TAB>sheet<TAB>area<TAB>to sheet<TAB>to<TAB>sets", sheets by their zero-based place). Every shift is done in a workbook of its own that
  holds the formulas of its sets: on the sheet with the number "home", inside the moved cells ("moved") or as defined names ("name"). The homes
  "plain" (the first sheet) and "movedplain" get their formulas as files of older versions of Excel have them: a range where one value is wanted
  stands for the cell in the row or column of the formula, and Excel shows it as "@C5:C9". The output has a line for each: the first five fields
  of the shift, the home, and the formula as Excel shows it before and after.
  ReferenceRewriteTests compares Raffica Sheets with that file. testdata/sheets-shifts/README.md says more.

  Excel runs hidden in an instance of the script's own; the script refuses to run while another Excel is open. The output holds counts, nothing
  else. The exit code is 0, or 101 for bad arguments, an Excel that cannot be used or any other failure; the output file is written only when
  it is 0.

.EXAMPLE
  pwsh tools/excel-edit-probe.ps1 -Entry
.EXAMPLE
  pwsh tools/excel-edit-probe.ps1 -References
#>
param(
    [switch]$Entry,
    [switch]$References,
    [string]$Cases = (Join-Path $PSScriptRoot '../testdata/sheets-entry/inputs.tsv'),
    [string]$Shifts = (Join-Path $PSScriptRoot '../testdata/sheets-shifts'),
    [string]$Out = (Join-Path $PSScriptRoot $(if ($References) { '../testdata/sheets-shifts/excel.tsv' } else { '../testdata/sheets-entry/excel.tsv' }))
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

function Read-Table {
    <# The lines of a file of the folder of the shifts, cut at the tabs. #>
    param([string]$Name, [int]$Fields)
    $path = Join-Path $Shifts $Name
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { Stop-WithUsage "$Name does not exist" }
    $number = 0
    foreach ($line in [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $path).Path)) {
        $number++
        $cut = $line.Split("`t")
        if ($cut.Count -ne $Fields) { Stop-WithUsage "line $number of $Name has not $Fields fields" }
        , $cut
    }
}

function Get-FormulasOf {
    <# The formulas of a column of cells as Excel shows them, without "=". #>
    param($Sheet, [int]$Row, [int]$Column, [int]$Count)
    $cells = $Sheet.Range($Sheet.Cells.Item($Row, $Column), $Sheet.Cells.Item($Row + $Count - 1, $Column))
    $read = @(Get-EnglishProperty $cells 'Formula2')   # the array of two dimensions comes back as a list
    if ($read.Count -ne $Count) { throw 'a column of formulas was not read' }
    foreach ($text in $read) {
        if (-not ([string]$text).StartsWith('=')) { throw 'a formula is not where it should be' }
        ([string]$text).Substring(1)
    }
}

function Get-NamesOf {
    <# What the probed names refer to, without "=", as cell A1 of the first sheet sees it. #>
    param($App, $Workbook, [int]$Count)
    [void]$App.Goto($Workbook.Worksheets.Item(1).Range('A1'))
    for ($i = 1; $i -le $Count; $i++) { ([string](Get-EnglishProperty $Workbook.Names.Item("probed_$i") 'RefersTo')).Substring(1) }
}

function Invoke-Shift {
    <# Does what a line of shifts.tsv says. #>
    param($Workbook, [string]$Kind, $Area, [string]$ToSheet, [string]$To)
    switch ($Kind) {
        'InsertRows' { [void]$Area.EntireRow.Insert() }
        'DeleteRows' { [void]$Area.EntireRow.Delete() }
        'InsertColumns' { [void]$Area.EntireColumn.Insert() }
        'DeleteColumns' { [void]$Area.EntireColumn.Delete() }
        'InsertCellsDown' { [void]$Area.Insert(-4121) }    # xlShiftDown
        'InsertCellsRight' { [void]$Area.Insert(-4161) }   # xlShiftToRight
        'DeleteCellsUp' { [void]$Area.Delete(-4162) }      # xlShiftUp
        'DeleteCellsLeft' { [void]$Area.Delete(-4159) }    # xlShiftToLeft
        'Move' { [void]$Area.Cut($Workbook.Worksheets.Item([int]$ToSheet + 1).Range($To)) }
        default { throw 'a shift has no kind' }
    }
}

function Read-Shift {
    <# The formulas of some homes before and after a shift, in a workbook of their own: lines of the output file. #>
    param($App, [string[]]$SheetNames, [string[]]$Shift, [Collections.IDictionary]$Homes)
    $kind, $sheetIndex, $areaText, $toSheet, $to = $Shift[0..4]
    $workbook = $App.Workbooks.Add()
    try {
        $sheets = $workbook.Worksheets
        while ($sheets.Count -lt $SheetNames.Count) { [void]$sheets.Add([Type]::Missing, $sheets.Item($sheets.Count)) }
        for ($i = 0; $i -lt $SheetNames.Count; $i++) { $sheets.Item($i + 1).Name = $SheetNames[$i] }
        [void]$workbook.Names.Add('global_name', '=Data!$A$1')
        [void]$sheets.Item(1).Names.Add('local_name', '=Data!$A$1')
        $shifted = $sheets.Item([int]$sheetIndex + 1)
        $area = $shifted.Range($areaText)
        $rows, $columns, $top, $left = $area.Rows.Count, $area.Columns.Count, $area.Row, $area.Column

        # Far from everything the formulas read. The rows and columns that a shift adds or takes in front of them move them.
        $places = [ordered]@{}
        foreach ($where in $Homes.Keys) {
            $formulas = $Homes[$where]
            if ($where -eq 'name') {
                [void]$App.Goto($sheets.Item(1).Range('A1'))
                for ($i = 1; $i -le $formulas.Count; $i++) { [void]$workbook.Names.Add("probed_$i", '=' + $formulas[$i - 1]) }
                $places[$where] = @{ Before = @(Get-NamesOf $App $workbook $formulas.Count) }
                continue
            }
            $isPlain = $where -in 'plain', 'movedplain'
            if ($where -in 'moved', 'movedplain') {
                $right = $columns - $(if ($isPlain) { 2 } else { 1 })
                $place = @{ Sheet = $shifted; Row = $top + 100; Column = $left + $right }
                $target = $sheets.Item([int]$toSheet + 1)
                $place.SheetAfter, $place.RowAfter, $place.ColumnAfter = $target, ($target.Range($to).Row + 100), ($target.Range($to).Column + $right)
            }
            else {
                $number = $(if ($isPlain) { 0 } else { [int]$where })
                $column = $(if ($isPlain) { 310 } else { 300 })
                $place = @{ Sheet = $sheets.Item($number + 1); Row = 2001; Column = $column }
                $place.SheetAfter, $place.RowAfter, $place.ColumnAfter = $place.Sheet, 2001, $column
                if ($number -eq $sheetIndex) {
                    if ($top -lt 2001) { $place.RowAfter += $(switch ($kind) { 'InsertRows' { $rows } 'DeleteRows' { - $rows } default { 0 } }) }
                    if ($left -lt 300) { $place.ColumnAfter += $(switch ($kind) { 'InsertColumns' { $columns } 'DeleteColumns' { - $columns } default { 0 } }) }
                }
            }
            $texts = [object[, ]]::new($formulas.Count, 1)
            for ($i = 0; $i -lt $formulas.Count; $i++) { $texts[$i, 0] = '=' + $formulas[$i] }
            $cells = $place.Sheet.Range($place.Sheet.Cells.Item($place.Row, $place.Column), $place.Sheet.Cells.Item($place.Row + $formulas.Count - 1, $place.Column))
            [void][System.__ComObject].InvokeMember($(if ($isPlain) { 'Formula' } else { 'Formula2' }), [Reflection.BindingFlags]::SetProperty, $null, $cells, [object[]]@(, $texts), $english)
            $place.Before = @(Get-FormulasOf $place.Sheet $place.Row $place.Column $formulas.Count)
            $places[$where] = $place
        }

        Invoke-Shift $workbook $kind $area $toSheet $to

        foreach ($where in $places.Keys) {
            $place = $places[$where]
            $count = $place.Before.Count
            $after = @(if ($where -eq 'name') { Get-NamesOf $App $workbook $count } else { Get-FormulasOf $place.SheetAfter $place.RowAfter $place.ColumnAfter $count })
            for ($i = 0; $i -lt $count; $i++) { ($Shift[0..4] + $where + $place.Before[$i] + $after[$i]) -join "`t" }
        }
    }
    finally { $workbook.Close($false) }
}

function Read-AllShifts {
    <# The lines of the output file of -References. #>
    param($App, [string[]]$SheetNames, [object[]]$Formulas, [object[]]$Lines)
    foreach ($line in $Lines) {
        $homes = [ordered]@{}
        foreach ($set in $line[5].Split(',')) {
            foreach ($formula in $Formulas) {
                if ($formula[0] -cne $set) { continue }
                if (-not $homes.Contains($formula[1])) { $homes[$formula[1]] = [System.Collections.Generic.List[string]]::new() }
                $homes[$formula[1]].Add($formula[2])
            }
        }
        if ($homes.Count -eq 0) { throw 'a shift has no formulas' }
        Read-Shift $App $SheetNames $line $homes
        [GC]::Collect()   # lets go of the objects of Excel
    }
}

if ($Entry -eq $References) { Stop-WithUsage 'say what to ask: -Entry or -References' }
if ($References) {
    $names = @(Read-Table 'sheets.txt' 1 | ForEach-Object { $_[0] })
    $formulas = @(Read-Table 'formulas.tsv' 3)
    $lines = @(Read-Table 'shifts.tsv' 6)
    $Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
    try { $instance = Start-ExcelInstance } catch { Stop-WithUsage $_.Exception.Message }
    try {
        'Excel {0}, {1}' -f (Get-ExcelVersionText $instance.App), [Globalization.CultureInfo]::CurrentCulture.Name
        $answers = @(Read-AllShifts $instance.App $names $formulas $lines)
    }
    catch { Stop-WithUsage "stopped: $($_.Exception.Message)" }
    finally { Stop-ExcelInstance $instance }
    "shifts: $($lines.Count)"
    "formulas: $($answers.Count)"
    try { [IO.File]::WriteAllText($Out, (($answers | ForEach-Object { $_ + "`n" }) -join ''), [Text.UTF8Encoding]::new($false)) }
    catch { Stop-WithUsage "could not write the output file: $($_.Exception.Message)" }
    exit 0
}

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
