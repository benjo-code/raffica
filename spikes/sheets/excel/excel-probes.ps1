<#
.SYNOPSIS
  The Excel probes of the Sheets spikes (spike 4): what Excel does with the probe files of `sheets-read probe` (Windows only, needs Excel).

.DESCRIPTION
  Written for the questions the Sheets spec has to answer before it promises anything about files from other programs:

    1. fullcalc.xlsx       fullCalcOnLoad="1" with stale cached values: does Excel recalculate on open?
    2. novalue.xlsx        formulas with no cached value: does Excel calculate them?
    3. stale.xlsx          a stale cached value, the current calcId, no flag: does Excel trust the cache?
       stale-nocalcpr.xlsx the same without a calcPr (what the generator's own files look like)
       stale-asexcel.xlsx  the same with fileVersion appName="xl" (as if Excel had saved it): does Excel trust the cache then?
    4. spill.xlsx          the dynamic-array cells of formulas.xlsx after a SheetWriter round trip: does the spill survive?
    5. what Excel writes for dynamic arrays (xl/metadata.xml, the cm attribute), compared with the generator's file (a file read, no Excel),
    6. what Excel writes for a Sheet View and a checkbox cell, from a workbook this script makes through the object model.

  For each opened probe: whether Excel said it repaired the file (CorruptLoad = xlNormalLoad, so it does not repair on its own; a
  repair shows in the workbook name or window caption, in an error*.xml log in the temp folder, or as a thrown Open), the values of the
  formula cells once Excel's calculation state is xlDone (read without calling Calculate: a value that is neither the cached one nor 0
  was calculated by Excel on its own), and Workbook.Saved (False right after a read-only open means Excel changed the workbook, which
  it does when it recalculated on load).

  Only names, counts, cell addresses and the values of the probe files (made by the spike, not by the owner) are printed. The step 6
  items the object model does not offer are printed as "not probed" with the reason.

  House rules as the other scripts of this folder (excel-common.ps1): Excel runs hidden with alerts off in an instance of its own, an Excel
  that was already running is left alone (the script refuses), the instance is quit in a finally and never killed. If Excel is
  unlicensed ("Nicht lizenziertes Produkt"), each answer is printed with that caveat.

.PARAMETER Probes
  The folder of `sheets-read probe --out <dir>` (default artifacts/spikes/sheets/probe).
.PARAMETER Data
  The generator's folder (default artifacts/spikes/sheets); Excel's copy of formulas.xlsx is read from <Data>/excel.
.PARAMETER Out
  The report file (default spikes/sheets/excel/results/excel-probes.txt), LF, no BOM.

.EXAMPLE
  dotnet publish spikes/sheets/reading -c Release -r win-x64 -o artifacts/spikes/sheets-read/win-x64
  artifacts/spikes/sheets-read/win-x64/sheets-read.exe probe --out artifacts/spikes/sheets/probe --data artifacts/spikes/sheets
  pwsh spikes/sheets/excel/excel-probes.ps1
#>
param(
    [string]$Probes = (Join-Path $PSScriptRoot '..\..\..\artifacts\spikes\sheets\probe'),
    [string]$Data = (Join-Path $PSScriptRoot '..\..\..\artifacts\spikes\sheets'),
    [string]$Out = (Join-Path $PSScriptRoot 'results\excel-probes.txt')
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'excel-common.ps1')
Add-Type -AssemblyName System.IO.Compression.FileSystem

$Probes = (Resolve-Path -LiteralPath $Probes).Path
$Data = (Resolve-Path -LiteralPath $Data).Path
$report = [System.Collections.Generic.List[string]]::new()
function Say { param([string]$Line) $report.Add($Line); $Line }

function Get-ZipText {
    param([string]$Path, [string]$Entry)
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $e = $zip.GetEntry($Entry)
        if ($null -eq $e) { return $null }
        $r = [IO.StreamReader]::new($e.Open(), [Text.UTF8Encoding]::new($false))
        try { return $r.ReadToEnd() } finally { $r.Dispose() }
    }
    finally { $zip.Dispose() }
}

