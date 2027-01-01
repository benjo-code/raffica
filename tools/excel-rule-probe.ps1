<#
.SYNOPSIS
  Asks Microsoft Excel which cells a colour rule with a formula colours (Windows only, needs Excel).

.DESCRIPTION
  The cases stand in this script: a rule in its file form, the ranges it is laid over, and the cells, sheets and names it can read, which are the
  same for all. The script writes each case into a workbook of its own, opens it in Excel and reads Range.DisplayFormat of every cell of the
  ranges. The first line of the output file holds the cells, sheets and names, every other one a case with the cells that Excel coloured.
  FormulaRuleTests compares Raffica Sheets with that file.

  With -Manual nothing is written: the script says what Excel calculates by itself when a formula is entered, filled or pasted in a workbook
  that is calculated by hand (Docs/sheets-excel-check.md, "The state of the calculation").

  Excel runs hidden in an instance of the script's own; the script refuses to run while another Excel is open. The output holds made-up
  formulas and counts, nothing else. The exit code is the number of cases whose rule Excel did not take (at most 100; 101 for an Excel that
  cannot be used or any other failure); the output file is written only when it is 0.

.EXAMPLE
  pwsh tools/excel-rule-probe.ps1
#>
param(
    [string]$Out = (Join-Path $PSScriptRoot '../testdata/sheets-rules/formulas.jsonl'),
    [switch]$Manual
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'excel-common.ps1')
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$Failed = 101
$main = 'http://schemas.openxmlformats.org/spreadsheetml/2006/main'
$rel = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'

function Stop-WithUsage { param([string]$Message) [Console]::Error.WriteLine("excel-rule-probe: $Message"); exit $Failed }

$setup = [ordered]@{
    sheets = [ordered]@{
        S = [ordered]@{
            A1 = 1; A2 = 2; A3 = 3; A4 = 4; A5 = 5; A6 = 6; A7 = 7; A8 = 8
            B1 = 5; B2 = 'abc'; B3 = ''; B4 = $true; B5 = [ordered]@{ error = '#N/A' }; B7 = '5'; B8 = -3
            C1 = 1; C2 = 1; C3 = 2; C4 = 2; C5 = 0; C6 = 3; C7 = 'x'; C8 = 0.5
            D1 = 3; D2 = 'ABC'; D3 = $false; D4 = 0; D6 = [ordered]@{ error = '#DIV/0!' }; D7 = ' '; D8 = 46380
        }
        Other = [ordered]@{ A1 = 3; A2 = 5; A3 = 'abc'; A4 = $true; B1 = 1; B2 = 2; B3 = 3 }
    }
    names = [ordered]@{ Limit = 'Other!$A$1'; List = 'Other!$A$1:$A$2'; Six = '6'; Beside = 'S!A1'; Bad = '#REF!' }
}

$list = [System.Collections.Generic.List[object]]::new()
function Add-Case {
    param([string]$Ranges, [string]$Type, [string]$Op, [string[]]$Formulas)
    $list.Add([ordered]@{ ranges = $Ranges; type = $Type; op = $(if ($Op) { $Op } else { $null }); formulas = @($Formulas) })
}
function Add-Formulas { param([string]$Ranges, [string[]]$Formulas) foreach ($f in $Formulas) { Add-Case $Ranges 'expression' '' @($f) } }

# Where a reference points: written for the first cell of the smallest range around all ranges.
Add-Formulas 'B1:B8' @('A1>4', '$A1>4', 'A$1>4', '$A$1=1', '$A$1=2', '=A1>4', ' A1 > 4 ', 'B1>4', 'B1=5', 'A2>4', 'C1=C2')
Add-Formulas 'B3:D6' @('$A3=4', 'A3>4', 'A1>4', 'A$3>4', 'B3=B2', '$A$3=3', '$A1:$A3=2', 'ROW()=4', 'COLUMN()=3', 'ROW()>COLUMN()+1', 'ROW(B3)=3', 'ROWS($B$3:B3)=2')
Add-Formulas 'D5:D6 B3:B4' @('$A3>3', '$A5>5', 'A3>3', 'B3=B3')
Add-Formulas 'F1:F3 B2:C4' @('$A1=2', '$A2=2', 'B1=5', 'ROW()=2')
Add-Formulas 'C2 A4 E1' @('$A1=4', 'A1>1')
Add-Formulas 'A1:C3' @('A1048576=1', 'A1048576=2', 'XFD1=1', 'XFD1=2', 'XFD1048576=1', '$A1048576=1')
Add-Formulas 'A1048574:A1048576' @('A1=2', 'A3=1', '$A3=1')

