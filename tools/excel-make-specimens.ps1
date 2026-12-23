<#
.SYNOPSIS
  Makes the workbooks excel-*.xlsx of the Sheets corpus with Microsoft Excel (Windows only, needs a Microsoft 365 Excel).

.DESCRIPTION
  Three files that Excel itself wrote, for testdata/sheets-corpus:

    excel-formulas.xlsx  a filled (shared) formula, array formulas, results of every kind, two sheets and the calculation chain
    excel-formats.xlsx   number formats, fonts, fills and borders, conditional formats, data validation, a table, names, merged cells, frozen panes
    excel-arrays.xlsx    dynamic arrays that spill: FILTER, XLOOKUP, UNIQUE, SORT, SEQUENCE and a reference to a spilled range

  Excel writes who made and who saved a file into docProps/core.xml. The script sets the user name of Excel to "Raffica" and puts the old one
  back before it quits, and it has Excel remove personal information on the save, because an Excel that is signed in takes the name of the
  account instead: both names in the files are empty. Excel can also write the folder of the file into xl/workbook.xml, so -Out should be a
  folder below C:\Users\Public. Every part of every file is then searched for the old user name, the name of the Windows user, the name of the
  computer and an e-mail address. A file that holds one is deleted and the script fails; it says which kind of name it found, never the name.
  A run that is aborted deletes what it had saved, and with it a file of the same name in -Out that an earlier run had made.

  Excel runs hidden with macros off in an instance of the script's own; the script refuses to run while another Excel is open. A file
  of the same name in -Out is replaced, nothing else there is touched. Two runs do not give the same bytes (times and random ids).

.EXAMPLE
  pwsh tools/excel-make-specimens.ps1 -Out C:\Users\Public\raffica-specimens
#>
param([Parameter(Mandatory)][string]$Out)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'excel-common.ps1')
Add-Type -AssemblyName System.IO.Compression.FileSystem

$Author = 'Raffica'
$Out = (New-Item -ItemType Directory -Path $Out -Force).FullName

function Invoke-Range {
    <# Runs a block with a range of a sheet as $_ (the range itself, not each of its cells) and releases it. #>
    param($Sheet, [string]$Address, [scriptblock]$Block)
    $range = $Sheet.Range($Address)
    try { [void](ForEach-Object -InputObject $range -Process $Block) } finally { Release-Com $range }
}

function Set-Cells {
    <# Writes rows of values from a cell on; a text that starts with = is a formula in English. #>
    param($Sheet, [int]$Row, [int]$Column, [object[][]]$Rows)
    for ($r = 0; $r -lt $Rows.Count; $r++) {
        for ($c = 0; $c -lt $Rows[$r].Count; $c++) {
            $value = $Rows[$r][$c]
            if ($null -eq $value) { continue }
            $cell = $Sheet.Cells.Item($Row + $r, $Column + $c)
            if ($value -is [string] -and $value.StartsWith('=')) { $cell.Formula2 = $value } else { Set-CellValue $cell $value }
            Release-Com $cell
        }
    }
}

function Set-English {
    <# Excel reads a number format and an array formula in the language of the caller, and PowerShell calls in that of the system: this call is in English. #>
    param($Range, [string]$Property, [string]$Text)
    [void][System.__ComObject].InvokeMember($Property, [Reflection.BindingFlags]::SetProperty, $null, $Range.PSObject.BaseObject, [object[]]@($Text), [cultureinfo]'en-US')
}

