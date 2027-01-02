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

  -Structure asks what inserted and deleted cells make of everything else on a sheet. The folder has the objects (objects.tsv, "name<TAB>XML
  before the rows<TAB>rows<TAB>XML after them<TAB>names<TAB>table") and the shifts (shifts.tsv, "kind<TAB>area"). The script writes a workbook
  with a sheet for each object, lets Excel do each shift on every sheet of a copy and saves it. The output has a line for each: the two fields
  of the shift, the object and a summary of its sheet in the saved file, "refused" when Excel does not do it, or "same" when the summary is that
  of the shift "None", which has to be the first.
  ExcelStructureTests compares Raffica Sheets with that file. testdata/sheets-structure/README.md says more.

  -Series asks what the fill handle makes of some cells. Each line of the case file is "direction<TAB>count<TAB>cells": down, up, right or left,
  how many cells are filled, and the cells that are dragged with "|" between them: n:number@format, t:text, b:TRUE, f:formula or e: for an empty
  one, the format only when it is not General. Cells beside each other that are dragged together have "||" between their columns or rows. The
  output has the filled cells behind them, the nearest one first.
  SeriesTests compares Raffica Sheets with that file. testdata/sheets-series/README.md says more.

  -Copies asks what moved, copied, pasted and filled cells take along. The folder has the objects as for -Structure (objects.tsv) and the edits
  (edits.tsv, "kind<TAB>cells<TAB>sheet<TAB>target", the sheet 0 for that of the object and 1 for an empty one of its own). The output has a
  line for each edit of each object with the summary of its sheet as for -Structure, and when the edit goes to the other sheet a line with
  "to_" before the name of the object for that one. Some edits go through the clipboard: the script does nothing when there is something in it.
  Excel ends itself when a script moves a formula that fills other cells to another sheet: those edits are not asked and have no line.
  ExcelCopyTests compares Raffica Sheets with that file. testdata/sheets-copies/README.md says more.

  -Sheets asks what added, renamed, deleted and moved sheets make of a workbook. The folder has the operations (operations.tsv,
  "kind<TAB>sheet<TAB>argument<TAB>sets<TAB>workbook") and the formulas (formulas.tsv, "set<TAB>place<TAB>formula"). Each operation is done once for
  the formulas of its sets and once for each other set: the order of the sheets, a name Excel may refuse, a protected or shared workbook, or what
  is in the saved file. The output has the lines "kind/sheet/argument/place<TAB>what<TAB>before<TAB>after".
  testdata/sheets-manage/README.md says more.

  -Compare does the edits in Excel that Raffica Sheets has done to the same workbooks, and compares both after each edit. The folder -Files has
  the workbooks and beside each, as a list, the edits with the order of the sheets and all values, formulas and merged ranges of Sheets after each of them. ExcelEditFilesTests
  writes both when the environment variable RAFFICA_EXCEL_CHECK_DIR names the folder. The lines of a list are
  "cell<TAB>sheet<TAB>row<TAB>column<TAB>kind<TAB>value<TAB>formula" for each cell that is not empty (the kinds are n, t, b, e, x for a formula
  that gives nothing, and ? for one that Sheets does not calculate or that reads a circle, whose value is not compared),
  "merge<TAB>sheet<TAB>range", "order<TAB>sheets" (as in operations.tsv), "end" behind each state, and
  "edit<TAB>kind<TAB>sheet<TAB>cells<TAB>other sheet<TAB>target<TAB>text" before the next. A change of the sheets has the place of the sheet, for a
  moved one the place it goes to as the other sheet, and a new name as the text. The output has the place and the kind of each
  difference, never what is in a cell. A workbook ends at its first edit with a difference, because the edits after it begin with other cells.
  Workbooks with "clipboard" in their names need the clipboard: they are left out, and named, when there is something in it.

  Excel runs hidden in an instance of the script's own; the script refuses to run while another Excel is open. The output holds counts, nothing
  else, and with -Compare the places of the differences. The exit code is 0, with -Compare the number of workbooks with a difference or left
  out (at most 100), or 101 for bad arguments, an Excel that cannot be used or any other failure; the output file is written only when
  it is 0.

.EXAMPLE
  pwsh tools/excel-edit-probe.ps1 -Entry
.EXAMPLE
  pwsh tools/excel-edit-probe.ps1 -References
.EXAMPLE
  pwsh tools/excel-edit-probe.ps1 -Structure
.EXAMPLE
  pwsh tools/excel-edit-probe.ps1 -Series
.EXAMPLE
  pwsh tools/excel-edit-probe.ps1 -Copies
.EXAMPLE
  pwsh tools/excel-edit-probe.ps1 -Sheets
.EXAMPLE
  $env:RAFFICA_EXCEL_CHECK_DIR = "$PWD/artifacts/excel-edits"; New-Item -ItemType Directory -Force $env:RAFFICA_EXCEL_CHECK_DIR
  dotnet test tests/Raffica.Sheets.Tests -c Release --filter-class "*ExcelEditFilesTests"
  pwsh tools/excel-edit-probe.ps1 -Compare -Files artifacts/excel-edits
#>
param(
    [switch]$Entry,
    [switch]$References,
    [switch]$Structure,
    [switch]$Series,
    [switch]$Copies,
    [switch]$Sheets,
    [switch]$Compare,
    [string]$Files = (Join-Path $PSScriptRoot '../artifacts/excel-edits'),
    [string]$Cases = (Join-Path $PSScriptRoot $(if ($Series) { '../testdata/sheets-series/cases.tsv' } else { '../testdata/sheets-entry/inputs.tsv' })),
    [string]$Shifts = (Join-Path $PSScriptRoot $(if ($Structure) { '../testdata/sheets-structure' } elseif ($Copies) { '../testdata/sheets-copies' } elseif ($Sheets) { '../testdata/sheets-manage' } else { '../testdata/sheets-shifts' })),
    [string]$Out = (Join-Path $PSScriptRoot $(if ($Structure) { '../testdata/sheets-structure/excel.tsv' } elseif ($References) { '../testdata/sheets-shifts/excel.tsv' } elseif ($Series) { '../testdata/sheets-series/excel.tsv' } elseif ($Copies) { '../testdata/sheets-copies/excel.tsv' } elseif ($Sheets) { '../testdata/sheets-manage/excel.tsv' } else { '../testdata/sheets-entry/excel.tsv' }))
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
$CannotEnter = -2146827284   # what Excel answers to an entry or a shift it does not take
$main = 'http://schemas.openxmlformats.org/spreadsheetml/2006/main'
$rel = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'

function Stop-WithUsage { param([string]$Message) [Console]::Error.WriteLine("excel-edit-probe: $Message"); exit $Failed }

function Set-ComProperty {
    param($Object, [string]$Name, $Value, [Globalization.CultureInfo]$Culture = $english)
    [void][System.__ComObject].InvokeMember($Name, [Reflection.BindingFlags]::SetProperty, $null, $Object, [object[]]@($Value.PSObject.BaseObject), $Culture)
}

function Get-EnglishProperty {
    param($Object, [string]$Name)
    [System.__ComObject].InvokeMember($Name, [Reflection.BindingFlags]::GetProperty, $null, $Object, $null, $english)
}

function Get-EnglishArray {
    <# As Get-EnglishProperty, but the array of two dimensions that a range gives stays one. #>
    param($Object, [string]$Name)
    $value = [System.__ComObject].InvokeMember($Name, [Reflection.BindingFlags]::GetProperty, $null, $Object, $null, $english)
    Write-Output -InputObject $value -NoEnumerate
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

function Write-Package {
    <# A file of the parts, each a text by its name. #>
    param([string]$Path, [Collections.IDictionary]$Parts)
    $zip = [IO.Compression.ZipFile]::Open($Path, 'Create')
    try {
        foreach ($part in $Parts.Keys) {
            $writer = [IO.StreamWriter]::new($zip.CreateEntry($part).Open(), [Text.UTF8Encoding]::new($false))
            try { $writer.Write($Parts[$part]) } finally { $writer.Dispose() }
        }
    }
    finally { $zip.Dispose() }
}

function Write-StructureBook {
    <# A workbook with a sheet for each object of objects.tsv: "name, XML before the rows, rows, XML after them, names, table". #>
    param([string]$Path, [object[]]$Objects)
    $content = 'application/vnd.openxmlformats-officedocument.spreadsheetml.'
    $parts = [ordered]@{}
    $types, $sheets, $names, $links = '', '', '', ''
    for ($i = 1; $i -le $Objects.Count; $i++) {
        $name, $before, $rows, $after, $sheetNames, $table = $Objects[$i - 1]
        $sheets += "<sheet name=""$name"" sheetId=""$i"" r:id=""rId$i""/>"
        $links += "<Relationship Id=""rId$i"" Type=""$rel/worksheet"" Target=""worksheets/sheet$i.xml""/>"
        $types += "<Override PartName=""/xl/worksheets/sheet$i.xml"" ContentType=""${content}worksheet+xml""/>"
        foreach ($entry in $sheetNames.Split(';', [StringSplitOptions]::RemoveEmptyEntries)) {
            $key, $hidden, $formula = $entry.Split('|')
            $names += "<definedName name=""$key"" localSheetId=""$($i - 1)"" hidden=""$hidden"">$formula</definedName>"
        }
        if ($table) {
            $after += '<tableParts count="1"><tablePart r:id="rId1"/></tableParts>'
            $parts["xl/worksheets/_rels/sheet$i.xml.rels"] = "<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships""><Relationship Id=""rId1"" Type=""$rel/table"" Target=""../tables/table$i.xml""/></Relationships>"
            $parts["xl/tables/table$i.xml"] = $table
            $types += "<Override PartName=""/xl/tables/table$i.xml"" ContentType=""${content}table+xml""/>"
        }
        $parts["xl/worksheets/sheet$i.xml"] = "<worksheet xmlns=""$main"" xmlns:r=""$rel"">$before<sheetData>$rows</sheetData>$after</worksheet>"
    }
    $formats = (1..4 | ForEach-Object { "<numFmt numFmtId=""$(200 + $_)"" formatCode=""&quot;s$_&quot;0""/>" }) -join ''
    $xfs = (1..4 | ForEach-Object { "<xf numFmtId=""$(200 + $_)"" fontId=""0"" fillId=""0"" borderId=""0"" xfId=""0"" applyNumberFormat=""1""/>" }) -join ''
    $plain = '<xf numFmtId="0" fontId="0" fillId="0" borderId="0"'
    $parts['xl/styles.xml'] = "<styleSheet xmlns=""$main""><numFmts count=""4"">$formats</numFmts><fonts count=""1""><font><sz val=""11""/><name val=""Calibri""/></font></fonts><fills count=""2""><fill><patternFill patternType=""none""/></fill><fill><patternFill patternType=""gray125""/></fill></fills><borders count=""1""><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=""1"">$plain/></cellStyleXfs><cellXfs count=""5"">$plain xfId=""0""/>$xfs</cellXfs><cellStyles count=""1""><cellStyle name=""Normal"" xfId=""0"" builtinId=""0""/></cellStyles><dxfs count=""1""><dxf><font><color rgb=""FF9C0006""/></font></dxf></dxfs></styleSheet>"
    $links += "<Relationship Id=""rIdStyles"" Type=""$rel/styles"" Target=""styles.xml""/>"
    $parts['xl/_rels/workbook.xml.rels'] = "<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">$links</Relationships>"
    $parts['xl/workbook.xml'] = "<workbook xmlns=""$main"" xmlns:r=""$rel""><sheets>$sheets</sheets><definedNames>$names</definedNames></workbook>"
    $parts['_rels/.rels'] = "<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships""><Relationship Id=""rId1"" Type=""$rel/officeDocument"" Target=""xl/workbook.xml""/></Relationships>"
    $parts['[Content_Types].xml'] = "<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types""><Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/><Default Extension=""xml"" ContentType=""application/xml""/><Override PartName=""/xl/workbook.xml"" ContentType=""${content}sheet.main+xml""/><Override PartName=""/xl/styles.xml"" ContentType=""${content}styles+xml""/>$types</Types>"
    if ($Objects.Where({ $_[2].Contains(' cm="1"') })) {
        # The cells that Excel's formulas of today fill: cm="1" says so by way of this part.
        $parts['xl/metadata.xml'] = "<metadata xmlns=""$main"" xmlns:xda=""http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray""><metadataTypes count=""1""><metadataType name=""XLDAPR"" minSupportedVersion=""120000"" copy=""1"" pasteAll=""1"" pasteValues=""1"" merge=""1"" splitFirst=""1"" rowColShift=""1"" clearFormats=""1"" clearComments=""1"" assign=""1"" coerce=""1"" cellMeta=""1""/></metadataTypes><futureMetadata name=""XLDAPR"" count=""1""><bk><extLst><ext uri=""{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}""><xda:dynamicArrayProperties fDynamic=""1"" fCollapsed=""0""/></ext></extLst></bk></futureMetadata><cellMetadata count=""1""><bk><rc t=""1"" v=""0""/></bk></cellMetadata></metadata>"
        $parts['xl/_rels/workbook.xml.rels'] = $parts['xl/_rels/workbook.xml.rels'].Replace('</Relationships>', "<Relationship Id=""rIdMetadata"" Type=""$rel/sheetMetadata"" Target=""metadata.xml""/></Relationships>")
        $parts['[Content_Types].xml'] = $parts['[Content_Types].xml'].Replace('</Types>', "<Override PartName=""/xl/metadata.xml"" ContentType=""${content}sheetMetadata+xml""/></Types>")
    }
    Write-Package $Path $parts
}

function Read-Part {
    param($Zip, [string]$Name)
    $entry = $Zip.GetEntry($Name)
    if ($null -eq $entry) { return $null }
    $reader = [IO.StreamReader]::new($entry.Open())
    try { $xml = [xml]::new(); $xml.PreserveWhitespace = $true; $xml.LoadXml($reader.ReadToEnd()); , $xml } finally { $reader.Dispose() }
}

function Get-Summary {
    <# An element as "name(attribute=value,...){children}", the attributes in ordinal order and without those that say nothing of a place. #>
    param($Element, [string[]]$Styles)
    $leftOut = 'spans', 'dyDescent', 'uid', 'customFormat', 'count', 'manualBreakCount', 'tabSelected', 'workbookViewId', 't', 'bestFit', 'id', 'priority', 'dxfId', 'headerRowCount'
    $attributes = [Collections.Generic.List[string]]::new()
    foreach ($attribute in $Element.Attributes) {
        if ($attribute.Prefix -eq 'xmlns' -or $attribute.Name -eq 'xmlns') { continue }
        if ($attribute.LocalName -cin $leftOut -and -not ($Element.LocalName -ceq 'brk' -and $attribute.LocalName -ceq 'id')) { continue }
        $value = $attribute.Value
        if ($attribute.LocalName -cin 's', 'style') { $value = $Styles[[int]$value]; if ($value -eq '') { continue } }
        if ($attribute.LocalName -cin 'ht', 'width') { $value = [Math]::Round([double]::Parse($value, [Globalization.CultureInfo]::InvariantCulture)).ToString([Globalization.CultureInfo]::InvariantCulture) }
        $attributes.Add($attribute.LocalName + '=' + $value)
    }
    $attributes.Sort([StringComparer]::Ordinal)
    $children = foreach ($child in $Element.ChildNodes) { if ($child -is [Xml.XmlElement]) { Get-Summary $child $Styles } else { $child.Value } }
    $Element.LocalName + $(if ($attributes.Count) { '(' + ($attributes -join ',') + ')' }) + $(if ($children) { '{' + (@($children) -join ' ') + '}' })
}

function Read-StructureBook {
    <# The summary of every sheet of a saved workbook, by its name. #>
    param([string]$Path)
    $kept = 'sheetViews', 'cols', 'sheetData', 'protectedRanges', 'scenarios', 'autoFilter', 'sortState', 'mergeCells', 'conditionalFormatting', 'dataValidations', 'hyperlinks', 'rowBreaks', 'colBreaks', 'ignoredErrors'
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $styles = Read-Part $zip 'xl/styles.xml'
        $codes = @{}
        foreach ($format in $styles.GetElementsByTagName('numFmt', $main)) { $codes[$format.GetAttribute('numFmtId')] = $format.GetAttribute('formatCode').Trim('0').Trim('"') }
        $xfs = @(foreach ($xf in $styles.GetElementsByTagName('cellXfs', $main)[0].ChildNodes) { [string]$codes[$xf.GetAttribute('numFmtId')] })
        $book = Read-Part $zip 'xl/workbook.xml'
        $table = Read-Part $zip 'xl/sharedStrings.xml'   # none without a text
        $strings = @(if ($null -ne $table) { foreach ($item in $table.GetElementsByTagName('si', $main)) { $item.InnerText } })
        $answers = [ordered]@{}
        $index = 0
        foreach ($sheet in $book.GetElementsByTagName('sheet', $main)) {
            $index++
            $xml = Read-Part $zip "xl/worksheets/sheet$index.xml"
            foreach ($value in @($xml.GetElementsByTagName('v', $main))) { if ($value.ParentNode.GetAttribute('t') -ceq 's') { $value.InnerText = $strings[[int]$value.InnerText] } }
            $items = [Collections.Generic.List[string]]::new()
            foreach ($child in $xml.DocumentElement.ChildNodes) { if ($child.LocalName -cin $kept) { $items.Add((Get-Summary $child $xfs)) } }
            $links = Read-Part $zip "xl/worksheets/_rels/sheet$index.xml.rels"
            foreach ($link in @(if ($null -ne $links) { $links.DocumentElement.ChildNodes })) {
                if ($link.GetAttribute('Type').EndsWith('/table')) { $items.Add((Get-Summary (Read-Part $zip ('xl/' + $link.GetAttribute('Target').Substring(3))).DocumentElement $xfs)) }
            }
            foreach ($name in $book.GetElementsByTagName('definedName', $main)) {
                if ($name.GetAttribute('localSheetId') -eq "$($index - 1)") { $items.Add($name.GetAttribute('name') + '=' + $name.InnerText) }
            }
            $answers[$sheet.GetAttribute('name')] = $items -join ' '
        }
        $answers
    }
    finally { $zip.Dispose() }
}

function Read-Structure {
    <# What a shift, done on each sheet, makes of the workbook: lines of the output file. #>
    param($App, [string[]]$Shift, [string]$Base, [string]$Folder, [Collections.IDictionary]$Unshifted)
    $saved = Join-Path $Folder ("$($Shift[0])-$($Shift[1])".Replace(':', '-') + '.xlsx')
    $refused = @{}
    $workbook = $App.Workbooks.Open($Base)
    try {
        foreach ($sheet in @($workbook.Worksheets)) {
            if ($Shift[0] -ceq 'None') { continue }
            try { Invoke-Shift $workbook $Shift[0] $sheet.Range($Shift[1]) '' '' }
            catch {
                $cause = $_.Exception
                while ($null -ne $cause.InnerException) { $cause = $cause.InnerException }
                if ($cause.HResult -ne $CannotEnter) { throw }
                $refused[$sheet.Name] = $true
            }
        }
        $workbook.SaveAs($saved, 51)
    }
    finally { $workbook.Close($false) }
    $answers = Read-StructureBook $saved
    foreach ($name in $answers.Keys) {
        if ($Shift[0] -ceq 'None') { $Unshifted[$name] = $answers[$name] }
        $answer = $(if ($refused[$name]) { 'refused' } elseif ($Shift[0] -cne 'None' -and $answers[$name] -ceq $Unshifted[$name]) { 'same' } else { $answers[$name] })
        ($Shift[0], $Shift[1], $name, $answer) -join "`t"
    }
}

function Read-AllStructures {
    <# The lines of the output file of -Structure. #>
    param($App, [object[]]$Objects, [object[]]$Lines)
    $folder = Join-Path ([IO.Path]::GetTempPath()) ('excel-structure-' + [guid]::NewGuid().ToString('N'))
    [void](New-Item -ItemType Directory -Path $folder)
    try {
        $base = Join-Path $folder 'base.xlsx'
        Write-StructureBook $base $Objects
        $unshifted = @{}
        foreach ($line in $Lines) {
            Read-Structure $App $line $base $folder $unshifted
            [GC]::Collect()   # lets go of the objects of Excel
        }
    }
    finally { Remove-Item -LiteralPath $folder -Recurse -Force }
}

function Invoke-Edit {
    <# Does what a line of edits.tsv says. #>
    param($App, [string]$Kind, $Source, $Target)
    $paste = @{ Values = -4163; Formulas = -4123; Formats = -4122; Transposed = -4104 }
    switch ($Kind) {
        'Move' { [void]$Source.Cut($Target) }
        'Copy' { [void]$Source.Copy($Target) }
        'FillDown' { [void]$Source.FillDown() }
        'FillRight' { [void]$Source.FillRight() }
        'Fill' { [void]$Source.AutoFill($Target, 0) }
        { $paste.ContainsKey($_) } {
            [void]$Source.Copy()
            try { [void]$Target.PasteSpecial($paste[$Kind], -4142, $false, $Kind -ceq 'Transposed') } finally { $App.CutCopyMode = 0 }
        }
        default { throw 'an edit has no kind' }
    }
}

function Read-Copies {
    <# What an edit, done on each sheet, makes of the workbook: lines of the output file. #>
    param($App, [string[]]$Edit, [string]$Base, [string]$Saved, [int]$Count, [Collections.IDictionary]$Unedited, [string[]]$Dynamic)
    $kind, $cells, $other, $to = $Edit
    $refused = @{}
    $workbook = $App.Workbooks.Open($Base)
    try {
        for ($i = 1; $kind -cne 'None' -and $i -le $Count; $i++) {
            $sheet = $workbook.Worksheets.Item($i)
            # Excel ends itself when the script moves a cell with a formula that fills others to another sheet.
            if ($kind -ceq 'Move' -and $other -ceq '1' -and $sheet.Name -cin $Dynamic) { continue }
            try { Invoke-Edit $App $kind $sheet.Range($cells) $workbook.Worksheets.Item($i + $Count * [int]$other).Range($to) }
            catch {
                $cause = $_.Exception
                while ($null -ne $cause.InnerException) { $cause = $cause.InnerException }
                if ($cause.HResult -ne $CannotEnter) { throw }
                $refused[$sheet.Name] = $true
            }
        }
        $workbook.SaveAs($Saved, 51)
    }
    finally { $workbook.Close($false) }
    $answers = Read-StructureBook $Saved
    foreach ($name in $answers.Keys) {
        if ($kind -ceq 'None') { $Unedited[$name] = $answers[$name] }
        if ($kind -ceq 'Move' -and $other -ceq '1' -and ($name -creplace '^to_') -cin $Dynamic) { continue }
        if ($name.StartsWith('to_') -and ($other -ceq '0' -or $refused[$name.Substring(3)])) { continue }
        $answer = $(if ($refused[$name]) { 'refused' } elseif ($kind -cne 'None' -and $answers[$name] -ceq $Unedited[$name]) { 'same' } else { $answers[$name] })
        ($kind, $cells, $other, $to, $name, $answer) -join "`t"
    }
}

function Read-AllCopies {
    <# The lines of the output file of -Copies. #>
    param($App, [object[]]$Objects, [object[]]$Lines)
    $folder = Join-Path ([IO.Path]::GetTempPath()) ('excel-copies-' + [guid]::NewGuid().ToString('N'))
    [void](New-Item -ItemType Directory -Path $folder)
    try {
        $base = Join-Path $folder 'base.xlsx'
        Write-StructureBook $base @($Objects; $Objects | ForEach-Object { , @("to_$($_[0])", '', '', '', '', '') })
        $unedited = @{}
        $dynamic = @($Objects | Where-Object { $_[2].Contains(' cm="1"') } | ForEach-Object { $_[0] })
        $number = 0
        foreach ($line in $Lines) {
            $number++
            Read-Copies $App $line $base (Join-Path $folder "$number.xlsx") $Objects.Count $unedited $dynamic
            [GC]::Collect()   # lets go of the objects of Excel
        }
    }
    finally { Remove-Item -LiteralPath $folder -Recurse -Force }
}

function Set-SeriesCell {
    <# Puts what a case says of a cell into it. A text that Excel would take for something else goes in behind an apostrophe. #>
    param($Cell, [string]$Said)
    $kind, $text = $Said.Split(':', 2)
    switch -CaseSensitive ($kind) {
        'e' { }
        'b' { Set-ComProperty $Cell 'Value2' ($text -ceq 'TRUE') }
        'f' { Set-ComProperty $Cell 'Formula' "=$text" }
        't' {
            Set-ComProperty $Cell 'Value2' $text
            $now = Get-ComProperty $Cell 'Value2'
            if ($now -isnot [string] -or $now -cne $text) {
                [void]$Cell.Clear()
                Set-ComProperty $Cell 'Value2' "'$text"
            }
        }
        'n' {
            $number, $code = $text.Split('@', 2)
            if ($code) { Set-ComProperty $Cell 'NumberFormat' $code }
            Set-ComProperty $Cell 'Value2' ([double]::Parse($number, $invariant))
        }
        default { throw 'a cell of a case has no kind' }
    }
}

function Get-SeriesCell {
    <# A cell in the form of a case. #>
    param($Cell)
    if (Get-ComProperty $Cell 'HasFormula') { return 'f:' + ([string](Get-EnglishProperty $Cell 'Formula')).Substring(1) }
    $value = Get-ComProperty $Cell 'Value2'
    if ($value -is [double]) {
        $code = [string](Get-EnglishProperty $Cell 'NumberFormat')
        return 'n:' + $value.ToString('R', $invariant) + $(if ($code -cne 'General') { "@$code" })
    }
    if ($value -is [bool]) { return $(if ($value) { 'b:TRUE' } else { 'b:FALSE' }) }
    if ($value -is [string]) { return "t:$value" }
    if ($null -eq $value) { return 'e:' }
    "x:$($errorNames[$value])"
}

function Read-Series {
    <# Fills in what the fill handle makes of each case. Each has columns of its own, or rows. #>
    param($App, [object[]]$List)
    $workbook = $App.Workbooks.Add()
    try {
        $sheets = $workbook.Worksheets
        while ($sheets.Count -lt 2) { [void]$sheets.Add() }
        $line = 0
        foreach ($case in $List) {
            $line += 2   # with an empty one between two cases
            $first = $line
            $line += $case.Lanes.Count - 1
            $isDown = $case.Way -cin 'down', 'up'
            $cells = $sheets.Item($(if ($isDown) { 1 } else { 2 })).Cells
            $at = { param([int]$lane, [int]$place) if ($isDown) { $cells.Item(100 + $place, $first + $lane) } else { $cells.Item($first + $lane, 100 + $place) } }
            $last = $case.Lanes[0].Count - 1
            $end = $case.Lanes.Count - 1
            for ($lane = 0; $lane -le $end; $lane++) {
                for ($i = 0; $i -le $last; $i++) { Set-SeriesCell (& $at $lane $i) $case.Lanes[$lane][$i] }
            }
            $isBack = $case.Way -cin 'up', 'left'
            $sheet = $cells.Parent
            $source = $sheet.Range((& $at 0 0), (& $at $end $last))
            $target = $sheet.Range((& $at 0 $(if ($isBack) { - $case.Count } else { 0 })), (& $at $end $(if ($isBack) { $last } else { $last + $case.Count })))
            # xlFillDefault. Excel says no to a few cases, as when two times differ only in their days.
            try { [void]$source.AutoFill($target, 0) } catch { $case.Answer = 'refused'; continue }
            $case.Answer = @(for ($lane = 0; $lane -le $end; $lane++) {
                    @(for ($i = 1; $i -le $case.Count; $i++) { Get-SeriesCell (& $at $lane $(if ($isBack) { - $i } else { $last + $i })) }) -join '|'
                }) -join '||'
        }
    }
    finally { $workbook.Close($false) }
}

function Read-States {
    <# The list of a workbook: for each state the edit that led to it (none for the first), the order of the sheets, the cells by "sheet,row,column" and the merged ranges. #>
    param([string]$Path)
    $state = $null
    $edit = $null
    foreach ($line in [IO.File]::ReadAllLines($Path)) {
        if ($null -eq $state) { $state = @{ Edit = $edit; Order = ''; Cells = [Collections.Generic.Dictionary[string, string[]]]::new(); Merges = [Collections.Generic.HashSet[string]]::new() } }
        $cut = $line.Split("`t")
        switch -CaseSensitive ($cut[0]) {
            'cell' { if ($cut.Count -ne 7) { throw 'a line of a list is no cell' }; $state.Cells.Add("$($cut[1]),$($cut[2]),$($cut[3])", $cut[4..6]) }
            'merge' { [void]$state.Merges.Add("$($cut[1]),$($cut[2])") }
            'order' { $state.Order = $cut[1] }
            'end' { if (-not $state.Order) { throw 'a state of a list has no order of the sheets' }; [pscustomobject]$state; $state = $null }
            'edit' { if ($cut.Count -ne 7) { throw 'a line of a list is no edit' }; $edit = $cut[1..6]; $state.Edit = $edit }
            default { throw 'a line of a list has no kind' }
        }
    }
    if ($null -ne $state) { throw 'a list has no end' }
}

function Get-KindAndValue {
    <# What Range.Value2 gives for a cell, in the words of a list. #>
    param($Value)
    if ($null -eq $Value) { return 'x', '' }
    if ($Value -is [double]) { return 'n', $Value.ToString('R', $invariant) }
    if ($Value -is [string]) { return 't', $Value }
    if ($Value -is [bool]) { return 'b', $(if ($Value) { 'TRUE' } else { 'FALSE' }) }
    if ($Value -is [int]) { return 'e', $(if ($errorNames.ContainsKey($Value)) { $errorNames[$Value] } else { "$Value" }) }
    throw 'a value of Excel has no kind'
}

$script:compared = 0      # values that are the same
$script:notCompared = 0   # values that say nothing, of cells whose formulas are the same

function Compare-Cells {
    <# The places where a sheet of Excel is not as Sheets says. The arrays have the cells from a first row and column on; what is seen goes to $Seen. #>
    param([int]$Sheet, [int]$Row, [int]$Column, $Values, $Formulas, $Cells, $Seen)
    $v, $f = $Values, $Formulas
    if ($v -isnot [array]) { $v = [object[, ]]::new(1, 1); $v[0, 0] = $Values; $f = [object[, ]]::new(1, 1); $f[0, 0] = $Formulas }
    $firstRow, $firstColumn = $v.GetLowerBound(0), $v.GetLowerBound(1)
    for ($i = $firstRow; $i -le $v.GetUpperBound(0); $i++) {
        for ($j = $firstColumn; $j -le $v.GetUpperBound(1); $j++) {
            $kind, $value = Get-KindAndValue $v[$i, $j]
            $formula = [string]$f[$i, $j]
            # Excel shows the cells of a deleted sheet until the file is opened again, and saves "#REF!" alone.
            $formula = $(if ($formula.StartsWith('=')) { $formula.Substring(1) -creplace '#REF!\$?[A-Z]{1,3}\$?[0-9]+(:\$?[A-Z]{1,3}\$?[0-9]+)?', '#REF!' } else { '' })
            $place = "$Sheet,$($Row + $i - $firstRow),$($Column + $j - $firstColumn)"
            $expected = $null
            if (-not $Cells.TryGetValue($place, [ref]$expected)) {
                if ($kind -cne 'x' -or $formula) { "${place}: only in Excel" }
                continue
            }
            [void]$Seen.Add($place)
            if ($expected[2] -creplace '_xlfn\.(_xlws\.)?', '' -cne $formula) { "${place}: formula" }
            elseif ($expected[0] -ceq '?') { $script:notCompared++ }
            elseif ($expected[0] -cne $kind) { "${place}: kind of value" }
            elseif ($expected[1] -cne $value) { "${place}: value" }
            else { $script:compared++ }
        }
    }
}

function Get-Merges {
    <# The merged ranges that begin in a range, found by cutting it in halves: Excel says of a range only whether all, none or some of its cells are merged. #>
    param($Range, [Collections.Generic.HashSet[string]]$Found)
    $merged = Get-ComProperty $Range 'MergeCells'
    if ($merged -is [bool] -and -not $merged) { return }
    $rows, $columns = $Range.Rows.Count, $Range.Columns.Count
    if ($rows * $columns -eq 1) { [void]$Found.Add($Range.MergeArea.Address($false, $false)); return }
    $sheet = $Range.Worksheet
    $top, $left = $Range.Row, $Range.Column
    $halfRows = $(if ($rows -ge $columns) { $rows -shr 1 } else { $rows })
    $halfColumns = $(if ($rows -ge $columns) { $columns } else { $columns -shr 1 })
    Get-Merges $sheet.Range($sheet.Cells.Item($top, $left), $sheet.Cells.Item($top + $halfRows - 1, $left + $halfColumns - 1)) $Found
    $nextTop = $(if ($halfRows -lt $rows) { $top + $halfRows } else { $top })
    $nextLeft = $(if ($halfColumns -lt $columns) { $left + $halfColumns } else { $left })
    Get-Merges $sheet.Range($sheet.Cells.Item($nextTop, $nextLeft), $sheet.Cells.Item($top + $rows - 1, $left + $columns - 1)) $Found
}

function Compare-State {
    <# The places where a workbook of Excel is not as Sheets says. #>
    param($App, $Workbook, $State)
    if (-not (Wait-Calculated $App)) { throw 'Excel did not end its calculation' }
    if ((Get-SheetOrder $Workbook) -cne $State.Order) { 'the order of the sheets' }
    $seen = [Collections.Generic.HashSet[string]]::new()
    $merges = [Collections.Generic.HashSet[string]]::new()
    foreach ($number in 1..$Workbook.Worksheets.Count) {
        $sheet = $Workbook.Worksheets.Item($number)
        $used = $sheet.UsedRange
        Compare-Cells $number $used.Row $used.Column (Get-ComProperty $used 'Value2') (Get-EnglishArray $used 'Formula') $State.Cells $seen
        $found = [Collections.Generic.HashSet[string]]::new()
        Get-Merges $sheet.Range('A1', $used) $found
        foreach ($area in $found) { [void]$merges.Add("$number,$area") }
    }
    foreach ($place in $State.Cells.Keys) { if (-not $seen.Contains($place)) { "${place}: only in Sheets" } }
    foreach ($area in $merges) { if (-not $State.Merges.Contains($area)) { "${area}: merged only in Excel" } }
    foreach ($area in $State.Merges) { if (-not $merges.Contains($area)) { "${area}: merged only in Sheets" } }
}

function Invoke-ComparedSheetEdit {
    <# Adds, renames, deletes or moves a sheet as a line of a list says. #>
    param($App, $Workbook, [string]$Kind, [int]$At, [int]$To, [string]$Name)
    $missing = [Type]::Missing
    $sheets = $Workbook.Sheets
    switch -CaseSensitive ($Kind) {
        'AddSheet' {
            $sheet = $(if ($At -le $sheets.Count) { $sheets.Add($sheets.Item($At)) } else { $sheets.Add($missing, $sheets.Item($sheets.Count)) })
            Set-ComProperty $sheet 'Name' $Name
        }
        'RenameSheet' { Set-ComProperty $sheets.Item($At) 'Name' $Name }
        'DeleteSheet' { [void]$sheets.Item($At).Delete() }
        'MoveSheet' {
            # The place is counted without the sheet.
            $next = $(if ($To -ge $At) { $To + 1 } else { $To })
            if ($next -le $sheets.Count) { [void]$sheets.Item($At).Move($sheets.Item($next)) } else { [void]$sheets.Item($At).Move($missing, $sheets.Item($sheets.Count)) }
        }
    }
    [void]$App.Calculate()   # a hidden Excel leaves it pending after some of these
}

function Invoke-ComparedEdit {
    <# Does what a line of a list says. #>
    param($App, $Workbook, [string[]]$Edit)
    $kind, $number, $cells, $other, $to, $text = $Edit
    if ($kind -cmatch '^(Add|Rename|Delete|Move)Sheet$') { Invoke-ComparedSheetEdit $App $Workbook $kind ([int]$number) ([int]$other) $text; return }
    $sheet = $Workbook.Worksheets.Item([int]$number)
    $area = $sheet.Range($cells)
    $target = $null   # not "$(if ...)", which would take the range apart into its cells
    if ($to) { $target = $Workbook.Worksheets.Item([int]$other).Range($to) }
    switch -CaseSensitive ($kind) {
        { $_ -cin 'Enter', 'RenameHeader' } { Set-ComProperty $area 'Formula' $text }
        'Clear' { [void]$area.ClearContents() }
        'HideRows' { $area.EntireRow.Hidden = $true }
        'ShowRows' { $area.EntireRow.Hidden = $false }
        'HideColumns' { $area.EntireColumn.Hidden = $true }
        'MoveToOther' { Invoke-Edit $App 'Move' $area $target }
        'PasteText' {
            [Windows.Forms.Clipboard]::SetText($text.Replace('|', "`r`n").Replace(';', "`t"))
            try {
                # Excel sometimes does not see a text yet that has only just come into the clipboard, and says no as to an edit it does not take.
                for ($try = 1; ; $try++) {
                    try { [void]$sheet.Paste($area); break } catch { if ($try -eq 5) { throw }; Start-Sleep -Milliseconds 200 }
                }
            }
            finally { [Windows.Forms.Clipboard]::Clear() }
        }
        { $_ -cmatch '^(Insert|Delete)' } { Invoke-Shift $Workbook $kind $area '' '' }
        default { Invoke-Edit $App $kind $area $target }
    }
}

function Compare-Workbook {
    <# Does the edits of a list in Excel. Gives how many were the same and the places of the differences after the first edit that has some. #>
    param($App, [string]$List)
    $states = @(Read-States $List)
    $workbook = $App.Workbooks.Open([IO.Path]::ChangeExtension($List, '.xlsx'))
    try {
        for ($i = 0; $i -lt $states.Count; $i++) {
            $what = 'as opened'
            if ($i -gt 0) {
                $what = "edit $i ($($states[$i].Edit[0]))"
                try { Invoke-ComparedEdit $App $workbook $states[$i].Edit }
                catch {
                    $cause = $_.Exception
                    while ($null -ne $cause.InnerException) { $cause = $cause.InnerException }
                    if ($cause.HResult -ne $CannotEnter) { throw }
                    return [pscustomobject]@{ Same = $i - 1; Edits = $states.Count - 1; What = $what; Places = @('refused by Excel') }
                }
            }
            $places = @(Compare-State $App $workbook $states[$i])
            if ($places.Count -gt 0) { return [pscustomobject]@{ Same = [Math]::Max(0, $i - 1); Edits = $states.Count - 1; What = $what; Places = $places } }
        }
        [pscustomobject]@{ Same = $states.Count - 1; Edits = $states.Count - 1; What = ''; Places = @() }
    }
    finally { $workbook.Close($false) }
}

function Test-Done {
    <# Does something in Excel; $false when Excel does not take it. #>
    param([scriptblock]$Step)
    try { [void](& $Step); $true }
    catch {
        $cause = $_.Exception
        while ($null -ne $cause.InnerException) { $cause = $cause.InnerException }
        if ($cause.HResult -ne $CannotEnter) { throw }
        $false
    }
}

function Invoke-SheetStep {
    <# Does what the first three fields of a line of operations.tsv say; $false when Excel does not take it. #>
    param($Workbook, [string]$Kind, [string]$Sheet, [string]$Argument)
    $missing = [Type]::Missing
    $sheets = $Workbook.Sheets
    $where, $beside = $Argument.Split(' ', 2)
    $place = $(if ($where -cin 'before', 'after') { $sheets.Item($beside) } else { $null })
    switch -CaseSensitive ($Kind) {
        'none' { $true }
        'delete' { Test-Done { $sheets.Item($Sheet).Delete() } }
        'rename' { Test-Done { Set-ComProperty $sheets.Item($Sheet) 'Name' ([regex]::Replace($Argument, '<U\+([0-9A-F]{4})>', { param($found) [string][char][Convert]::ToInt32($found.Groups[1].Value, 16) })) } }   # <U+0009>: a character that no one sees
        'move' { Test-Done { if ($where -ceq 'before') { $sheets.Item($Sheet).Move($place) } else { $sheets.Item($Sheet).Move($missing, $place) } } }
        'add' {
            Test-Done {
                switch -CaseSensitive ($where) {
                    'before' { [void]$sheets.Add($place) }
                    'after' { [void]$sheets.Add($missing, $place) }
                    default {
                        [void]$sheets.Add()
                        if ($where -ceq 'again') { [void]$Workbook.ActiveSheet.Delete() }
                        if ($where) { [void]$sheets.Add() }
                    }
                }
            }
        }
        default { throw 'an operation has no kind' }
    }
}

function Get-SheetOrder {
    <# The sheets of a workbook as operations.tsv has them: "/" between them, "*" before the active one, "(hidden)", "{chart sheet}". #>
    param($Workbook)
    $active = $Workbook.ActiveSheet.Name
    @(foreach ($sheet in @($Workbook.Sheets)) {
            $name = [string]$sheet.Name
            $text = $(if ($sheet.Type -ne -4167) { "{$name}" } else { $name })   # xlWorksheet
            if ($sheet.Visible -ne -1) { $text = "($text)" }
            $(if ($name -ceq $active) { '*' }) + $text
        }) -join '/'
}

function New-LayoutBook {
    <# A workbook with the sheets that an order says, saved and opened again, so that Excel does not remember how it was made. #>
    param($App, [string]$Order, [string]$Path)
    $missing = [Type]::Missing
    $workbook = $App.Workbooks.Add(-4167)   # with one sheet
    $active = $null
    $items = $Order.Split('/')
    $first = $workbook.Sheets.Item(1)
    $first.Name = 'to delete'
    foreach ($item in $items) {
        $name = $item.Trim('*', '(', ')', '{', '}')
        $last = $workbook.Sheets.Item($workbook.Sheets.Count)
        $sheet = $(if ($item.Contains('{')) { $workbook.Charts.Add() } else { $workbook.Sheets.Add($missing, $last) })
        if ($item.Contains('{')) { [void]$sheet.Move($missing, $last) }   # "Add" puts a chart sheet before the one it is told to come after
        if ($sheet.Name -cne $name) { $sheet.Name = $name }
        if ($item.Contains('*')) { $active = $name }
    }
    [void]$first.Delete()
    [void]$workbook.Sheets.Item($active).Select()
    foreach ($item in $items) { if ($item.Contains('(')) { $workbook.Sheets.Item($item.Trim('(', ')')).Visible = 0 } }
    $workbook.SaveAs($Path, 51)
    $workbook.Close($false)
    $App.Workbooks.Open($Path)
}

function Format-Hidden {
    <# A name with the characters that no one sees as their codes. #>
    param([string]$Name)
    [regex]::Replace($Name, '[\p{Cc}\uD800-\uDFFF\u00A0\uFEFF\uFFF0-\uFFFF]', { param($found) '<U+{0:X4}>' -f [int]$found.Value[0] }).Replace('<U+D83D><U+DE00>', [string][char]0xD83D + [char]0xDE00)
}

function Read-SheetOrder {
    <# What an operation makes of the order of the sheets: a line of the output file. #>
    param($App, [string[]]$Line, [string]$Set, [string]$Path)
    $kind, $sheet, $argument = $Line[0..2]
    $workbook = New-LayoutBook $App $Line[4] $Path
    try {
        if ($Set -ceq 'protected') { [void]$workbook.Protect([Type]::Missing, $true) }
        if ($Set -ceq 'shared') {
            $workbook.SaveAs($Path.Replace('.xlsx', '-shared.xlsx'), 51, [Type]::Missing, [Type]::Missing, [Type]::Missing, [Type]::Missing, 2)   # xlShared
            if (-not $workbook.MultiUserEditing) { throw 'Excel did not share the workbook' }
        }
        $before = Get-SheetOrder $workbook
        $done = Invoke-SheetStep $workbook $kind $sheet $argument
        if ($Set -ceq 'names') {
            $case = "$kind/$sheet//names"
            if (-not $done) { return $case, 'refused', $argument, 'refused' -join "`t" }
            $at = @($Line[4].Split('/') | ForEach-Object { $_.Trim('*') }).IndexOf($sheet) + 1
            $name = Format-Hidden $workbook.Sheets.Item($at).Name
            $workbook.SaveCopyAs($Path.Replace('.xlsx', '-saved.xlsx'))
            $zip = [IO.Compression.ZipFile]::OpenRead($Path.Replace('.xlsx', '-saved.xlsx'))
            try { $reader = [IO.StreamReader]::new($zip.GetEntry('xl/workbook.xml').Open()); $text = $reader.ReadToEnd() } finally { $zip.Dispose() }
            $saved = Format-Hidden ([regex]::Matches($text, '<sheet [^>]*?name="([^"]*)"')[$at - 1].Groups[1].Value)   # no XML reader: not all of these names can be read
            $case, 'refused', $argument, $name -join "`t"
            if ($saved -cne $name) { $case, 'xml', $argument, $saved -join "`t" }
        }
        else { "$kind/$sheet/$argument/$Set", $(if ($done) { 'order' } else { 'refused' }), $before, $(if ($done) { Get-SheetOrder $workbook } else { 'refused' }) -join "`t" }
    }
    finally { $workbook.Close($false) }
}

function Get-FileFormulas {
    <# The formulas of a saved workbook as the file has them: the names by "name", the cells by "sheet!cell". #>
    param([string]$Path)
    $found = @{}
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $book = Read-Part $zip 'xl/workbook.xml'
        foreach ($name in $book.GetElementsByTagName('definedName', $main)) { $found[$name.GetAttribute('name')] = $name.InnerText }
        foreach ($sheet in (Get-SheetParts $zip $book)) {
            foreach ($formula in (Read-Part $zip $sheet.Part).GetElementsByTagName('f', $main)) { $found["$($sheet.Name)!$($formula.ParentNode.GetAttribute('r'))"] = $formula.InnerText }
        }
    }
    finally { $zip.Dispose() }
    $found
}

function Get-SheetParts {
    <# The names, ids and parts of the sheets of a saved workbook, in their order. #>
    param($Zip, $Book)
    $targets = @{}
    foreach ($link in (Read-Part $Zip 'xl/_rels/workbook.xml.rels').DocumentElement.ChildNodes) { $targets[$link.GetAttribute('Id')] = 'xl/' + $link.GetAttribute('Target') }
    foreach ($sheet in $Book.GetElementsByTagName('sheet', $main)) {
        $id = $sheet.GetAttribute('id', $rel)
        [pscustomobject]@{ Name = $sheet.GetAttribute('name'); Id = $sheet.GetAttribute('sheetId'); Link = $id; Part = $targets[$id] }
    }
}

function Read-SheetFormulas {
    <# What an operation makes of the formulas of its sets: lines of the output file. #>
    param($App, [string[]]$Line, [string[]]$Sets, [object[]]$Formulas, [string]$Folder, $Other)
    $kind, $sheetName, $argument = $Line[0..2]
    $workbook = $App.Workbooks.Add(-4167)
    try {
        $sheets = $workbook.Sheets
        $value = 1
        $objects = @{}
        foreach ($name in 'Data', 'Home', 'A', 'B', 'C', 'Last', 'My Sheet', "O'Brien", '1999') {
            $sheet = $(if ($value -eq 1) { $sheets.Item(1) } else { $sheets.Add([Type]::Missing, $sheets.Item($sheets.Count)) })
            $sheet.Name = $name
            Set-CellValue $sheet.Range('A1') ([double]$value)   # a power of two for each, so a sum says which sheets are in it
            $objects[$name] = $sheet
            $value *= 2
        }
        $data, $home_ = $objects['Data'], $objects['Home']
        Set-ComProperty $data.Range('C5') 'Formula2' '=SEQUENCE(3)'
        Set-CellValue $data.Range('K1') 'h1'
        Set-CellValue $data.Range('K2') ([double]1)
        $data.ListObjects.Add(1, $data.Range('K1:K2'), [Type]::Missing, 1).Name = 'Table_D'
        [void]$data.Names.Add('local_name', '=Data!$A$1')
        [void]$workbook.Names.Add('global_name', '=Data!$A$1')
        $places = [Collections.Generic.List[object]]::new()
        $refused = [Collections.Generic.List[string]]::new()
        $row = 201
        foreach ($formula in $Formulas) {
            if ($formula[0] -cnotin $Sets) { continue }
            $place = @{ Set = $formula[0]; Kind = $formula[1]; Row = $row; Sheet = $(if ($formula[1] -ceq 'self') { $data } else { $home_ }); Column = 10 }
            $text = '=' + $formula[2]
            if ($place.Kind -cin 'name', 'localname') {
                [void]$App.Goto($home_.Range('A1'))
                $place.Name = "probed_$row"
                $place.Names = $workbook.Names   # not "$(if ...)", which would take the names apart
                if ($place.Kind -ceq 'localname') { $place.Names = $home_.Names }
                # A name takes its formula only in the language of the user, and a cell translates it.
                $cell = $home_.Cells.Item($row, 30)
                $isTaken = (Test-Done { Set-ComProperty $cell 'Formula2' $text }) -and (Test-Done { $place.Names.Add($place.Name, $cell.Formula2Local) })
                [void]$cell.Clear()
            }
            else {
                $property = $(switch ($place.Kind) { 'plain' { 'Formula' } 'array' { 'FormulaArray' } default { 'Formula2' } })
                $isTaken = Test-Done { Set-ComProperty $place.Sheet.Cells.Item($row, 10) $property $text }
            }
            if (-not $isTaken) { $refused.Add("$($place.Kind): $($formula[2])") }
            $places.Add($place)
            $row += 10   # room for what a formula fills
        }
        if ($refused.Count) { throw "Excel does not take $($refused -join '; ')" }
        $read = {
            param([string]$Path)
            [void]$App.Calculate()   # a hidden Excel leaves it pending after some operations
            if (-not (Wait-Calculated $App 60)) { throw 'Excel did not end its calculation' }
            $workbook.SaveCopyAs($Path)
            $file = Get-FileFormulas $Path
            [void]$App.Goto($home_.Range('A1'))
            foreach ($place in $places) {
                $cell = $place.Sheet.Cells.Item($place.Row, 10)
                $value = ''
                if ($place.Name) { $shown, $saved = (Get-EnglishProperty $place.Names.Item($place.Name) 'RefersTo'), $file[$place.Name] }
                else {
                    $shown, $saved = (Get-EnglishProperty $cell 'Formula2'), $file["$($place.Sheet.Name)!J$($place.Row)"]
                    $value = (Get-KindAndValue (Get-ComProperty $cell 'Value2')) -join ' '
                }
                [pscustomobject]@{ Shown = ([string]$shown).Substring(1); Saved = $saved; Value = $value }
            }
        }
        $before = @(& $read (Join-Path $Folder 'before.xlsx'))
        if (-not (Invoke-SheetStep $workbook $kind $sheetName $argument)) { return "$kind/$sheetName/$argument/formulas", 'refused', '', 'refused' -join "`t" }
        $after = @(& $read (Join-Path $Folder 'after.xlsx'))
        for ($i = 0; $i -lt $places.Count; $i++) {
            $case = "$kind/$sheetName/$argument/$($places[$i].Set) $($places[$i].Kind)"
            $case, $(if ($places[$i].Name) { 'name' } else { 'formula' }), $before[$i].Saved, $after[$i].Saved -join "`t"
            if ($before[$i].Shown -cne $before[$i].Saved -or $after[$i].Shown -cne $after[$i].Saved) { $case, 'shown', $before[$i].Shown, $after[$i].Shown -join "`t" }
            if (-not $places[$i].Name -and $places[$i].Set -cin 'span', 'text') { $case, 'value', $before[$i].Value, $after[$i].Value -join "`t" }
        }
    }
    finally {
        $workbook.Close($false)
        Remove-Item (Join-Path $Folder '*') -Include 'before.xlsx', 'after.xlsx'
    }
}

function Write-SheetsBook {
    <# The workbook of the set "file": made by hand, so that the ids are not in the order of the sheets and Excel has not chosen the form of anything. #>
    param([string]$Path)
    $content = 'application/vnd.openxmlformats-officedocument.'
    $links = 'http://schemas.openxmlformats.org/package/2006/relationships'
    $sheet = "<worksheet xmlns=""$main"" xmlns:r=""$rel"">"
    $drawing = 'http://schemas.openxmlformats.org/drawingml/2006'
    $anchor = { param([int]$row) "<xdr:twoCellAnchor><xdr:from><xdr:col>6</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>$row</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>10</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>$($row + 9)</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>" }
    $tableOf = { param([int]$id, [string]$name, [string]$ref, [string]$column) "<table xmlns=""$main"" id=""$id"" name=""$name"" displayName=""$name"" ref=""$ref"" totalsRowShown=""0""><tableColumns count=""1""><tableColumn id=""1"" name=""h1""$column</tableColumns></table>" }
    $sheetTypes = (1..4 | ForEach-Object { "<Override PartName=""/xl/worksheets/sheet$_.xml"" ContentType=""${content}spreadsheetml.worksheet+xml""/>" }) -join ''
    $parts = [ordered]@{
        '[Content_Types].xml' = "<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types""><Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/><Default Extension=""xml"" ContentType=""application/xml""/><Override PartName=""/xl/workbook.xml"" ContentType=""${content}spreadsheetml.sheet.main+xml""/><Override PartName=""/xl/styles.xml"" ContentType=""${content}spreadsheetml.styles+xml""/>$sheetTypes<Override PartName=""/xl/tables/table1.xml"" ContentType=""${content}spreadsheetml.table+xml""/><Override PartName=""/xl/tables/table2.xml"" ContentType=""${content}spreadsheetml.table+xml""/><Override PartName=""/xl/drawings/drawing1.xml"" ContentType=""${content}drawing+xml""/><Override PartName=""/xl/charts/chart1.xml"" ContentType=""${content}drawingml.chart+xml""/></Types>"
        '_rels/.rels' = "<Relationships xmlns=""$links""><Relationship Id=""rId1"" Type=""$rel/officeDocument"" Target=""xl/workbook.xml""/></Relationships>"
        'xl/workbook.xml' = "<workbook xmlns=""$main"" xmlns:r=""$rel""><bookViews><workbookView firstSheet=""1"" activeTab=""1""/></bookViews><sheets><sheet name=""Data"" sheetId=""3"" r:id=""rId7""/><sheet name=""Home"" sheetId=""5"" r:id=""rId2""/><sheet name=""Hidden"" sheetId=""9"" state=""hidden"" r:id=""rId3""/><sheet name=""Last"" sheetId=""12"" r:id=""rId9""/></sheets><definedNames><definedName name=""_xlnm.Print_Area"" localSheetId=""3"">Last!`$A`$1:`$B`$2</definedName><definedName name=""_xlnm.Print_Titles"" localSheetId=""0"">Data!`$A:`$B,Data!`$1:`$1</definedName><definedName name=""g_data"">Data!`$A`$1:`$A`$3</definedName><definedName name=""g_areas"">Data!`$A`$1:`$A`$2,Last!`$B`$1</definedName><definedName name=""g_last"">Last!`$A`$1</definedName><definedName name=""l_data"" localSheetId=""0"">Data!`$A`$1</definedName><definedName name=""l_unused"" localSheetId=""0"">Data!`$A`$2</definedName><definedName name=""both"">Last!`$A`$1</definedName><definedName name=""both"" localSheetId=""0"">Data!`$A`$2</definedName><definedName name=""l_hidden"" localSheetId=""2"">Hidden!`$A`$1</definedName><definedName name=""l_home"" localSheetId=""1"">Data!`$B`$1</definedName></definedNames></workbook>"
        'xl/_rels/workbook.xml.rels' = "<Relationships xmlns=""$links""><Relationship Id=""rId7"" Type=""$rel/worksheet"" Target=""worksheets/sheet1.xml""/><Relationship Id=""rId2"" Type=""$rel/worksheet"" Target=""worksheets/sheet2.xml""/><Relationship Id=""rId3"" Type=""$rel/worksheet"" Target=""worksheets/sheet3.xml""/><Relationship Id=""rId9"" Type=""$rel/worksheet"" Target=""worksheets/sheet4.xml""/><Relationship Id=""rId1"" Type=""$rel/styles"" Target=""styles.xml""/></Relationships>"
        'xl/styles.xml' = "<styleSheet xmlns=""$main""><fonts count=""1""><font><sz val=""11""/><name val=""Calibri""/></font></fonts><fills count=""2""><fill><patternFill patternType=""none""/></fill><fill><patternFill patternType=""gray125""/></fill></fills><borders count=""1""><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=""1""><xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0""/></cellStyleXfs><cellXfs count=""1""><xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0"" xfId=""0""/></cellXfs><cellStyles count=""1""><cellStyle name=""Normal"" xfId=""0"" builtinId=""0""/></cellStyles><dxfs count=""1""><dxf><font><color rgb=""FF9C0006""/></font></dxf></dxfs></styleSheet>"
        'xl/worksheets/sheet1.xml' = "$sheet<sheetData><row r=""1""><c r=""A1""><v>1</v></c><c r=""B1"" t=""inlineStr""><is><t>markerone</t></is></c><c r=""D1"" t=""inlineStr""><is><t>h1</t></is></c></row><row r=""2""><c r=""A2""><v>2</v></c><c r=""B2"" t=""inlineStr""><is><t>markertwo</t></is></c><c r=""D2""><v>4</v></c></row><row r=""3""><c r=""A3""><v>3</v></c></row></sheetData><tableParts count=""1""><tablePart r:id=""rId1""/></tableParts></worksheet>"
        'xl/worksheets/_rels/sheet1.xml.rels' = "<Relationships xmlns=""$links""><Relationship Id=""rId1"" Type=""$rel/table"" Target=""../tables/table1.xml""/></Relationships>"
        'xl/tables/table1.xml' = (& $tableOf 1 'Table_D' 'D1:D2' '/>')
        'xl/worksheets/sheet2.xml' = "$sheet<sheetData><row r=""1""><c r=""A1""><f>Data!A1</f><v>1</v></c><c r=""E1"" t=""inlineStr""><is><t>h1</t></is></c></row><row r=""2""><c r=""A2""><f>SUM(Table_D[h1])</f><v>4</v></c><c r=""E2""><f>Data!`$A`$1+1</f><v>2</v></c></row><row r=""3""><c r=""A3""><f>Data!l_data</f><v>1</v></c></row><row r=""4""><c r=""A4""><f>Data!both</f><v>2</v></c></row></sheetData><conditionalFormatting sqref=""B1:B3""><cfRule type=""expression"" dxfId=""0"" priority=""1""><formula>Data!`$A`$1&gt;1</formula></cfRule></conditionalFormatting><conditionalFormatting sqref=""C1:C3""><cfRule type=""cellIs"" dxfId=""0"" priority=""2"" operator=""greaterThan""><formula>SUM(Data!`$A`$1:`$A`$3)</formula></cfRule></conditionalFormatting><dataValidations count=""2""><dataValidation type=""list"" allowBlank=""1"" sqref=""B5""><formula1>Data!`$A`$1:`$A`$3</formula1></dataValidation><dataValidation type=""custom"" allowBlank=""1"" sqref=""B6""><formula1>Data!`$A`$1&gt;1</formula1></dataValidation></dataValidations><hyperlinks><hyperlink ref=""C10"" location=""Data!A1"" display=""Data!A1""/><hyperlink ref=""C11"" location=""'Data'!A1:B2"" display=""a""/><hyperlink ref=""C12"" location=""g_data"" display=""b""/><hyperlink ref=""C13"" location=""Last!A1"" display=""c""/></hyperlinks><drawing r:id=""rId2""/><tableParts count=""1""><tablePart r:id=""rId1""/></tableParts></worksheet>"
        'xl/worksheets/_rels/sheet2.xml.rels' = "<Relationships xmlns=""$links""><Relationship Id=""rId1"" Type=""$rel/table"" Target=""../tables/table2.xml""/><Relationship Id=""rId2"" Type=""$rel/drawing"" Target=""../drawings/drawing1.xml""/></Relationships>"
        'xl/tables/table2.xml' = (& $tableOf 2 'Table_H' 'E1:E2' '><calculatedColumnFormula>Data!$A$1+1</calculatedColumnFormula></tableColumn>')
        'xl/drawings/drawing1.xml' = "<xdr:wsDr xmlns:xdr=""$drawing/spreadsheetDrawing"" xmlns:a=""$drawing/main"">$(& $anchor 0)<xdr:graphicFrame macro=""""><xdr:nvGraphicFramePr><xdr:cNvPr id=""2"" name=""Chart 1""/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr><xdr:xfrm><a:off x=""0"" y=""0""/><a:ext cx=""0"" cy=""0""/></xdr:xfrm><a:graphic><a:graphicData uri=""$drawing/chart""><c:chart xmlns:c=""$drawing/chart"" xmlns:r=""$rel"" r:id=""rId1""/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor>$(& $anchor 12)<xdr:sp macro="""" textlink=""Data!`$B`$1""><xdr:nvSpPr><xdr:cNvPr id=""3"" name=""Box 1""/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x=""0"" y=""0""/><a:ext cx=""900000"" cy=""900000""/></a:xfrm><a:prstGeom prst=""rect""><a:avLst/></a:prstGeom></xdr:spPr><xdr:txBody><a:bodyPr/><a:lstStyle/><a:p><a:fld id=""{5C3A1F3B-0B5B-4E0B-9C43-2B8C1B1D7A10}"" type=""TxLink""><a:rPr lang=""en-US""/><a:t>markerone</a:t></a:fld></a:p></xdr:txBody></xdr:sp><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>"
        'xl/drawings/_rels/drawing1.xml.rels' = "<Relationships xmlns=""$links""><Relationship Id=""rId1"" Type=""$rel/chart"" Target=""../charts/chart1.xml""/></Relationships>"
        'xl/charts/chart1.xml' = "<c:chartSpace xmlns:c=""$drawing/chart"" xmlns:a=""$drawing/main""><c:chart><c:plotArea><c:layout/><c:barChart><c:barDir val=""col""/><c:grouping val=""clustered""/><c:ser><c:idx val=""0""/><c:order val=""0""/><c:tx><c:strRef><c:f>Data!`$B`$1</c:f><c:strCache><c:ptCount val=""1""/><c:pt idx=""0""><c:v>markerone</c:v></c:pt></c:strCache></c:strRef></c:tx><c:val><c:numRef><c:f>Data!`$A`$1:`$A`$3</c:f><c:numCache><c:formatCode>General</c:formatCode><c:ptCount val=""3""/><c:pt idx=""0""><c:v>1</c:v></c:pt><c:pt idx=""1""><c:v>2</c:v></c:pt><c:pt idx=""2""><c:v>3</c:v></c:pt></c:numCache></c:numRef></c:val></c:ser><c:ser><c:idx val=""1""/><c:order val=""1""/><c:val><c:numRef><c:f>(Data!`$A`$1,Last!`$A`$1)</c:f></c:numRef></c:val></c:ser><c:ser><c:idx val=""2""/><c:order val=""2""/><c:val><c:numRef><c:f>g_sheet</c:f></c:numRef></c:val></c:ser><c:axId val=""1""/><c:axId val=""2""/></c:barChart><c:catAx><c:axId val=""1""/><c:scaling><c:orientation val=""minMax""/></c:scaling><c:axPos val=""b""/><c:crossAx val=""2""/></c:catAx><c:valAx><c:axId val=""2""/><c:scaling><c:orientation val=""minMax""/></c:scaling><c:axPos val=""l""/><c:crossAx val=""1""/></c:valAx></c:plotArea></c:chart></c:chartSpace>".Replace('g_sheet', 'Last!g_data')
        'xl/worksheets/sheet3.xml' = "$sheet<sheetData><row r=""1""><c r=""A1""><v>8</v></c></row></sheetData></worksheet>"
        'xl/worksheets/sheet4.xml' = "$sheet<sheetData><row r=""1""><c r=""A1""><v>16</v></c></row></sheetData></worksheet>"
    }
    Write-Package $Path $parts
}

function Read-SheetsFile {
    <# What a saved workbook says of its sheets: "what", "where" and a text, for each thing that is looked at. #>
    param([string]$Path)
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $book = Read-Part $zip 'xl/workbook.xml'
        foreach ($name in 'bookViews', 'sheets', 'definedNames', 'customWorkbookViews') {
            $element = $book.GetElementsByTagName($name, $main)[0]
            if ($null -eq $element) { continue }
            foreach ($view in @($element.ChildNodes)) { foreach ($size in 'xWindow', 'yWindow', 'windowWidth', 'windowHeight', 'tabRatio', 'guid') { [void]$view.Attributes.RemoveNamedItem($size) } }
            , ('xml', $name, (Get-Summary $element @()))
        }
        $sheets = @(Get-SheetParts $zip $book)
        , ('xml', 'parts', (($sheets | ForEach-Object { "$($_.Name)=$($_.Link):$($_.Part)" }) -join ' '))
        , ('xml', 'package', ((@($zip.Entries | ForEach-Object { $_.FullName }) | Sort-Object) -join ' '))
        $app = Read-Part $zip 'docProps/app.xml'
        , ('xml', 'app', (@(foreach ($name in 'HeadingPairs', 'TitlesOfParts') { '[' + (@($app.GetElementsByTagName('*') | Where-Object { $_.LocalName -cin 'lpstr', 'i4' -and $_.SelectSingleNode("ancestor::*[local-name()='$name']") } | ForEach-Object { $_.InnerText }) -join '|') + ']' }) -join ' '))
        foreach ($sheet in $sheets) {
            $xml = Read-Part $zip $sheet.Part
            $all = @($xml.GetElementsByTagName('*'))
            $code = $all.Where({ $_.LocalName -ceq 'sheetPr' -and $_.GetAttribute('codeName') })
            if ($code) { , ('xml', "codeName of sheet $($sheet.Id)", $code[0].GetAttribute('codeName')) }
            $views = $all.Where({ $_.LocalName -ceq 'customSheetView' })
            if ($views) { , ('xml', "customSheetViews of sheet $($sheet.Id)", "$($views.Count)") }
            if ($sheet.Id -cne '5') { continue }
            foreach ($kind in @(('rule', 'conditionalFormatting'), ('validation', 'dataValidation'), ('link', 'hyperlink'))) {
                $elements = $all.Where({ $_.LocalName -ceq $kind[1] })
                if ($elements) { , ($kind[0], $kind[1], (@($elements | ForEach-Object { $(if ($_.NamespaceURI -cne $main) { 'x14:' }) + (Get-Summary $_ @()) }) -join ' ')) }
            }
            $formulas = @($all.Where({ $_.LocalName -ceq 'f' }))
            if ($formulas) { , ('xml', 'cells', (@($formulas | ForEach-Object { "$($_.ParentNode.GetAttribute('r'))=$($_.InnerText){$($_.ParentNode.GetAttribute('t')) $($_.NextSibling.InnerText)}" }) -join ' ')) }
        }
        foreach ($entry in @($zip.Entries | Sort-Object FullName)) {
            if ($entry.FullName -cmatch '^xl/tables/' ) {
                $table = Read-Part $zip $entry.FullName
                $columns = @($table.GetElementsByTagName('calculatedColumnFormula'))
                if ($columns) { , ('xml', 'calculatedColumnFormula', $columns[0].InnerText) }
            }
            if ($entry.FullName -cmatch '^xl/drawings/drawing' ) {
                foreach ($shape in (Read-Part $zip $entry.FullName).GetElementsByTagName('*')) { if ($shape.LocalName -ceq 'sp') { , ('xml', 'textlink', "$($shape.GetAttribute('textlink')){$($shape.InnerText)}") } }
            }
            if ($entry.FullName -cmatch '^xl/charts/chart\d' ) {
                $number = 0
                foreach ($formula in @((Read-Part $zip $entry.FullName).GetElementsByTagName('*') | Where-Object { $_.LocalName -ceq 'f' })) {
                    $number++
                    $cache = @($formula.ParentNode.GetElementsByTagName('*') | Where-Object { $_.LocalName -ceq 'v' } | ForEach-Object { $_.InnerText })
                    , ('series', "reference $number", "$($formula.InnerText){$($cache -join ' ')}")
                }
            }
        }
        foreach ($marker in 'markerone', 'markertwo') {
            $holders = foreach ($entry in @($zip.Entries | Sort-Object FullName)) {
                $reader = [IO.StreamReader]::new($entry.Open())
                try { if ($reader.ReadToEnd().Contains($marker)) { $entry.FullName } } finally { $reader.Dispose() }
            }
            if ($holders) { , ('xml', "parts with $marker", ($holders -join ' ')) }
        }
        $project = $zip.GetEntry('xl/vbaProject.bin')
        if ($null -ne $project) {
            $reader = [IO.StreamReader]::new($project.Open(), [Text.Encoding]::Latin1)
            try { , ('xml', 'modules', (@([regex]::Matches($reader.ReadToEnd(), '(?:Document|Module)=\w+') | ForEach-Object { $_.Value }) -join ' ')) } finally { $reader.Dispose() }
        }
    }
    finally { $zip.Dispose() }
}