function Get-ZipNames {
    param([string]$Path)
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try { return @($zip.Entries | ForEach-Object { $_.FullName }) } finally { $zip.Dispose() }
}

function Get-RepairLogs {
    param([string]$Folder)
    @(Get-ChildItem -LiteralPath $Folder -Filter 'error*.xml' -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
}

function Open-Probe {
    <# Opens a copy of a file read-only with CorruptLoad = xlNormalLoad; returns the workbook, a repair verdict and whether Open threw. #>
    param($App, [string]$Path, [string]$Work)
    $copy = Join-Path $Work ([guid]::NewGuid().ToString('N') + '.xlsx')
    Copy-Item -LiteralPath $Path -Destination $copy
    $tempRoot = [IO.Path]::GetTempPath()
    $logsBefore = Get-RepairLogs $tempRoot
    $workbooks = $App.Workbooks
    $sw = [Diagnostics.Stopwatch]::StartNew()
    try {
        $wb = [System.__ComObject].InvokeMember('Open', [Reflection.BindingFlags]::InvokeMethod, $null, $workbooks,
            [object[]]@($copy, 0, $true, $true, $false, $false, 0),
            $null, $null, [string[]]@('Filename', 'UpdateLinks', 'ReadOnly', 'IgnoreReadOnlyRecommended', 'Notify', 'AddToMru', 'CorruptLoad'))
    }
    catch {
        Release-Com $workbooks
        return [pscustomobject]@{ Workbook = $null; Opened = $false; Repaired = $false; Message = $_.Exception.Message.Trim(); OpenMs = $sw.Elapsed.TotalMilliseconds }
    }
    $openMs = $sw.Elapsed.TotalMilliseconds
    $caption = ''
    $windows = $App.Windows
    try { $window = $windows.Item(1); $caption = [string]$window.Caption; Release-Com $window } catch { }
    Release-Com $windows
    $name = [string]$wb.Name
    $newLogs = @(Get-RepairLogs $tempRoot | Where-Object { $logsBefore -notcontains $_ })
    $repaired = ($name -match 'Repaired|Repariert') -or ($caption -match 'Repaired|Repariert') -or ($newLogs.Count -gt 0)
    Release-Com $workbooks
    [pscustomobject]@{ Workbook = $wb; Opened = $true; Repaired = $repaired; Message = ''; OpenMs = $openMs }
}

function Wait-Calculated {
    <# Waits until Excel's calculation state is xlDone (0); returns the state text and the seconds waited. #>
    param($App, [int]$TimeoutSeconds = 240)
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($App.CalculationState -ne 0 -and $sw.Elapsed.TotalSeconds -lt $TimeoutSeconds) { Start-Sleep -Milliseconds 100 }
    $state = switch ([int]$App.CalculationState) { 0 { 'xlDone' } 1 { 'xlCalculating' } 2 { 'xlPending' } default { [string]$App.CalculationState } }
    [pscustomobject]@{ State = $state; Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 2) }
}

function Get-CellText {
    param($Sheet, [string]$Address)
    $r = $Sheet.Range($Address)
    try { $v = $r.Value2; if ($null -eq $v) { '(empty)' } else { [string]$v } } finally { Release-Com $r }
}