function New-Specimen {
    <# A workbook with the named sheets, filled by the block (which gets the workbook and the sheets) and saved. #>
    param($App, [string]$Name, [string[]]$SheetNames, [scriptblock]$Fill)
    $workbook = $App.Workbooks.Add(-4167)   # xlWBATWorksheet: one sheet, whatever the user's settings say
    $sheets = @()
    try {
        # An Excel that is signed in writes the name of the account as the one who saved last, whatever UserName says; with this it leaves the names empty.
        $workbook.RemovePersonalInformation = $true
        $sheets = @($workbook.Worksheets.Item(1))
        for ($i = 1; $i -lt $SheetNames.Count; $i++) { $sheets += $workbook.Worksheets.Add([Type]::Missing, $sheets[$i - 1]) }
        for ($i = 0; $i -lt $SheetNames.Count; $i++) { $sheets[$i].Name = $SheetNames[$i] }
        & $Fill $workbook $sheets
        $sheets[0].Activate()
        if (-not (Wait-Calculated $App)) { throw 'Excel did not finish calculating.' }
        $path = Join-Path $Out "$Name.xlsx"
        $script:written.Add($path)   # before the save: what an aborted run leaves is deleted
        # 51 is xlOpenXMLWorkbook; not in the user's list of recent files.
        [void][System.__ComObject].InvokeMember('SaveAs', [Reflection.BindingFlags]::InvokeMethod, $null, $workbook,
            [object[]]@($path, 51, $false), $null, $null, [string[]]@('Filename', 'FileFormat', 'AddToMru'))
    }
    finally {
        foreach ($sheet in $sheets) { Release-Com $sheet }
        try { $workbook.Close($false) } catch { }
        Release-Com $workbook
    }
}

$formulas = {
    param($Workbook, $Sheets)
    $data, $summary = $Sheets
    Set-Cells $data 1 1 @(, @('Item', 'Quantity', 'Price', 'Total', 'Double', 'Weighted'))
    Set-Cells $data 2 1 @(1..10 | ForEach-Object { , @("Item $_", (2 * $_), $_) })
    Set-Cells $data 12 1 @(, @('Sum', $null, $null, '=SUM(D2:D11)'))
    Invoke-Range $data 'D2' { $_.Formula = '=B2*C2' }
    Invoke-Range $data 'D2:D11' { $_.FillDown() }                     # Excel stores a filled formula as a shared one
    Invoke-Range $data 'E2:E11' { Set-English $_ 'FormulaArray' '=B2:B11*2' }     # one array formula over ten cells
    Invoke-Range $data 'F2' { Set-English $_ 'FormulaArray' '=SUM(B2:B11*C2:C11)' }
    Set-Cells $summary 1 1 @(
        @('Total', '=Data!D12'),
        @('Level', '=IF(B1>800,"high","low")'),
        @('Is high', '=B2="high"'),
        @('Average', '=AVERAGE(Data!B2:B11)'),
        @('Item 3', '=VLOOKUP("Item 3",Data!A2:D11,4,FALSE)'),
        @('No such item', '=VLOOKUP("Item 99",Data!A2:D11,4,FALSE)'),
        @('Division', '=B1/B9'),
        @('Text', '="Total: "&B1'),
        @('Zero', 0))
}