function Read-SheetsSave {
    <# What Excel saves after an operation, beside what it saves without one: lines of the output file. #>
    param($App, [string[]]$Line, [string]$Set, [string]$Base, [string]$Saved, [Collections.IDictionary]$Plain)
    $read = {
        param([string[]]$Step)
        $workbook = $(if ($Set -ceq 'views') { New-LayoutBook $App $Line[4] $Base } else { $App.Workbooks.Open($Base) })
        try {
            if ($Set -ceq 'views') { [void]$workbook.CustomViews.Add('view_1') }
            if (-not (Invoke-SheetStep $workbook $Step[0] $Step[1] $Step[2])) { throw "Excel does not take $($Step -join ' ')" }
            $workbook.SaveAs($Saved, $workbook.FileFormat)
        }
        finally { $workbook.Close($false) }
        $answers = [ordered]@{}
        foreach ($item in @(Read-SheetsFile $Saved)) { $answers["$($item[0])`t$($item[1])"] = $item[2] }
        Remove-Item -LiteralPath $Saved
        $answers
    }
    if (-not $Plain.Contains($Set)) { $Plain[$Set] = & $read 'none', '', '' }
    $before = $Plain[$Set]
    $after = & $read $Line[0..2]
    foreach ($key in @(@($before.Keys) + @($after.Keys) | Select-Object -Unique)) {
        $what, $where = $key.Split("`t")
        "$($Line[0])/$($Line[1])/$($Line[2])/$Set $where", $what, $(if ($before.Contains($key)) { $before[$key] } else { 'none' }), $(if ($after.Contains($key)) { $after[$key] } else { 'none' }) -join "`t"
    }
}