# What a result counts for.
Add-Formulas 'B1:B8' @('TRUE', 'FALSE', '1', '0', '0.5', '-1', '1E-300', '"TRUE"', '"1"', '"0"', '"abc"', '""', '"FALSE"', '1/0', 'NA()', '#N/A', 'B1', 'D1', 'F1', 'NOT(B1)', 'B1&""', '-B1', 'IF(A1>4,1)', 'IF(A1>4,)', 'IF(A1>4,"x",0)',
    'TODAY()', 'NOW()>1', 'RAND()<2', 'T(B1)', 'N(B1)')

# Empty cells, texts, errors.
Add-Formulas 'B1:D8' @('B1=""', 'B1=0', 'ISBLANK(B1)', 'LEN(B1)=0', 'LEN(TRIM(B1))=0', 'ISNUMBER(B1)', 'ISTEXT(B1)', 'ISERROR(B1)', 'ISNA(B1)', 'ISLOGICAL(B1)', 'B1<>""', 'B1="ABC"', 'EXACT(B1,"abc")', 'SEARCH("b",B1)', 'IFERROR(B1>2,TRUE)',
    'NOT(ISERROR(SEARCH("b",B1)))', 'B1>"a"', 'B1=TRUE', 'B1*1>0', 'B1="5"', 'B1+0=5')

# Arrays: a rule is calculated as an array formula, or not.
Add-Formulas 'B1:B8' @('$A$1:$A$8>4', '$A$1:$A$8', 'A1:A3>2', '$A$3:$A$4', '$A$1:$C$1=1', 'OR($C$1:$C$8=A1)', 'AND($A$1:$A$8>0)', 'SUM(($A$1:$A$8>A1)*1)>3', 'SUMPRODUCT(($A$1:$A$8>A1)*1)>3', 'SUM(--($C$1:$C$2=1))=2',
    'MAX(IF($A$1:$A$8<5,$A$1:$A$8))=4', 'MAX(($A$1:$A$8<A1)*$A$1:$A$8)=3', 'INDEX($A$1:$A$8,0)>4', 'ROW($A$1:$A$8)=3', 'ISNUMBER(MATCH($A$1:$A$8,$C$1:$C$8,0))')

# Functions that people use in rules.
Add-Formulas 'A1:C8' @('AND($A1>2,$A1<6)', 'OR($A1=1,$A1=8)', 'COUNTIF($A$1:$C$8,A1)>1', 'COUNTIF($A$1:$A1,$A1)=1', 'COUNTIFS($C$1:$C$8,$C1,$A$1:$A$8,">1")>0', 'MOD(ROW(),2)=0', 'MOD(ROW()+COLUMN(),2)=0', 'A1=MAX($A$1:$C$8)',
    'A1>AVERAGE($A$1:$A$8)', 'A1=LARGE($A$1:$A$8,2)', 'RANK(A1,$A$1:$A$8)<=3', 'VLOOKUP($A1,$A$1:$C$8,3,FALSE)=2', 'MATCH(A1,$C$1:$C$8,0)', 'INDEX($A$1:$A$8,ROW())>5', 'OFFSET(A1,1,0)>4', 'INDIRECT("A"&ROW())>4',
    'INDIRECT("A1")=1', 'WEEKDAY($D1,2)>5', 'LEFT(A1,1)="a"', 'CELL("row",A1)=2', '$A1&$C1="11"', 'SUM($A$1:$A1)>10', 'ISEVEN($A1)', 'A1>TODAY()')

# Other sheets and names.
Add-Formulas 'B2:C5' @('Other!$A$1=$A2', 'Other!A1=3', 'Other!B2=2', 'S!$A2=3', '$A2>Limit', 'COUNTIF(List,$A2)', '$A2=Six', 'Beside=2', 'Beside', 'Bad', 'Missing', 'ISERROR(Missing)', 'Limit', 'COUNTIF(Other!$A$1:$A$3,B2)>0')