$formats = {
    param($Workbook, $Sheets)
    $sheet, $lists = $Sheets
    Set-Cells $lists 1 1 @(@(, 'State'), @(, 'Open'), @(, 'Closed'), @(, 'Waiting'))
    Set-Cells $sheet 1 1 @(, @('Tickets'))
    Set-Cells $sheet 3 1 @(, @('Ticket', 'Opened', 'Hours', 'Cost', 'Share', 'State'))
    $states = 'Open', 'Closed', 'Waiting'
    Set-Cells $sheet 4 1 @(1..12 | ForEach-Object { , @("T-$(100 + $_)", (45000.25 + 7 * $_), (1.5 * $_), (-120.5 + 40 * $_), ($_ / 12), $states[$_ % 3]) })

    Invoke-Range $sheet 'A1:F1' { $_.Merge(); $_.HorizontalAlignment = -4108; $_.Font.Bold = $true; $_.Font.Size = 16; $_.Interior.Color = 0x7A4B1F; $_.Font.Color = 0xFFFFFF }
    Invoke-Range $sheet 'H3:I5' { $_.Merge(); $_.WrapText = $true; $_.VerticalAlignment = -4160; $_.Borders.LineStyle = 1; $_.Borders.Weight = -4138 }
    Set-Cells $sheet 3 8 @(, @("A note`nover two lines"))
    Invoke-Range $sheet 'B4:B15' { Set-English $_ 'NumberFormat' 'yyyy-mm-dd hh:mm' }
    Invoke-Range $sheet 'C4:C15' { Set-English $_ 'NumberFormat' '0.0 "h"' }
    Invoke-Range $sheet 'D4:D15' { Set-English $_ 'NumberFormat' '#,##0.00;[Red]-#,##0.00' }
    Invoke-Range $sheet 'E4:E15' { Set-English $_ 'NumberFormat' '0.0%' }
    Invoke-Range $sheet 'A4:A15' { $_.Font.Italic = $true; $_.IndentLevel = 1; $_.Interior.ThemeColor = 5; $_.Interior.TintAndShade = 0.8 }

    $table = $sheet.ListObjects.Add(1, $sheet.Range('A3:F15'), $null, 1)   # xlSrcRange, xlYes
    $table.Name = 'Tickets'
    $table.TableStyle = 'TableStyleMedium2'
    $table.ShowTotals = $true
    $table.ListColumns.Item(3).TotalsCalculation = 1                       # xlTotalsCalculationSum
    Release-Com $table

    Invoke-Range $sheet 'C4:C15' { $_.FormatConditions.AddColorScale(3) }
    Invoke-Range $sheet 'D4:D15' { $_.FormatConditions.AddDatabar() }
    Invoke-Range $sheet 'E4:E15' { $_.FormatConditions.AddIconSetCondition() }
    # A formula of a rule can be read in the language of this Excel, so it holds no function.
    Invoke-Range $sheet 'F4:F15' { $rule = $_.FormatConditions.Add(2, [Type]::Missing, '=$F4="Open"'); $rule.Font.Bold = $true; $rule.Interior.Color = 0x9CE6FF }
    Invoke-Range $sheet 'F4:F15' {
        $_.Validation.Add(3, 1, 1, '=Lists!$A$2:$A$4')                      # xlValidateList
        $_.Validation.ErrorTitle = 'State'; $_.Validation.ErrorMessage = 'Choose a state of the list.'
    }
    Invoke-Range $sheet 'C4:C15' { $_.Validation.Add(2, 2, 1, '0', '100'); $_.Validation.IgnoreBlank = $true }   # xlValidateDecimal, a warning

    [void]$Workbook.Names.Add('States', '=Lists!$A$2:$A$4')
    [void]$Workbook.Names.Add('Rate', '=95')
    [void]$sheet.Names.Add('Hours', '=Report!$C$4:$C$15')
    Set-Cells $sheet 7 8 @(@('Hours', '=SUM(Hours)'), @('Cost', '=I7*Rate'), @('Tickets', '=ROWS(Tickets[Ticket])'))
    Invoke-Range $sheet 'A:A' { $_.ColumnWidth = 14 }
    Invoke-Range $sheet 'B:B' { $_.ColumnWidth = 18 }
    Invoke-Range $sheet 'K:K' { $_.EntireColumn.Hidden = $true }
    Invoke-Range $sheet '1:1' { $_.RowHeight = 30 }

    $sheet.Activate()
    $window = $Workbook.Windows.Item(1)
    $window.SplitColumn = 1; $window.SplitRow = 3; $window.FreezePanes = $true
    Release-Com $window
}

