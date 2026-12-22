<#
.SYNOPSIS
  Opens XLSX files in Microsoft Excel and says for each whether Excel accepted it without repair (Windows only, needs Excel).

.DESCRIPTION
  The check for "Excel opens a file the reading spike saved, with no repair prompt" without clicking (Task 7 of the Sheets spikes).
  Each file is copied to a temporary folder and opened read-only through Excel's COM automation with CorruptLoad = xlNormalLoad (0),
  so Excel does not try a repair on its own. A file fails when Workbooks.Open throws, when the opened workbook's name or window
  caption says it was repaired ("Repaired", "Repariert"), or when Excel wrote a repair log (error*.xml) into the temporary folder
  during the open. The exit code is the number of files that failed (2 for bad arguments). The content of a workbook is never
  printed, only the file name, the sheet count and Excel's message.

  House rules as the other scripts of this folder (excel-common.ps1): Excel runs hidden with alerts off in an instance of its own,
  an Excel that was already running is left alone (the script refuses), the instance is quit in a finally and never killed.

.EXAMPLE
  pwsh spikes/sheets/excel/excel-open-check.ps1 artifacts/spikes/sheets/roundtrip/rules-saved.xlsx
#>
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Files)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'excel-common.ps1')

if (-not $Files) { Write-Error 'Give one or more .xlsx files.'; exit 2 }
$paths = foreach ($file in $Files) { (Resolve-Path -LiteralPath $file).Path }

function Get-RepairLogs {
    param([string]$Folder)
    @(Get-ChildItem -LiteralPath $Folder -Filter 'error*.xml' -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
}

$work = Join-Path ([IO.Path]::GetTempPath()) ('excel-open-check-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$tempRoot = [IO.Path]::GetTempPath()
$failed = 0
$instance = Start-ExcelInstance
$app = $instance.App
try {
    'Excel {0}' -f (Get-ExcelVersionText $app)
    foreach ($full in $paths) {
        $name = Split-Path $full -Leaf
        $copy = Join-Path $work ([guid]::NewGuid().ToString('N') + '.xlsx')
        Copy-Item -LiteralPath $full -Destination $copy
        $logsBefore = Get-RepairLogs $tempRoot
        $wb = $null
        $workbooks = $null
        try {
            # Workbooks.Open with named arguments through IDispatch (PowerShell cannot pass [Type]::Missing to the gaps of a
            # positional COM call); CorruptLoad 0 = xlNormalLoad, so Excel does not repair on its own.
            $workbooks = $app.Workbooks
            $wb = [System.__ComObject].InvokeMember('Open', [Reflection.BindingFlags]::InvokeMethod, $null, $workbooks,
                [object[]]@($copy, 0, $true, $true, $false, $false, 0),
                $null, $null, [string[]]@('Filename', 'UpdateLinks', 'ReadOnly', 'IgnoreReadOnlyRecommended', 'Notify', 'AddToMru', 'CorruptLoad'))
            $caption = ''
            $windows = $app.Windows
            try { $window = $windows.Item(1); $caption = [string]$window.Caption; Release-Com $window } catch { }
            Release-Com $windows
            $wbName = [string]$wb.Name
            $newLogs = @(Get-RepairLogs $tempRoot | Where-Object { $logsBefore -notcontains $_ })
            if ($wbName -match 'Repaired|Repariert' -or $caption -match 'Repaired|Repariert' -or $newLogs.Count -gt 0) {
                $failed++
                '{0}: Excel repaired it (name "{1}", {2} new repair log(s))' -f $name, $wbName, $newLogs.Count
            }
            else {
                $sheets = $wb.Worksheets
                '{0}: opened without repair ({1} sheets)' -f $name, $sheets.Count
                Release-Com $sheets
            }
        }
        catch {
            $failed++
            '{0}: Excel did not open it - {1}' -f $name, $_.Exception.Message.Trim()
        }
        finally {
            if ($null -ne $wb) {
                try { $wb.Close($false) } catch { }
                Release-Com $wb
            }
            if ($null -ne $workbooks) { Release-Com $workbooks }
            $wb = $null; $workbooks = $null; $windows = $null; $window = $null; $sheets = $null
        }
    }
}
finally {
    Stop-ExcelInstance $instance
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
"failed: $failed"
exit $failed