# The value of the cell compared with a formula.
foreach ($op in 'equal', 'notEqual', 'greaterThan', 'greaterThanOrEqual', 'lessThan', 'lessThanOrEqual') {
    foreach ($f in '$A1', '$C1', 'AVERAGE($A$1:$A$8)', '1+1', '$F$1', '$B$5', '$B$2', '$B$4', '$B$3', '$D$3') { Add-Case 'B1:D8' 'cellIs' $op @($f) }
}
foreach ($f in 'A1', 'B1', 'A$1', 'Other!$A$2', 'Limit', '(5)', '=2+3', '-(3)', 'UPPER("abc")', '$A$1:$A$8', '$A$5:$A$6', 'ROW()', 'NA()', '1/0', '#N/A', 'Missing', 'TRUE', 'NOT(TRUE)', 'IF(A1>4,5,"abc")') { Add-Case 'B1:B8' 'cellIs' 'equal' @($f) }
Add-Case 'B3:C6 B8' 'cellIs' 'equal' @('$C3')
Add-Case 'D5:D6 B3:B4' 'cellIs' 'lessThan' @('$A3')
foreach ($op in 'between', 'notBetween') {
    foreach ($pair in @('$A1-1', '$A1+1'), @('$A1+1', '$A1-1'), @('0', '$A$5'), @('$C$1', '3'), @('$F$1', '3'), @('$B$5', '3'), @('0', '1/0'), @('"a"', '$B$4'), @('$B$2', '$B$4'), @('0', '$B$2'), @('$C1', '$C1')) { Add-Case 'B1:D8' 'cellIs' $op $pair }
}

# Rules about texts go by their formula alone, whatever it is.
Add-Case 'B1:D8' 'containsText' 'containsText' @('NOT(ISERROR(SEARCH($A$5,B1)))')
Add-Case 'B1:D8' 'containsText' 'containsText' @('NOT(ISERROR(SEARCH($C1,B1)))')
Add-Case 'B1:D8' 'notContainsText' 'notContains' @('ISERROR(SEARCH($B$2,B1))')
Add-Case 'B1:D8' 'beginsWith' 'beginsWith' @('LEFT(B1,LEN($B$2))=$B$2')
Add-Case 'B1:D8' 'endsWith' 'endsWith' @('RIGHT(B1,LEN($C$7))=$C$7')
Add-Case 'B1:D8' 'containsText' 'containsText' @('$A1>4')
Add-Case 'B1:D8' 'containsBlanks' '' @('B1=5')

function ConvertTo-Xml { param([string]$Text) [Security.SecurityElement]::Escape($Text) }

function Get-CellXml {
    param([string]$At, $Value)
    if ($Value -is [bool]) { return "<c r=`"$At`" t=`"b`"><v>$([int]$Value)</v></c>" }
    if ($Value -is [string]) { return "<c r=`"$At`" t=`"inlineStr`"><is><t xml:space=`"preserve`">$(ConvertTo-Xml $Value)</t></is></c>" }
    if ($Value -is [Collections.IDictionary]) { return "<c r=`"$At`" t=`"e`"><v>$($Value.error)</v></c>" }
    "<c r=`"$At`"><v>$(([double]$Value).ToString([Globalization.CultureInfo]::InvariantCulture))</v></c>"
}

function Get-SheetXml {
    param($Cells, [string]$Rules)
    $rows = $Cells.Keys | Group-Object { [int]($_ -replace '\D') } | Sort-Object { [int]$_.Name } | ForEach-Object {
        "<row r=`"$($_.Name)`">" + ((($_.Group | Sort-Object) | ForEach-Object { Get-CellXml $_ $Cells[$_] }) -join '') + '</row>'
    }
    "<worksheet xmlns=`"$main`"><sheetData>$($rows -join '')</sheetData>$Rules</worksheet>"
}

function New-CaseFile {
    param([string]$Path, $Case)
    $op = if ($Case.op) { " operator=`"$($Case.op)`"" } else { '' }
    if ($Case.type -in 'containsText', 'notContainsText', 'beginsWith', 'endsWith') { $op += ' text="abc"' }
    $formulas = ($Case.formulas | ForEach-Object { "<formula>$(ConvertTo-Xml $_)</formula>" }) -join ''
    $rules = "<conditionalFormatting sqref=`"$($Case.ranges)`"><cfRule type=`"$($Case.type)`" dxfId=`"0`" priority=`"1`"$op>$formulas</cfRule></conditionalFormatting>"
    $names = ($setup.names.Keys | Sort-Object | ForEach-Object { "<definedName name=`"$_`">$(ConvertTo-Xml $setup.names[$_])</definedName>" }) -join ''
    $parts = [ordered]@{
        '[Content_Types].xml' = '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/worksheets/sheet2.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>'
        '_rels/.rels' = "<Relationships xmlns=`"http://schemas.openxmlformats.org/package/2006/relationships`"><Relationship Id=`"rId1`" Type=`"$rel/officeDocument`" Target=`"xl/workbook.xml`"/></Relationships>"
        'xl/workbook.xml' = "<workbook xmlns=`"$main`" xmlns:r=`"$rel`"><sheets><sheet name=`"S`" sheetId=`"1`" r:id=`"rId1`"/><sheet name=`"Other`" sheetId=`"2`" r:id=`"rId2`"/></sheets><definedNames>$names</definedNames></workbook>"
        'xl/_rels/workbook.xml.rels' = "<Relationships xmlns=`"http://schemas.openxmlformats.org/package/2006/relationships`"><Relationship Id=`"rId1`" Type=`"$rel/worksheet`" Target=`"worksheets/sheet1.xml`"/><Relationship Id=`"rId2`" Type=`"$rel/worksheet`" Target=`"worksheets/sheet2.xml`"/><Relationship Id=`"rId3`" Type=`"$rel/styles`" Target=`"styles.xml`"/></Relationships>"
        'xl/styles.xml' = "<styleSheet xmlns=`"$main`"><fonts count=`"1`"><font><sz val=`"11`"/><name val=`"Calibri`"/></font></fonts><fills count=`"2`"><fill><patternFill patternType=`"none`"/></fill><fill><patternFill patternType=`"gray125`"/></fill></fills><borders count=`"1`"><border/></borders><cellStyleXfs count=`"1`"><xf/></cellStyleXfs><cellXfs count=`"1`"><xf/></cellXfs><dxfs count=`"1`"><dxf><fill><patternFill><bgColor rgb=`"FFFF0000`"/></patternFill></fill></dxf></dxfs></styleSheet>"
        'xl/worksheets/sheet1.xml' = Get-SheetXml $setup.sheets.S $rules
        'xl/worksheets/sheet2.xml' = Get-SheetXml $setup.sheets.Other ''
    }
    $zip = [IO.Compression.ZipFile]::Open($Path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $parts.Keys) {
            $stream = $zip.CreateEntry($name).Open()
            try { $bytes = [Text.UTF8Encoding]::new($false).GetBytes($parts[$name]); $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }
        }
    }
    finally { $zip.Dispose() }
}

