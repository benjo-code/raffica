<#
.SYNOPSIS
  Excel's own timings on the Sheets spike files (Windows only, needs Excel): open, full recalc, two edits, sort, filter, save.

.DESCRIPTION
  Every run of every case is made in a fresh Excel process (hidden, alerts off). The warm-up runs are fresh processes too and are
  dropped. Only the one call named in the README is inside the stopwatch; opening the file, a CalculateFull before an edit and
  everything else a case needs are outside it. Excel is quit in a finally and never killed; an Excel the owner has open is left
  alone (the script refuses to run against it, see excel-common.ps1).

  Result rows go to -Out as `date,machine,os,engine,metric,median,min,max,unit,commit` (engine = excel, times in ms, the median,
  minimum and maximum of -Runs runs). Rows of a case are written when the case is done, so a stopped run keeps what finished.

.PARAMETER Data
  The generator's folder with the CSVs, the workbooks and manifest.json (default artifacts/spikes/sheets).
.PARAMETER Excel
  Excel's copies made by excel-recalc.ps1 (default artifacts/spikes/sheets/excel). The recalc, edit and save cases use them.
.PARAMETER Out
  The result CSV (default spikes/sheets/excel/results/excel-times.csv). A full run (-Cases '*') overwrites it. A run of fewer cases
  refuses to overwrite an existing file: give -Append (rows are added) or another -Out.
.PARAMETER Cases
  Wildcards over the metric names (default `*`), for example `open/*` or `sort-*`.
.PARAMETER Runs
  Timed runs per case (default 10). -Warmup: dropped runs before them (default 2). A case may set its own (the CSV imports that take
  minutes use 5 and 1; the 1,000,000-row CSV import with all columns General uses 1 and 0 and runs only when named exactly).
.PARAMETER Machine
  Machine label of the rows (default "Windows Intel Core i5-9500T"). -Commit: commit of the rows (default `git rev-parse --short HEAD`).
.PARAMETER List
  Lists the metric names and exits.

.EXAMPLE
  pwsh spikes/sheets/excel/excel-times.ps1 -Cases 'open/*' -Runs 3 -Warmup 1 -Out $env:TEMP\try.csv
#>
param(
    [string]$Data = (Join-Path $PSScriptRoot '..\..\..\artifacts\spikes\sheets'),
    [string]$Excel = (Join-Path $PSScriptRoot '..\..\..\artifacts\spikes\sheets\excel'),
    [string]$Out = (Join-Path $PSScriptRoot 'results\excel-times.csv'),
    [string]$Cases = '*',
    [int]$Runs = 10,
    [int]$Warmup = 2,
    [string]$Machine = 'Windows Intel Core i5-9500T',
    [string]$Commit = '',
    [switch]$Append,
    [switch]$List
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'excel-common.ps1')

$Data = (Resolve-Path -LiteralPath $Data).Path
$Excel = (Resolve-Path -LiteralPath $Excel).Path
$manifest = Get-Content -LiteralPath (Join-Path $Data 'manifest.json') -Raw | ConvertFrom-Json
$missing = [Type]::Missing

# --- the cases: Invoke-Case does the untimed preparation of a case and returns the milliseconds of the one timed call (and may put a number
# --- into $ctx.Extra). COM objects live inside the functions, so they are collectable when Excel is stopped.