$arrays = {
    param($Workbook, $Sheets)
    $data, $spill = $Sheets
    $regions = 'North', 'South', 'East'
    Set-Cells $data 1 1 @(, @('Key', 'Region', 'Amount', $null, 'Rows'))
    Set-Cells $data 2 1 @(1..12 | ForEach-Object { , @(('K{0:00}' -f $_), $regions[$_ % 3], (10 * $_)) })
    Set-Cells $data 2 5 @(, @(5))
    Set-Cells $spill 1 1 @(, @('FILTER', $null, $null, $null, 'XLOOKUP', $null, $null, 'SORT', $null, 'SEQUENCE', $null, 'Sum'))
    Set-Cells $spill 2 5 @(@(, 'K02'), @(, 'K11'), @(, 'K99'))
    Set-Cells $spill 2 1 @(, @('=FILTER(Data!A2:C13,Data!B2:B13="North")'))
    Set-Cells $spill 2 6 @(, @('=XLOOKUP(E2:E4,Data!A2:A13,Data!C2:C13,"none")'))
    Set-Cells $spill 2 8 @(, @('=SORT(UNIQUE(Data!B2:B13))'))
    Set-Cells $spill 2 10 @(, @('=SEQUENCE(Data!E2)'))
    Set-Cells $spill 2 12 @(, @('=SUM(J2#)'))
}

function Find-PersonalData {
    <# One line for each part that holds one of the names or an e-mail address: the part and the kind, never the text. #>
    param([string]$Path, $Names)
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        foreach ($entry in $zip.Entries) {
            $content = [IO.MemoryStream]::new()
            $stream = $entry.Open()
            try { $stream.CopyTo($content) } finally { $stream.Dispose() }
            $bytes = $content.ToArray()
            # As UTF-8 and, for a binary part, as UTF-16 from an even and an odd byte on.
            $texts = @($entry.FullName, [Text.Encoding]::UTF8.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes))
            if ($bytes.Length -gt 1) { $texts += [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1) }
            foreach ($name in $Names.GetEnumerator()) {
                if ($name.Value -and @($texts | Where-Object { $_.Contains($name.Value, [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0) { "$($entry.FullName): $($name.Key)" }
            }
            if (@($texts | Where-Object { $_ -match '[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}' }).Count -gt 0) { "$($entry.FullName): an e-mail address" }
        }
    }
    finally { $zip.Dispose() }
}

$previous = $null
$bad = 0
$written = [System.Collections.Generic.List[string]]::new()
$clean = [System.Collections.Generic.List[string]]::new()
try {
    $instance = Start-ExcelInstance
    $app = $instance.App
    try {
        $previous = [string](Get-ComProperty $app 'UserName')
        if ([string]::IsNullOrWhiteSpace($previous)) { $previous = $null; throw 'Excel gives no user name, so it could neither be put back nor searched for. Nothing was changed.' }
        $app.UserName = $Author
        'Excel {0}' -f (Get-ExcelVersionText $app)
        New-Specimen $app 'excel-formulas' @('Data', 'Summary') $formulas
        New-Specimen $app 'excel-formats' @('Report', 'Lists') $formats
        New-Specimen $app 'excel-arrays' @('Data', 'Spill') $arrays
    }
    finally {
        if ($previous) {
            try { $app.UserName = $previous } catch { }
            if ([string]$app.UserName -cne $previous) { Write-Warning "The user name of Office could not be put back and is now `"$Author`": set it in Excel under File, Options, General." }
        }
        Stop-ExcelInstance $instance
        $app = $null
    }

    $names = [ordered]@{ 'the user name of Office' = $(if ($previous -cne $Author) { $previous }); 'the name of the Windows user' = $env:USERNAME; 'the name of the computer' = $env:COMPUTERNAME }
    foreach ($file in $written) {
        $leaks = @(Find-PersonalData $file $names)
        if ($leaks.Count -eq 0) { $clean.Add($file); continue }
        $bad++
        foreach ($leak in $leaks) { '{0}: FAILED, {1}' -f (Split-Path $file -Leaf), $leak }
    }
}
finally {
    # Only a file that was searched to its end and holds nothing stays; an aborted run leaves none that was not.
    foreach ($file in $written) {
        if ($clean.Contains($file)) { '{0}: made' -f (Split-Path $file -Leaf); continue }
        if (Test-Path -LiteralPath $file) {
            Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue
            if (Test-Path -LiteralPath $file) { Write-Warning "$(Split-Path $file -Leaf) was not searched for personal data and could not be deleted." }
        }
    }
}
exit $bad
