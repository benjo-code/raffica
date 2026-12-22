<#
.SYNOPSIS
  LibreOffice as the reference of the Sheets spikes (spike 4): the time to open a test file and convert it, headless (Windows).

.DESCRIPTION
  For each case, `-Warmup` runs (not recorded) and then `-Runs` runs of one `soffice --headless --convert-to ...` process, each with a
  fresh user profile folder (`-env:UserInstallation=file:///<temp>`) and a fresh output folder, so no run profits from another's profile.
  The time is the wall clock from the start of the process to its exit: it is "open and convert", not open alone (LibreOffice has no
  open-only mode that can be timed from outside), and it includes the start of LibreOffice with a new profile.

    firewall-1m.csv   -> xlsx   the CSV filter options for comma, double quote, UTF-8, first line is the header (`CSV:44,34,76,1`)
    formulas.xlsx     -> csv    the first sheet
    formulas-1m.xlsx  -> csv    the first sheet

  The result is a CSV with the columns of every spike result (date,machine,os,engine,metric,median,min,max,unit,commit), engine
  `libreoffice`. A process that runs longer than `-TimeoutSeconds` is stopped (that process and its children, by process id, only
  those this script started) and the case is recorded as failed: no row, a message, exit code 1. No file's content is printed.

  Install: the owner agreed to LibreOffice on the three machines. The script finds `soffice.exe` through `-Soffice`, the environment
  variable RAFFICA_SOFFICE, the PATH, `C:\Program Files\LibreOffice` and `%LOCALAPPDATA%\Programs\LibreOffice-admin` (an
  administrative extract of the official MSI, see README.md in this folder).

.PARAMETER Data
  The generator's folder (`artifacts/spikes/sheets`).
.PARAMETER Out
  The result CSV (written; with -Append the rows are added).
.EXAMPLE
  pwsh spikes/sheets/reference/libreoffice-times.ps1 artifacts/spikes/sheets spikes/sheets/reference/results/libreoffice-times.csv
#>
param(
    [Parameter(Mandatory, Position = 0)][string]$Data,
    [Parameter(Mandatory, Position = 1)][string]$Out,
    [string]$Soffice,
    [int]$Runs = 10,
    [int]$Warmup = 2,
    [string]$Machine = 'windows-i5-9500t',
    [string]$Commit,
    [string[]]$Cases,
    [int]$TimeoutSeconds = 900,
    [switch]$Append
)

$ErrorActionPreference = 'Stop'
$Data = (Resolve-Path -LiteralPath $Data).Path

function Find-Soffice {
    if ($Soffice) { return (Resolve-Path -LiteralPath $Soffice).Path }
    if ($env:RAFFICA_SOFFICE) { return (Resolve-Path -LiteralPath $env:RAFFICA_SOFFICE).Path }
    $cmd = Get-Command soffice -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($p in @("$env:ProgramFiles\LibreOffice\program\soffice.exe", "$env:LOCALAPPDATA\Programs\LibreOffice-admin\program\soffice.exe")) {
        if (Test-Path -LiteralPath $p) { return $p }
    }
    throw 'soffice not found: pass -Soffice <path to soffice.exe> or set RAFFICA_SOFFICE.'
}
$soffice = Find-Soffice

if (-not $Commit) {
    $Commit = (& git -C $PSScriptRoot rev-parse --short HEAD 2>$null)
    if ($LASTEXITCODE -ne 0 -or -not $Commit) { $Commit = 'unknown' } else { $Commit = $Commit.Trim() }
    $dirty = (& git -C $PSScriptRoot status --porcelain --untracked-files=no 2>$null)
    if ($dirty) { Write-Warning 'the working tree has uncommitted changes: the commit column of the rows names a tree this run did not use. Commit first.' }
}

function Get-Descendants {
    param([int]$ProcessId)
    $all = Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId
    $found = [System.Collections.Generic.List[int]]::new()
    $queue = [System.Collections.Generic.Queue[int]]::new(); $queue.Enqueue($ProcessId)
    while ($queue.Count -gt 0) {
        $current = $queue.Dequeue()
        foreach ($c in $all | Where-Object { $_.ParentProcessId -eq $current }) { $found.Add([int]$c.ProcessId); $queue.Enqueue([int]$c.ProcessId) }
    }
    $found
}