function Read-AllSheets {
    <# The lines of the output file of -Sheets. #>
    param($App, [object[]]$Formulas, [object[]]$Lines)
    $folder = Join-Path ([IO.Path]::GetTempPath()) ('excel-sheets-' + [guid]::NewGuid().ToString('N'))
    [void](New-Item -ItemType Directory -Path $folder)
    $other = $null
    try {
        $base = Join-Path $folder 'base.xlsx'
        Write-SheetsBook $base
        $macros = Join-Path $folder 'macros.xlsm'
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../testdata/sheets-corpus/poi-45431/poi-45431.xlsm') -Destination $macros
        $other = New-LayoutBook $App '*Data' (Join-Path $folder 'other.xlsx')   # stays open, so that Excel shows no path in front of its name
        $plain = @{}
        $sets = @($Formulas | ForEach-Object { $_[0] } | Select-Object -Unique)
        $number = 0
        foreach ($line in $Lines) {
            $asked = $line[3].Split(',')
            $formulaSets = @($asked | Where-Object { $_ -cin $sets })
            if ($formulaSets) { Read-SheetFormulas $App $line $formulaSets $Formulas $folder }
            foreach ($set in $asked) {
                $number++
                switch -CaseSensitive ($set) {
                    { $_ -cin $sets } { }
                    { $_ -cin 'order', 'protected', 'shared', 'names' } { Read-SheetOrder $App $line $set (Join-Path $folder "$number.xlsx") }
                    'file' { Read-SheetsSave $App $line $set $base (Join-Path $folder 'saved.xlsx') $plain }
                    'macros' { Read-SheetsSave $App $line $set $macros (Join-Path $folder 'saved.xlsm') $plain }
                    'views' { Read-SheetsSave $App $line $set (Join-Path $folder "$number.xlsx") (Join-Path $folder 'saved.xlsx') $plain }
                    default { throw 'an operation has an unknown set' }
                }
            }
            [GC]::Collect()   # lets go of the objects of Excel
        }
    }
    finally {
        if ($null -ne $other) { $other.Close($false) }
        Remove-Item -LiteralPath $folder -Recurse -Force
    }
}