function New-CaseList {
    # metric name -> what to do. Kind: open (Workbooks.Open of a file of Dir), explicit (Workbooks.Open with Format), calc, edit, sort, filter, save.
    $list = [ordered]@{}
    foreach ($n in 'rules.xlsx', 'formulas.xlsx', 'formulas-1m.xlsx') {
        $list["open/$n"] = @{ Kind = 'open'; Dir = 'Data'; File = $n }
        $list["open-excel-copy/$n"] = @{ Kind = 'open'; Dir = 'Excel'; File = $n }
    }
    # Excel needs about 100 s for a 50k CSV that has cells starting with "=" (it parses each as a formula, see the README), so these cases
    # take 5 runs after 1 warm-up. firewall-1m.csv with that import would take hours: it is Slow and only runs when asked for by name.
    foreach ($n in 'firewall-50k.csv', 'firewall-50k-de-1252.csv', 'firewall-50k-de-utf8bom.csv') {
        $list["csv-open/$n"] = @{ Kind = 'open'; Dir = 'Data'; File = $n; Runs = 5; Warmup = 1 }
    }
    # Fails with a COM error ("the Open property cannot be assigned") since Excel started to refuse it; Slow, so a wildcard never picks it.
    $list['csv-open/firewall-1m.csv'] = @{ Kind = 'open'; Dir = 'Data'; File = 'firewall-1m.csv'; Slow = $true }
    $list['csv-open-explicit/firewall-50k.csv'] = @{ Kind = 'explicit'; Dir = 'Data'; File = 'firewall-50k.csv'; Format = 2; Runs = 5; Warmup = 1 }
    $list['csv-open-explicit/firewall-50k-de-utf8bom.csv'] = @{ Kind = 'explicit'; Dir = 'Data'; File = 'firewall-50k-de-utf8bom.csv'; Format = 4; Runs = 5; Warmup = 1 }
    $list['csv-open-explicit/firewall-1m.csv'] = @{ Kind = 'explicit'; Dir = 'Data'; File = 'firewall-1m.csv'; Format = 2; Slow = $true; Runs = 1; Warmup = 0 }
    foreach ($n in 'formulas.xlsx', 'formulas-1m.xlsx') {
        $list["calc-full/$n"] = @{ Kind = 'calc'; Dir = 'Excel'; File = $n }
    }
    $list['edit-few/formulas.xlsx'] = @{ Kind = 'edit'; Edit = 'editFew'; Value = 101 }
    $list['edit-many/formulas.xlsx'] = @{ Kind = 'edit'; Edit = 'editMany'; Value = 'other' }
    $list['sort-address/rules-1m'] = @{ Kind = 'sort'; Key = 'F1' }   # column F: source address
    $list['sort-hits/rules-1m'] = @{ Kind = 'sort'; Key = 'M1' }      # column M: hit count
    $list['autofilter-contains-address/rules-1m'] = @{ Kind = 'filter' }
    $list['save/formulas.xlsx'] = @{ Kind = 'save' }
    $list
}

function Invoke-Case {
    param($Case, $App, $Ctx)
    switch ($Case.Kind) {
        'open' {
            $path = Join-Path $Ctx[$Case.Dir] $Case.File
            $sw = [Diagnostics.Stopwatch]::StartNew(); $wb = $App.Workbooks.Open($path, 0, $true); $sw.Stop()
            $wb.Close($false); $sw.Elapsed.TotalMilliseconds
        }
        'explicit' {
            $path = Join-Path $Ctx[$Case.Dir] $Case.File
            $sw = [Diagnostics.Stopwatch]::StartNew(); $wb = Open-CsvExplicit $App $path $Case.Format; $sw.Stop()
            $wb.Close($false); $sw.Elapsed.TotalMilliseconds
        }
        'calc' {
            $wb = $App.Workbooks.Open((Join-Path $Ctx[$Case.Dir] $Case.File), 0, $true)
            $sw = [Diagnostics.Stopwatch]::StartNew(); $App.CalculateFull(); $sw.Stop()
            $wb.Close($false); $sw.Elapsed.TotalMilliseconds
        }
        'edit' { Invoke-Edit $App $Ctx $Ctx.Manifest.($Case.Edit) $Case.Value }
        'sort' { Invoke-Sort $App $Ctx $Case.Key }
        'filter' { Invoke-Filter $App $Ctx }
        'save' { Invoke-Save $App $Ctx }
    }
}

function Invoke-Edit {
    param($App, $Ctx, $Edit, $NewValue)
    $wb = $App.Workbooks.Open((Join-Path $Ctx.Excel 'formulas.xlsx'), 0, $true)
    $App.CalculateFull()                       # untimed: the state of a calculated workbook
    $App.Calculation = -4135                   # manual: the assignment below does not calculate by itself
    $cell = $wb.Worksheets.Item($Edit.sheet).Range($Edit.cell)
    $sw = [Diagnostics.Stopwatch]::StartNew()
    Set-CellValue $cell $NewValue
    $App.Calculate()
    $sw.Stop()
    $ms = $sw.Elapsed.TotalMilliseconds
    $cell = $null
    $wb.Close($false)
    $ms
}

function Open-Rules1m {
    # The 1,000,000 firewall rules as Excel holds them, for the sort and filter cases: the Rules sheet of Excel's copy of
    # formulas-1m.xlsx without its formula column Q (a CSV import of firewall-1m.csv is not usable here, see the README). Untimed.
    param($App, $Ctx)
    $wb = $App.Workbooks.Open((Join-Path $Ctx.Excel 'formulas-1m.xlsx'), 0, $true)
    $ws = $wb.Worksheets.Item('Rules')
    [void]$ws.Columns.Item(17).Delete()
    if ([int]$ws.UsedRange.Rows.Count -ne 1000001 -or [int]$ws.UsedRange.Columns.Count -ne 16) { throw 'The Rules sheet is not 1,000,001 rows by 16 columns.' }
    $wb
}

