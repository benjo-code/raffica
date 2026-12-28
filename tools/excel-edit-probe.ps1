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

  Excel runs hidden in an instance of the script's own; the script refuses to run while another Excel is open. The output holds counts, nothing
  else. The exit code is 0, or 101 for bad arguments, an Excel that cannot be used or any other failure; the output file is written only when
  it is 0.

.EXAMPLE
  pwsh tools/excel-edit-probe.ps1 -Entry
.EXAMPLE
  pwsh tools/excel-edit-probe.ps1 -References
.EXAMPLE
  pwsh tools/excel-edit-probe.ps1 -Structure
#>
param(
    [switch]$Entry,
    [switch]$References,
    [switch]$Structure,
    [string]$Cases = (Join-Path $PSScriptRoot '../testdata/sheets-entry/inputs.tsv'),
    [string]$Shifts = (Join-Path $PSScriptRoot $(if ($Structure) { '../testdata/sheets-structure' } else { '../testdata/sheets-shifts' })),
    [string]$Out = (Join-Path $PSScriptRoot $(if ($Structure) { '../testdata/sheets-structure/excel.tsv' } elseif ($References) { '../testdata/sheets-shifts/excel.tsv' } else { '../testdata/sheets-entry/excel.tsv' }))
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
    $zip = [IO.Compression.ZipFile]::Open($Path, 'Create')
    try {
        foreach ($part in $parts.Keys) {
            $writer = [IO.StreamWriter]::new($zip.CreateEntry($part).Open(), [Text.UTF8Encoding]::new($false))
            try { $writer.Write($parts[$part]) } finally { $writer.Dispose() }
        }
    }
    finally { $zip.Dispose() }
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

if (@($Entry, $References, $Structure | Where-Object { $_ }).Count -ne 1) { Stop-WithUsage 'say what to ask: -Entry, -References or -Structure' }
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