function Read-Coloured {
    <# The cells of the ranges that Excel shows in red, in the order of the rows; $null when Excel has not taken the rule. #>
    param($App, [string]$Path, $Case)
    $workbooks = $null; $workbook = $null; $sheet = $null
    try {
        $workbooks = $App.Workbooks
        $workbook = $workbooks.Open($Path, 0, $true)
        [void](Wait-Calculated $App 60)
        $sheet = $workbook.Worksheets.Item(1)
        if ($sheet.Cells.FormatConditions.Count -ne 1) { return $null }
        $found = foreach ($range in $Case.ranges.Split(' ')) {
            foreach ($cell in $sheet.Range($range)) {
                if ($cell.DisplayFormat.Interior.Color -eq 255) { [pscustomobject]@{ Row = $cell.Row; Col = $cell.Column; At = $cell.Address($false, $false) } }
                Release-Com $cell
            }
        }
        , @($found | Sort-Object Row, Col | ForEach-Object { $_.At })
    }
    finally {
        Release-Com $sheet
        if ($null -ne $workbook) { try { $workbook.Close($false) } catch { } }
        Release-Com $workbook; Release-Com $workbooks
    }
}

function Show-Manual {
    <# What a workbook that is calculated by hand shows after each step. #>
    param($App)
    $manualMode = -4135
    $workbook = $App.Workbooks.Add()
    $sheet = $workbook.Worksheets.Item(1)
    function Show-Cells { param([string]$Step, [string[]]$Cells) '{0,-58} {1}' -f $Step, (($Cells | ForEach-Object { "$_=$($sheet.Range($_).Value2)" }) -join '  ') }
    $App.Calculation = $manualMode
    $sheet.Range('A1').Value2 = 1
    $sheet.Range('B1').Formula = '=A1*2'
    $sheet.Range('C1').Formula = '=B1+1'
    Show-Cells 'B1 =A1*2 and C1 =B1+1 entered' 'B1', 'C1'
    $sheet.Range('A1').Value2 = 10
    Show-Cells 'A1 from 1 to 10' 'B1', 'C1'
    $sheet.Range('D1').Formula = '=B1+100'
    Show-Cells 'D1 =B1+100 entered, B1 waits' 'B1', 'C1', 'D1'
    $sheet.Range('E1').Formula = '=C1+100'
    Show-Cells 'E1 =C1+100 entered, C1 waits, and B1 behind it' 'B1', 'C1', 'E1'
    $sheet.Range('B1').Formula = '=A1*3'
    Show-Cells 'B1 =A1*3 entered over the old formula' 'B1', 'C1', 'D1'
    $sheet.Range('A2').Value2 = 20
    $sheet.Range('A3').Value2 = 30
    $sheet.Range('B1:B3').FillDown() | Out-Null
    Show-Cells 'B1 filled down to B3' 'B1', 'B2', 'B3'
    $sheet.Range('A1').Value2 = 11
    [void]$sheet.Range('B1:B3').Copy($sheet.Range('G1'))
    Show-Cells 'B1:B3 pasted to G1 (reads F), A1 is 11' 'B1', 'G1', 'G2'
    [void]$sheet.Range('B1:C1').Copy($sheet.Range('B5'))
    Show-Cells 'B1:C1 pasted to B5 (reads A5)' 'B5', 'C5'
    $sheet.Range('A5').Value2 = 7
    [void]$sheet.Range('B1:C1').Copy($sheet.Range('B5'))
    Show-Cells 'A5 is 7, B1:C1 pasted to B5 again' 'B5', 'C5'
    $sheet.Range('H1:H3').Formula = '=A1+1000'
    Show-Cells 'H1:H3 entered at once' 'H1', 'H2', 'H3'
    $sheet.Range('J1').Formula2 = '=A1:A3*2'
    Show-Cells 'J1 =A1:A3*2 entered, which spills' 'J1', 'J2', 'J3'
    $sheet.Range('K1').Formula2 = '=K2+1'
    $sheet.Range('K2').Formula2 = '=A1*5'
    Show-Cells 'K1 =K2+1, then K2 =A1*5 entered' 'K1', 'K2'
    $App.Calculate()
    Show-Cells 'calculated' 'B1', 'C1', 'D1', 'E1', 'G1', 'B5', 'C5', 'K1'
    [void]$sheet.Range('M1:M3').FormatConditions.Add(2, 0, '=$A1>15')
    $sheet.Range('M1:M3').FormatConditions.Item(1).Interior.Color = 255
    $colours = { ($sheet.Range('M1:M3') | ForEach-Object { if ($_.DisplayFormat.Interior.Color -eq 255) { 'x' } else { '.' } }) -join '' }
    '{0,-58} {1}' -f 'a colour rule $A1>15 over M1:M3', (& $colours)
    $sheet.Range('A1').Value2 = 99
    '{0,-58} {1}' -f 'A1 to 99, a cell that it reads', (& $colours)
    $sheet.Range('M1:M3').FormatConditions.Item(1).Modify(2, 0, '=$B1>295')
    '{0,-58} {1}' -f 'the rule reads B1 =A1*3 instead, which waits', (& $colours)
    $App.Calculate()
    '{0,-58} {1}' -f 'calculated', (& $colours)
    $workbook.Close($false)
}