function Test-ClipboardIsEmpty {
    $held = [Windows.Forms.Clipboard]::GetDataObject()
    $null -eq $held -or $held.GetFormats().Count -eq 0
}

if (@($Entry, $References, $Structure, $Series, $Copies, $Sheets, $Compare | Where-Object { $_ }).Count -ne 1) { Stop-WithUsage 'say what to ask: -Entry, -References, -Structure, -Series, -Copies, -Sheets or -Compare' }
if ($Compare) {
    if (-not (Test-Path -LiteralPath $Files -PathType Container)) { Stop-WithUsage 'the folder of the workbooks does not exist' }
    $lists = @(Get-ChildItem -LiteralPath $Files -Filter 'edit-*.tsv' | Sort-Object Name)
    if ($lists.Count -eq 0) { Stop-WithUsage 'the folder has no lists of edits' }
    Add-Type -AssemblyName System.Windows.Forms
    try { $instance = Start-ExcelInstance } catch { Stop-WithUsage $_.Exception.Message }
    $different, $leftOut, $same, $edits = 0, 0, 0, 0
    try {
        'Excel {0}, {1}' -f (Get-ExcelVersionText $instance.App), [Globalization.CultureInfo]::CurrentCulture.Name
        foreach ($list in $lists) {
            if ($list.BaseName.Contains('clipboard') -and -not (Test-ClipboardIsEmpty)) {
                $leftOut++
                "$($list.BaseName): left out, the clipboard is not empty"
                continue
            }
            $answer = Compare-Workbook $instance.App $list.FullName
            [GC]::Collect()   # lets go of the objects of Excel
            $same += $answer.Same
            $edits += $answer.Edits
            if ($answer.Places.Count -eq 0) { continue }
            $different++
            "$($list.BaseName), $($answer.What): $($answer.Places.Count) differences"
            $answer.Places | Select-Object -First 10 | ForEach-Object { "  $_" }
        }
    }
    catch { Stop-WithUsage "stopped: $($_.Exception.Message)" }
    finally { Stop-ExcelInstance $instance }
    "workbooks: $($lists.Count), with a difference: $different, left out: $leftOut"
    "edits the same in Excel and in Sheets: $same of $edits"
    "values that are the same: $script:compared, not compared: $script:notCompared"
    exit [Math]::Min(100, $different + $leftOut)
}
if ($Series) {
    if (-not (Test-Path -LiteralPath $Cases -PathType Leaf)) { Stop-WithUsage 'the case file does not exist' }
    $list = @(foreach ($line in [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $Cases).Path)) {
            $way, $count, $cells = $line.Split("`t")
            if ($way -cnotin 'down', 'up', 'right', 'left' -or $count -notmatch '^[1-9][0-9]?$' -or -not $cells) { Stop-WithUsage 'a line is no case' }
            $lanes = @(foreach ($lane in $cells.Split('||')) { , $lane.Split('|') })
            if (@($lanes | Where-Object { $_.Count -ne $lanes[0].Count }).Count -gt 0) { Stop-WithUsage 'a line is no case' }
            [pscustomobject]@{ Line = $line; Way = $way; Count = [int]$count; Lanes = $lanes; Answer = $null }
        })
    if ($list.Count -eq 0) { Stop-WithUsage 'the case file is empty' }
    $Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
    try { $instance = Start-ExcelInstance } catch { Stop-WithUsage $_.Exception.Message }
    try {
        'Excel {0}, {1}' -f (Get-ExcelVersionText $instance.App), [Globalization.CultureInfo]::CurrentCulture.Name
        Read-Series $instance.App $list
    }
    catch { Stop-WithUsage "stopped: $($_.Exception.Message)" }
    finally { Stop-ExcelInstance $instance }
    "cases: $($list.Count)"
    try { [IO.File]::WriteAllText($Out, (($list | ForEach-Object { $_.Line + "`t" + $_.Answer + "`n" }) -join ''), [Text.UTF8Encoding]::new($false)) }
    catch { Stop-WithUsage "could not write the output file: $($_.Exception.Message)" }
    exit 0
}