# ---- 5. what Excel writes for dynamic arrays (no Excel needed: Excel's own copy against the generator's file) ----------------------
function Show-DynamicArrayStorage {
    $generator = Join-Path $Data 'formulas.xlsx'
    $excelCopy = Join-Path $Data 'excel\formulas.xlsx'
    Say '== Dynamic-array storage: Excel''s own copy of formulas.xlsx against the generator''s =='
    if (-not (Test-Path -LiteralPath $excelCopy)) { Say 'NOT RUN: no Excel copy (excel-recalc.ps1 makes it)'; return }
    $mg = Get-ZipText $generator 'xl/metadata.xml'
    $me = Get-ZipText $excelCopy 'xl/metadata.xml'
    Say ('xl/metadata.xml: generator {0} chars, Excel copy {1} chars, identical: {2}; identical when the line ends are made LF: {3}' -f $mg.Length, $me.Length, ($mg -ceq $me), (($mg -replace "`r`n", "`n") -ceq ($me -replace "`r`n", "`n")))
    if (($mg -replace "`r`n", "`n") -cne ($me -replace "`r`n", "`n")) {
        $names = { param($x) ([regex]::Matches($x, '<(\w+:)?(\w+)') | ForEach-Object { $_.Groups[2].Value } | Select-Object -Unique) -join ',' }
        Say ('  elements generator: ' + (& $names $mg))
        Say ('  elements Excel:     ' + (& $names $me))
    }
    foreach ($sheet in 'sheet3') {
        $x = Get-ZipText $excelCopy "xl/worksheets/$sheet.xml"
        $cm = [regex]::Matches($x, '<c r="([A-Z]+[0-9]+)"[^>]*\bcm="(\d+)"[^>]*>(<f[^>]*>)')
        Say ('Excel copy {0}: {1} cells with cm; {2}' -f $sheet, $cm.Count, (($cm | ForEach-Object { '{0} cm={1} {2}' -f $_.Groups[1].Value, $_.Groups[2].Value, ($_.Groups[3].Value -replace '"','''') } | Select-Object -First 6) -join ' | '))
    }
    $ct = Get-ZipText $excelCopy '[Content_Types].xml'
    Say ('Excel copy content type of metadata.xml: ' + ([regex]::Match($ct, '<Override PartName="/xl/metadata.xml" ContentType="([^"]+)"').Groups[1].Value))
    $rels = Get-ZipText $excelCopy 'xl/_rels/workbook.xml.rels'
    Say ('Excel copy relationship type of metadata.xml: ' + ([regex]::Match($rels, 'Type="([^"]+)" Target="metadata.xml"').Groups[1].Value))
    $wbx = Get-ZipText $excelCopy 'xl/workbook.xml'
    Say ('Excel copy calcPr: ' + ([regex]::Match($wbx, '<calcPr[^>]*>').Value))
}

# ---- 6. what Excel writes for a Sheet View and a checkbox cell ----------------------------------------------------------------------
function Show-ExcelSavedViews {
    param($App, [string]$Work, [string]$SavedPath)
    Say '== A workbook made by this script through the object model: a Sheet View and a checkbox cell =='
    Say 'checkbox cell (Insert > Checkbox): NOT PROBED - the Excel object model has no member for it (Range has no checkbox property; CommandBars.GetEnabledMso knows no id for it among 6,071 tried names; FormControlCheckBox is the old form-control checkbox, another feature)'
    $wb = $null; $ws = $null
    if (Test-Path -LiteralPath $SavedPath) { Say ('(reading the file made by an earlier run: ' + (Split-Path -Leaf $SavedPath) + ')') }
    else { try {
        $wb = $App.Workbooks.Add()
        $ws = $wb.Worksheets.Item(1)
        $c = $ws.Range('A1'); Set-CellValue $c 'probe'; Release-Com $c
        $c = $ws.Range('A2'); Set-CellValue $c 1; Release-Com $c
        # a classic sheet view (frozen header row, zoom, no grid lines) through the window
        try {
            $win = $App.ActiveWindow
            $win.SplitColumn = 0; $win.SplitRow = 1; $win.FreezePanes = $true; $win.Zoom = 120; $win.DisplayGridlines = $false
            Say 'sheetView through ActiveWindow: set (freeze panes after row 1, zoom 120, no grid lines)'
            Release-Com $win
        }
        catch { Say ('sheetView through ActiveWindow: NOT PROBED - ' + $_.Exception.Message.Trim()) }
        # the named sheet views of Excel 365 (Worksheet.NamedSheetViews)
        try {
            $views = $ws.NamedSheetViews
            $view = $views.Add('probe-view')
            Say ('named sheet view: added, collection count {0}' -f $views.Count)
            Release-Com $view; Release-Com $views
        }
        catch { Say ('named sheet view (Worksheet.NamedSheetViews.Add): NOT PROBED - ' + $_.Exception.Message.Trim()) }
        # the checkbox cell has no member of the object model: Range has no checkbox property, FormControlCheckBox is the old form control
        $wb.SaveAs($SavedPath, 51)
    }
    finally {
        Release-Com $ws
        if ($null -ne $wb) { try { $wb.Close($false) } catch { }; Release-Com $wb }
    } }
    $names = Get-ZipNames $SavedPath
    Say ('Excel wrote {0} parts: {1}' -f $names.Count, ($names -join ', '))
    $sheetXml = Get-ZipText $SavedPath 'xl/worksheets/sheet1.xml'
    Say ('sheetViews of sheet1: ' + ([regex]::Match($sheetXml, '<sheetViews>.*?</sheetViews>').Value -replace '"', ''''))
    foreach ($n in $names | Where-Object { $_ -match 'namedSheetView|featurePropertyBag|persons|threadedComment' }) {
        $t = Get-ZipText $SavedPath $n
        $flat = ($t -replace '"', '''') -replace '\s+', ' '
        Say ('{0}: {1} chars: {2}' -f $n, $t.Length, $flat.Substring(0, [math]::Min(900, $flat.Length)))
    }
    $ct = Get-ZipText $SavedPath '[Content_Types].xml'
    Say ('content types of those parts: ' + (([regex]::Matches($ct, '<Override PartName="(/xl/(?:namedSheetViews|featurePropertyBag)[^"]*)" ContentType="([^"]+)"') | ForEach-Object { $_.Groups[1].Value + ' = ' + $_.Groups[2].Value }) -join ' | '))
    $wrels = Get-ZipText $SavedPath 'xl/_rels/workbook.xml.rels'
    $srels = Get-ZipText $SavedPath 'xl/worksheets/_rels/sheet1.xml.rels'
    Say ('relationships to those parts: ' + ((@($wrels, $srels) | ForEach-Object { if ($_) { [regex]::Matches($_, 'Type="([^"]*(?:namedSheetView|featurePropertyBag)[^"]*)" Target="([^"]+)"') | ForEach-Object { $_.Groups[2].Value + ' (' + $_.Groups[1].Value + ')' } } }) -join ' | '))
}

# ---- main ------------------------------------------------------------------------------------------------------------------------------
$work = Join-Path ([IO.Path]::GetTempPath()) ('excel-probes-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$exitCode = 0
Show-DynamicArrayStorage
$instance = Start-ExcelInstance
$app = $instance.App
try {
    $licence = [string]$app.Caption
    Say ('Excel {0}, caption "{1}"{2}' -f (Get-ExcelVersionText $app), $licence, $(if ($licence -match 'lizenz|licen|unlicensed') { ' - EXCEL IS UNLICENSED: read every answer below with that caveat' } else { '' }))
    Say '== Probe files: recalculation on open, repair prompt =='
    $expected = [ordered]@{ B1 = '6'; B2 = '9'; B3 = 'yes' }
    $stale = [ordered]@{ B1 = '999'; B2 = '999'; B3 = 'stale' }
    foreach ($name in 'fullcalc.xlsx', 'novalue.xlsx', 'stale.xlsx', 'stale-nocalcpr.xlsx', 'stale-asexcel.xlsx') {
        $path = Join-Path $Probes $name
        $o = Open-Probe $app $path $work
        if (-not $o.Opened) { Say ('{0}: Excel did not open it - {1}' -f $name, $o.Message); $exitCode = 1; continue }
        $wb = $o.Workbook
        try {
            $wait = Wait-Calculated $app 60
            $ws = $wb.Worksheets.Item(1)
            $values = [ordered]@{}
            foreach ($a in 'B1', 'B2', 'B3') { $values[$a] = Get-CellText $ws $a }
            Release-Com $ws
            $verdict = foreach ($a in 'B1', 'B2', 'B3') {
                if ($values[$a] -eq $expected[$a]) { 'calculated' } elseif ($values[$a] -eq $stale[$a]) { 'cached' } else { 'other' }
            }
            Say ('{0}: repaired={1}; open {2:0} ms; calc state {3} after {4} s; calcMode {5}; Saved={6}; B1,B2,B3 = {7}; per cell: {8} (cached values were {9}, results are {10})' -f
                $name, $o.Repaired, $o.OpenMs, $wait.State, $wait.Seconds, $app.Calculation, $wb.Saved,
                (($values.Values | ForEach-Object { $_ }) -join ' / '), ($verdict -join ','),
                $(if ($name -eq 'novalue.xlsx') { 'absent' } else { ($stale.Values -join '/') }), ($expected.Values -join '/'))
            if ($o.Repaired) { $exitCode = 1 }
        }
        finally { try { $wb.Close($false) } catch { }; Release-Com $wb }
    }

    Say '== spill.xlsx: the dynamic-array cells after the SheetWriter round trip =='
    $spillPath = Join-Path $Probes 'spill.xlsx'
    $anchors = [ordered]@{ V2 = 'V2:Y18969'; AA2 = 'AA2:AA1003'; AC2 = 'AC2:AC11'; AE2 = 'AE2:AE101'; AG2 = 'AG2:AI11'; AK2 = 'AK2:AK11' }
    $o = Open-Probe $app $spillPath $work
    $copyPath = Join-Path $Data 'excel\formulas.xlsx'
    $copy = $null
    if (-not $o.Opened) { Say ('spill.xlsx: Excel did not open it - ' + $o.Message); $exitCode = 1 }
    else {
        $wb = $o.Workbook
        try {
            $wait = Wait-Calculated $app 240
            $ws = $wb.Worksheets.Item('Calc')
            Say ('spill.xlsx: repaired={0}; open {1:0} ms; calc state {2} after {3} s; Saved={4}' -f $o.Repaired, $o.OpenMs, $wait.State, $wait.Seconds, $wb.Saved)
            $edited = Get-CellText $ws 'N2'
            Say ('edited cell Calc!N2 reads "{0}" (the round trip wrote "allow")' -f $edited)
            # Can this Excel calculate the functions of the file at all? (An unlicensed Excel answered #NAME? for XLOOKUP, FILTER, ... on 2026-12-21.)
            $nameError = -2146826259   # xlErrName, #NAME?
            $probeCell = $ws.Range('A2'); $a2 = $probeCell.Value2; Release-Com $probeCell
            $functionsWork = -not ($a2 -is [int] -and $a2 -eq $nameError)
            Say ('Calc!A2 (XLOOKUP) reads {0}: {1}' -f $(if ($functionsWork) { 'a value' } else { '#NAME?' }), $(if ($functionsWork) { 'this Excel calculates the functions of the file' } else { 'this Excel does not know the functions, so a spill cannot be judged' }))
            if (Test-Path -LiteralPath $copyPath) {
                $copyOpen = Open-Probe $app $copyPath $work
                if ($copyOpen.Opened) { $copy = $copyOpen.Workbook; Wait-Calculated $app 240 | Out-Null }
            }
            $copyWs = if ($null -ne $copy) { $copy.Worksheets.Item('Calc') } else { $null }
            foreach ($a in $anchors.Keys) {
                $r = $ws.Range($a)
                $hasSpill = $null; $spill = '(no answer)'; $formula2 = ''
                try { $hasSpill = $r.HasSpill } catch { }
                try { $spill = $r.SpillingToRange.Address($false, $false) } catch { }
                try { $formula2 = ([string]$r.Formula2) } catch { }
                $line = '{0}: HasSpill={1}, SpillingToRange {2} (the file says {3}), HasArray={4}, Formula2 "{5}"' -f $a, $(if ($null -eq $hasSpill) { '(no answer)' } else { $hasSpill }), $spill, $anchors[$a], $r.HasArray, $formula2.Substring(0, [math]::Min(40, $formula2.Length))
                if ($null -ne $copyWs) {
                    # a sample of the spill against Excel's own copy: the first rows, cell by cell
                    $sample = if ($anchors[$a] -eq 'V2:Y18969') { 'V2:Y301' } elseif ($anchors[$a] -eq 'AA2:AA1003') { 'AA2:AA301' } else { $anchors[$a] }
                    $x = $ws.Range($sample); $y = $copyWs.Range($sample)
                    $vx = $x.Value2; $vy = $y.Value2
                    $diff = 0; $errors = 0; $n = 0
                    foreach ($i in 1..$x.Rows.Count) { foreach ($j in 1..$x.Columns.Count) { $n++; if ($vx[$i, $j] -is [int] -and $vx[$i, $j] -eq $nameError) { $errors++ }; if ([string]$vx[$i, $j] -cne [string]$vy[$i, $j]) { $diff++ } } }
                    $line += '; sample {0} against Excel''s copy: {1} of {2} cells differ, {3} are #NAME?' -f $sample, $diff, $n, $errors
                    Release-Com $x; Release-Com $y
                }
                Say $line
                Release-Com $r
            }
            if (-not $functionsWork) { Say 'SPILL ANSWER: NOT AVAILABLE on this Excel (unlicensed, functions unknown). Rerun after the owner signs in to Office: pwsh spikes/sheets/excel/excel-probes.ps1' }
            Release-Com $copyWs
            Release-Com $ws
            if ($o.Repaired) { $exitCode = 1 }
        }
        finally {
            if ($null -ne $copy) { try { $copy.Close($false) } catch { }; Release-Com $copy }
            try { $wb.Close($false) } catch { }; Release-Com $wb
        }
    }

    # the Excel-saved file is made once (delete it to make it again), so that the round-trip file made from it stays the same
    $saved = Join-Path $Probes 'excel-saved-views.xlsx'
    Show-ExcelSavedViews $app $work $saved
    $roundTrip = Join-Path $Probes 'excel-saved-views-roundtrip.xlsx'
    Say '== The Excel-saved Sheet View file after the round trip (sheets-read probe-roundtrip) =='
    if (-not (Test-Path -LiteralPath $roundTrip)) { Say ('NOT RUN: no ' + $roundTrip + ' (sheets-read probe-roundtrip --file <excel-saved-views.xlsx> --out <that file>)') }
    else {
        $o = Open-Probe $app $roundTrip $work
        if (-not $o.Opened) { Say ('excel-saved-views-roundtrip.xlsx: Excel did not open it - ' + $o.Message); $exitCode = 1 }
        else {
            $wb = $o.Workbook
            try {
                $ws = $wb.Worksheets.Item(1)
                $views = $ws.NamedSheetViews
                $win = $wb.Windows.Item(1)
                Say ('excel-saved-views-roundtrip.xlsx: repaired={0}; B2 reads {1}; named sheet views {2}; freeze panes {3}; zoom {4}; grid lines {5}' -f $o.Repaired, (Get-CellText $ws 'B2'), $views.Count, $win.FreezePanes, $win.Zoom, $win.DisplayGridlines)
                if ($o.Repaired) { $exitCode = 1 }
                Release-Com $win; Release-Com $views; Release-Com $ws
            }
            finally { try { $wb.Close($false) } catch { }; Release-Com $wb }
        }
    }
}
finally {
    Stop-ExcelInstance $instance
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Path (Split-Path -Parent $Out) -Force | Out-Null
    Write-LfFile -Path $Out -Lines $report.ToArray()
}
exit $exitCode