$folder = Join-Path ([IO.Path]::GetTempPath()) ('raffica-rule-probe-' + [guid]::NewGuid().ToString('N'))
try { $instance = Start-ExcelInstance } catch { Stop-WithUsage $_.Exception.Message }
$refused = @()
$lines = [System.Collections.Generic.List[string]]::new()
$stopped = $null
try {
    'Excel {0}' -f (Get-ExcelVersionText $instance.App)
    if ($Manual) { Show-Manual $instance.App }
    else {
        [void](New-Item -ItemType Directory -Path $folder)
        $lines.Add((ConvertTo-Json $setup -Compress -Depth 6))
        for ($i = 0; $i -lt $list.Count; $i++) {
            $path = Join-Path $folder "case$i.xlsx"
            New-CaseFile $path $list[$i]
            $coloured = $null
            try { $coloured = Read-Coloured $instance.App $path $list[$i] } catch { $Error.Clear() }
            if ($null -eq $coloured) { $refused += "$($list[$i].type) $($list[$i].formulas -join ' ; ')"; continue }
            $list[$i].expected = $coloured -join ' '
            $lines.Add((ConvertTo-Json $list[$i] -Compress -Depth 4))
        }
    }
}
catch { $stopped = $_.Exception.Message }
finally {
    Stop-ExcelInstance $instance
    if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder -Recurse -Force -Confirm:$false }
}
if ($stopped) { Stop-WithUsage "stopped: $stopped" }
if ($Manual) { exit 0 }

"cases: $($list.Count)"
"not taken by Excel: $($refused.Count)"
if ($refused.Count -gt 0) {
    $refused
    exit [Math]::Min($refused.Count, 100)
}
[IO.File]::WriteAllText($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out), ($lines -join "`n") + "`n", [Text.UTF8Encoding]::new($false))
exit 0