function Invoke-Convert {
    <# One soffice run. Returns the elapsed milliseconds, or $null when it failed or had to be stopped. #>
    param([string]$InFile, [string]$Target, [string]$InFilter)
    $work = Join-Path ([IO.Path]::GetTempPath()) ('soffice-run-' + [guid]::NewGuid().ToString('N'))
    $profile = Join-Path $work 'profile'
    $outDir = Join-Path $work 'out'
    New-Item -ItemType Directory -Path $profile, $outDir | Out-Null
    $psi = [Diagnostics.ProcessStartInfo]::new($soffice)
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $psi.ArgumentList.Add('-env:UserInstallation=file:///' + ($profile -replace '\\', '/'))
    $psi.ArgumentList.Add('--headless')
    if ($InFilter) { $psi.ArgumentList.Add('--infilter=' + $InFilter) }
    $psi.ArgumentList.Add('--convert-to'); $psi.ArgumentList.Add($Target)
    $psi.ArgumentList.Add('--outdir'); $psi.ArgumentList.Add($outDir)
    $psi.ArgumentList.Add($InFile)
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $p = [Diagnostics.Process]::Start($psi)
    $stdout = $p.StandardOutput.ReadToEndAsync(); $stderr = $p.StandardError.ReadToEndAsync()
    $result = $null
    try {
        if (-not $p.WaitForExit($TimeoutSeconds * 1000)) {
            Write-Warning "soffice (process $($p.Id)) ran longer than $TimeoutSeconds s; stopping it and its children (processes this script started)."
            foreach ($id in (Get-Descendants $p.Id)) { Stop-Process -Id $id -Force -ErrorAction SilentlyContinue }
            Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        }
        else {
            $ms = $sw.Elapsed.TotalMilliseconds
            $outFile = Get-ChildItem -LiteralPath $outDir -File | Select-Object -First 1
            if ($p.ExitCode -eq 0 -and $outFile -and $outFile.Length -gt 0) { $result = $ms }
            else { Write-Warning "soffice exit code $($p.ExitCode), output $(if ($outFile) { $outFile.Length } else { 'missing' }) bytes: $($stderr.Result.Trim())" }
        }
    }
    finally {
        $p.Dispose()
        # the profile folder holds the lock of a process that may still be ending: a few tries
        for ($i = 0; $i -lt 10; $i++) {
            try { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction Stop; break } catch { Start-Sleep -Milliseconds 500 }
        }
    }
    $result
}

$csvFilter = 'CSV:44,34,76,1'   # separator comma, text delimiter ", UTF-8, import from line 1
$plan = @(
    @{ Name = 'soffice-open-convert/firewall-1m.csv->xlsx'; File = 'firewall-1m.csv'; Target = 'xlsx'; Filter = $csvFilter }
    @{ Name = 'soffice-open-convert/formulas.xlsx->csv'; File = 'formulas.xlsx'; Target = 'csv'; Filter = $null }
    @{ Name = 'soffice-open-convert/formulas-1m.xlsx->csv'; File = 'formulas-1m.xlsx'; Target = 'csv'; Filter = $null }
)
if ($Cases) { $plan = @($plan | Where-Object { $n = $_.Name; $Cases | Where-Object { $n -like $_ } }) }

$culture = [Globalization.CultureInfo]::InvariantCulture
$os = (Get-CimInstance Win32_OperatingSystem); $osText = '{0} {1}' -f $os.Caption.Trim(), $os.Version
$version = (Get-Item -LiteralPath $soffice).VersionInfo.ProductVersion
"soffice: $soffice (product version $version)"
$rows = [System.Collections.Generic.List[string]]::new()
$failed = 0
foreach ($case in $plan) {
    $in = Join-Path $Data $case.File
    if (-not (Test-Path -LiteralPath $in)) { Write-Warning "no $in"; $failed++; continue }
    $times = [System.Collections.Generic.List[double]]::new()
    $bad = $false
    for ($i = 1; $i -le ($Warmup + $Runs); $i++) {
        $ms = Invoke-Convert $in $case.Target $case.Filter
        if ($null -eq $ms) { $bad = $true; break }
        '{0} run {1}{2}: {3:0} ms' -f $case.Name, $i, $(if ($i -le $Warmup) { ' (warm-up)' } else { '' }), $ms
        if ($i -gt $Warmup) { $times.Add($ms) }
    }
    if ($bad) { $failed++; Write-Warning "$($case.Name) failed; no row"; continue }
    $s = $times | Sort-Object
    $n = $s.Count
    $median = if ($n % 2 -eq 1) { $s[($n - 1) / 2] } else { ($s[$n / 2 - 1] + $s[$n / 2]) / 2 }
    $date = Get-Date -Format 'yyyy-MM-dd'
    $rows.Add(('{0},{1},{2},libreoffice,{3},{4},{5},{6},ms,{7}' -f $date, $Machine, $osText, $case.Name,
        $median.ToString('0.###', $culture), $s[0].ToString('0.###', $culture), $s[$n - 1].ToString('0.###', $culture), $Commit))
    '{0}: median {1:0} ms (min {2:0}, max {3:0})' -f $case.Name, $median, $s[0], $s[$n - 1]
}
$header = 'date,machine,os,engine,metric,median,min,max,unit,commit'
$Out = [IO.Path]::GetFullPath($Out, (Get-Location).Path)
$outDir = Split-Path -Parent $Out
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$text = (@($header) + $rows) -join "`n"
if ($Append -and (Test-Path -LiteralPath $Out)) { [IO.File]::AppendAllText($Out, ($rows -join "`n") + "`n", [Text.UTF8Encoding]::new($false)) }
else { [IO.File]::WriteAllText($Out, $text + "`n", [Text.UTF8Encoding]::new($false)) }
exit $(if ($failed -gt 0) { 1 } else { 0 })