function Invoke-Sort {
    param($App, $Ctx, [string]$KeyCell)
    $wb = Open-Rules1m $App $Ctx
    $ws = $wb.Worksheets.Item('Rules')
    $range = $ws.Range('A1:P1000001')
    $key = $ws.Range($KeyCell)
    $sw = [Diagnostics.Stopwatch]::StartNew()
    # Sort(Key1, Order1 = ascending, Key2, Type, Order2, Key3, Order3, Header = xlYes)
    [void]$range.Sort($key, 1, $missing, $missing, $missing, $missing, $missing, 1)
    $sw.Stop()
    $ms = $sw.Elapsed.TotalMilliseconds
    $key = $null; $range = $null; $ws = $null
    $wb.Close($false)
    $ms
}

function Invoke-Filter {
    param($App, $Ctx)
    $wb = Open-Rules1m $App $Ctx
    $ws = $wb.Worksheets.Item('Rules')
    $range = $ws.Range('A1:P1000001')
    $sw = [Diagnostics.Stopwatch]::StartNew()
    # AutoFilter(Field = 6 (the source address), Criteria1 = contains, Operator = xlAnd)
    [void]$range.AutoFilter(6, '*10.7.*', 1)
    $sw.Stop()
    $ms = $sw.Elapsed.TotalMilliseconds
    $Ctx.Extra = $App.WorksheetFunction.Subtotal(103, $ws.Range('A2:A1000001'))   # visible rows (untimed)
    $range = $null; $ws = $null
    $wb.Close($false)
    $ms
}

function Invoke-Save {
    param($App, $Ctx)
    $wb = $App.Workbooks.Open((Join-Path $Ctx.Excel 'formulas.xlsx'), 0, $true)
    $target = Join-Path ([IO.Path]::GetTempPath()) ('excel-times-save-' + [guid]::NewGuid().ToString('N') + '.xlsx')
    $Ctx.Temp = $target
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $wb.SaveAs($target, 51)
    $sw.Stop()
    $ms = $sw.Elapsed.TotalMilliseconds
    $wb.Close($false)
    $ms
}

$caseList = New-CaseList
if ($List) { $caseList.Keys; return }

$selected = @($caseList.Keys | Where-Object { $_ -like $Cases -and (-not $caseList[$_].Slow -or $_ -eq $Cases) })
if ($selected.Count -eq 0) { Write-Error "No case matches '$Cases'."; exit 2 }

$date = (Get-Date).ToString('yyyy-MM-dd')
$os = Get-OsLabel
$commitText = Get-ShortCommit $Commit
$outDir = Split-Path -Parent $Out
if ($outDir) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }
if (-not $Append -and $Cases -ne '*' -and (Test-Path -LiteralPath $Out)) {
    Write-Error "'$Out' exists and -Cases '$Cases' selects fewer cases than a full run: it would be overwritten. Use -Append to add the rows, or another -Out."
    exit 2
}
if (-not $Append -or -not (Test-Path -LiteralPath $Out)) { Write-LfFile -Path $Out -Lines @($script:ResultHeader) }

foreach ($metric in $selected) {
    $times = New-Object System.Collections.Generic.List[double]
    $extra = $null
    $caseRuns = if ($PSBoundParameters.ContainsKey("Runs")) { $Runs } elseif ($caseList[$metric].Runs) { $caseList[$metric].Runs } else { $Runs }
    $caseWarmup = if ($PSBoundParameters.ContainsKey("Warmup")) { $Warmup } elseif ($null -ne $caseList[$metric].Warmup) { $caseList[$metric].Warmup } else { $Warmup }
    for ($i = 0; $i -lt ($caseWarmup + $caseRuns); $i++) {
        $ctx = @{ Data = $Data; Excel = $Excel; Manifest = $manifest; Extra = $null; Temp = $null }
        $instance = Start-ExcelInstance
        try {
            $ms = [double](Invoke-Case $caseList[$metric] $instance.App $ctx)
        }
        finally {
            Stop-ExcelInstance $instance
            if ($ctx.Temp -and (Test-Path -LiteralPath $ctx.Temp)) { Remove-Item -LiteralPath $ctx.Temp -Force -ErrorAction SilentlyContinue }
        }
        if ($null -ne $ctx.Extra) { $extra = $ctx.Extra }
        $tag = if ($i -lt $caseWarmup) { 'warm-up' } else { 'run' }
        '{0} {1} {2}: {3:0.0} ms' -f $metric, $tag, ($i + 1), $ms
        if ($i -ge $caseWarmup) { $times.Add($ms) }
    }
    $s = Get-Stats $times.ToArray()
    $rows = @(Format-ResultRow $date $Machine $os $metric $s.Median $s.Min $s.Max 'ms' $commitText)
    if ($null -ne $extra) { $rows += Format-ResultRow $date $Machine $os ($metric + '/visible-rows') $extra $extra $extra 'rows' $commitText }
    Write-LfFile -Path $Out -Lines $rows -Append
    '{0}: median {1:0.0} ms (min {2:0.0}, max {3:0.0})' -f $metric, $s.Median, $s.Min, $s.Max
}
