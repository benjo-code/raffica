<#
.SYNOPSIS
  Excel's copies of the three Sheets spike workbooks: opened, fully recalculated by Excel and saved as XLSX (Windows only, needs Excel).

.DESCRIPTION
  The generator writes formulas with a placeholder cached value. Excel is the rule for the results (spike design section 4.2), so each
  workbook is opened in a hidden Excel of its own, Application.CalculateFull() runs and the workbook is saved as a copy in -Out.
  The copies hold the values calculated by Excel; Task 4 compares an engine's results with them. They are larger than 1 MB and stay on
  the PC (git-ignored). The script prints Excel's version and the SHA-256 of every copy (they go into spikes/sheets/README.md).
  An Excel the owner has open is left alone; Excel is quit in a finally and never killed.

.PARAMETER Data
  The generator's folder (default artifacts/spikes/sheets).
.PARAMETER Out
  Where the copies go (default artifacts/spikes/sheets/excel).
.PARAMETER Files
  The workbooks to copy (default rules.xlsx, formulas.xlsx, formulas-1m.xlsx).

.EXAMPLE
  pwsh spikes/sheets/excel/excel-recalc.ps1
#>
param(
    [string]$Data = (Join-Path $PSScriptRoot '..\..\..\artifacts\spikes\sheets'),
    [string]$Out = (Join-Path $PSScriptRoot '..\..\..\artifacts\spikes\sheets\excel'),
    [string[]]$Files = @('rules.xlsx', 'formulas.xlsx', 'formulas-1m.xlsx')
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'excel-common.ps1')

$Data = (Resolve-Path -LiteralPath $Data).Path
New-Item -ItemType Directory -Path $Out -Force | Out-Null
$Out = (Resolve-Path -LiteralPath $Out).Path

$instance = Start-ExcelInstance
$app = $instance.App
$lines = @()
try {
    'Excel {0}' -f (Get-ExcelVersionText $app)
    foreach ($name in $Files) {
        $source = Join-Path $Data $name
        $target = Join-Path $Out $name
        if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Force }
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $wb = $app.Workbooks.Open($source, 0, $true)
        $opened = $sw.Elapsed.TotalSeconds
        $app.CalculateFull()
        $calculated = $sw.Elapsed.TotalSeconds
        $wb.SaveAs($target, 51)   # xlOpenXMLWorkbook
        $saved = $sw.Elapsed.TotalSeconds
        $wb.Close($false)
        Release-Com $wb
        $hash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant()
        '{0}: open {1:0.0} s, CalculateFull {2:0.0} s, SaveAs {3:0.0} s, {4:N0} bytes, sha256 {5}' -f $name, $opened, ($calculated - $opened), ($saved - $calculated), (Get-Item -LiteralPath $target).Length, $hash
        $lines += ('{0}  {1}' -f $hash, $name)
    }
    Write-LfFile -Path (Join-Path $Out 'sha256.txt') -Lines $lines
}
finally {
    Stop-ExcelInstance $instance
}