if ($Structure) {
    $objects = @(Read-Table 'objects.tsv' 6)
    $lines = @(Read-Table 'shifts.tsv' 2)
    if ($lines.Count -eq 0 -or $lines[0][0] -cne 'None') { Stop-WithUsage 'the first shift is not None' }
    $Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
    try { $instance = Start-ExcelInstance } catch { Stop-WithUsage $_.Exception.Message }
    try {
        'Excel {0}, {1}' -f (Get-ExcelVersionText $instance.App), [Globalization.CultureInfo]::CurrentCulture.Name
        $answers = @(Read-AllStructures $instance.App $objects $lines)
    }
    catch { Stop-WithUsage "stopped: $($_.Exception.Message)" }
    finally { Stop-ExcelInstance $instance }
    "shifts: $($lines.Count)"
    "answers: $($answers.Count)"
    try { [IO.File]::WriteAllText($Out, (($answers | ForEach-Object { $_ + "`n" }) -join ''), [Text.UTF8Encoding]::new($false)) }
    catch { Stop-WithUsage "could not write the output file: $($_.Exception.Message)" }
    exit 0
}

if ($Copies) {
    $objects = @(Read-Table 'objects.tsv' 6)
    $lines = @(Read-Table 'edits.tsv' 4)
    if ($lines.Count -eq 0 -or $lines[0][0] -cne 'None') { Stop-WithUsage 'the first edit is not None' }
    Add-Type -AssemblyName System.Windows.Forms
    $held = [Windows.Forms.Clipboard]::GetDataObject()
    if ($null -ne $held -and $held.GetFormats().Count -gt 0) { Stop-WithUsage 'the clipboard is not empty, and what is in it would be lost' }
    $Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
    try { $instance = Start-ExcelInstance } catch { Stop-WithUsage $_.Exception.Message }
    try {
        'Excel {0}, {1}' -f (Get-ExcelVersionText $instance.App), [Globalization.CultureInfo]::CurrentCulture.Name
        $answers = @(Read-AllCopies $instance.App $objects $lines)
    }
    catch { Stop-WithUsage "stopped: $($_.Exception.Message)" }
    finally { Stop-ExcelInstance $instance }
    "edits: $($lines.Count)"
    "answers: $($answers.Count)"
    try { [IO.File]::WriteAllText($Out, (($answers | ForEach-Object { $_ + "`n" }) -join ''), [Text.UTF8Encoding]::new($false)) }
    catch { Stop-WithUsage "could not write the output file: $($_.Exception.Message)" }
    exit 0
}

if ($Sheets) {
    $formulas = @(Read-Table 'formulas.tsv' 3)
    $lines = @(Read-Table 'operations.tsv' 5)
    $Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
    try { $instance = Start-ExcelInstance } catch { Stop-WithUsage $_.Exception.Message }
    try {
        'Excel {0}, {1}' -f (Get-ExcelVersionText $instance.App), [Globalization.CultureInfo]::CurrentCulture.Name
        $answers = @(Read-AllSheets $instance.App $formulas $lines)
    }
    catch { Stop-WithUsage "stopped: $($_.Exception.Message)" }
    finally { Stop-ExcelInstance $instance }
    "operations: $($lines.Count)"
    "answers: $($answers.Count)"
    try { [IO.File]::WriteAllText($Out, (($answers | ForEach-Object { $_ + "`n" }) -join ''), [Text.UTF8Encoding]::new($false)) }
    catch { Stop-WithUsage "could not write the output file: $($_.Exception.Message)" }
    exit 0
}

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
