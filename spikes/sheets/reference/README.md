# LibreOffice as the reference (spike 4, the LibreOffice half)

How long does LibreOffice take to open the Sheets test files? Recorded as the control next to Excel (`../excel/README.md`) on the three machines. Throwaway spike code (spec: `Docs/superpowers/specs/2026-12-21-raffica-sheets-spikes-design.md`, section 5, spike 4).

| File | What |
|---|---|
| `libreoffice-times.ps1` | Windows: `pwsh libreoffice-times.ps1 <data dir> <out csv>` |
| `libreoffice-times.sh` | Linux and macOS: `bash libreoffice-times.sh <data dir> <out csv> <machine label> [commit]` |
| `results/libreoffice-times.csv` | the rows of the Windows PC |

## What is timed

"**Open and convert**", not open alone: `soffice --headless --convert-to ...` has no open-only mode, so the time is the wall clock of one whole process, from its start to its exit. It contains the start of LibreOffice with a new user profile, the load, the export and the write. Each run has its own user profile folder (`-env:UserInstallation=file:///<temp>`) and its own output folder, so no run profits from another's profile or cache; 2 warm-up runs are dropped and the median, minimum and maximum of 10 runs are written (the file cache is warm after the first run, as in the Excel runs).

| Metric | The command |
|---|---|
| `soffice-open-convert/firewall-1m.csv->xlsx` | `--infilter=CSV:44,34,76,1 --convert-to xlsx` (separator comma, text delimiter `"`, UTF-8, from line 1) |
| `soffice-open-convert/formulas.xlsx->csv` | `--convert-to csv` (the first sheet) |
| `soffice-open-convert/formulas-1m.xlsx->csv` | `--convert-to csv` (the first sheet) |

The result columns are those of every spike result: `date,machine,os,engine,metric,median,min,max,unit,commit`, engine `libreoffice`, unit `ms`, machine `windows-i5-9500t`, `linux-hp-probook` or `intel-mac`. The commit is a clean commit: commit the scripts, then measure (the scripts warn about uncommitted changes), then commit the results. A run longer than 900 s is stopped (that process and its children, by process id) and the case has no row; the exit code is 1. The Linux laptop's rows are valid on mains power only (read `/sys/class/power_supply` and the governor, as the former `sheets-spikes` job of `measure.yml` did).

The CSV filter options are for the speed run, not for fidelity: LibreOffice's default import converts numbers, dates and leading zeros (as Excel does, see `../excel/README.md`); that is not examined here.

## Install (owner agreed: LibreOffice on the three machines)

- **Windows PC (done 2026-12-22):** `winget install` needs a UAC elevation and the session could not give it (exit 1602, "You cancelled the installation"; a per-user install is refused by the MSI with 1603, it writes to HKLM). The official package was downloaded by `winget download --id TheDocumentFoundation.LibreOffice -e` from `download.documentfoundation.org` (LibreOffice 26.8.3, `LibreOffice_26.8.3.1_Machine_X64_msi_en-US.msi`, 376,311,808 bytes): winget verified the installer hash against its manifest (`0e6918c273eabbdbbd800ee0dacbbf130a14c13c2e4cec861b06dd59e015bf94`, equal to the SHA-256 computed afterwards) and the Authenticode signature is valid (`CN=The Document Foundation`). The MSI was then **extracted without elevation** (an administrative install: `msiexec /a <msi> /qn TARGETDIR=%LOCALAPPDATA%\Programs\LibreOffice-admin`, 1.5 GB), which registers nothing (no file types, no start menu, no uninstaller); delete that folder to remove it. The script finds it there. This is the same program files as a normal install; what a normal install adds (registry, file associations, the Visual C++ runtime that winget would also fetch if missing) is not part of it. A normal install is `winget install --id TheDocumentFoundation.LibreOffice -e` from an elevated shell.
- **Linux laptop and Intel Mac (owner):** install LibreOffice from the distribution or the Document Foundation (`pacman -S libreoffice-fresh` on CachyOS, the `.dmg` from libreoffice.org on the Mac; the macOS `soffice` is `/Applications/LibreOffice.app/Contents/MacOS/soffice`, the script finds it). Then `bash spikes/sheets/reference/libreoffice-times.sh artifacts/spikes/sheets spikes/sheets/reference/results/libreoffice-times-<machine>.csv <machine> ` after the generator has run on that machine. It ran on both through the binding runs of 2026-12-22 ("Binding results of spike 4" above); before that it had been checked with `bash -n` and with a fake `soffice` on Windows only.

A first start of `soffice --headless --version` with the default profile hung on the Windows PC (stopped by its process id); every command here names a fresh profile, which does not.

## Binding results of spike 4 (three machines, `a85338f3`, 2026-12-22)

LibreOffice on the three machines through the binding runs (`../README.md`, "The binding runs"; `results/<machine>/libreoffice-times.csv`, 10 runs after 2 warm-ups, "open and convert" with a new profile per run, see "What is timed"); Excel on the Windows PC only (`../excel/README.md`, Results, commit `02bcbfab`, 2026-12-21, **reference only**: that Excel reports itself as unlicensed). Spike 4 has no limits of its own; these are the numbers Sheets is compared with.

| Case | Windows PC (LibreOffice 26.8.3.1) | Linux laptop | Intel Mac | Excel, Windows PC (open alone) | Sheets on the Linux laptop |
|---|---:|---:|---:|---:|---|
| `firewall-1m.csv` | 194.8 s (to XLSX) | 123.4 s | 220.0 s | not measured (a 1,000,000-row import had not finished after 31 minutes) | first screen 8.5 ms, whole file 2.1 s (`../reading/README.md`) |
| `formulas.xlsx` | 28.3 s (to CSV) | 10.0 s | 20.1 s | 14.8 s (13.1 s Excel's own copy) | Formualizer load and recalc 2.0 s, C# 3.9 s (`../engine/README.md`) |
| `formulas-1m.xlsx` | 65.5 s (to CSV) | 36.0 s | 62.5 s | 19.8 s (21.7 s Excel's own copy) | first screen 9.4 ms, whole active sheet 10.0 s (span reader) |

- LibreOffice's numbers include its start with a new profile, the recalculation of the generator's placeholder values and the export; they are an upper bound of its open time, not a like-for-like comparison with Excel's `Workbooks.Open` or with Sheets' readers.
- The binding Windows rows agree with the earlier ones (`results/libreoffice-times.csv`, the same PC): 194.8 against 195.1 s, 28.3 against 28.3 s, 65.5 against 67.3 s.
- The Excel side (timings, the CSV import per kind, the probes) ran on the Windows PC only; its answers are in `../excel/README.md` and in `Docs/DECISIONS.md`, "Raffica Sheets: CSV import and XLSX open (M5)" and "Raffica Sheets: what Excel does with Sheets' files (M5)".

## Results (Windows PC, 2026-12-22)

**Machine label corrected (2026-12-22):** the Windows PC of these spikes is an HP ProDesk 600 G5 Mini with an Intel Core i5-9500T (6 logical processors, 31.8 GiB). The earlier rows and this README named it "Ryzen 7 7800X3D" (labels `windows-7800x3d`, `Windows Ryzen 7 7800X3D` and `windows-pc`), which was wrong; the labels were corrected to `windows-i5-9500t` (`Windows Intel Core i5-9500T` in the Excel rows), the numbers are unchanged. The owner's Ryzen PC of the Write measurements is another machine.

Windows Intel Core i5-9500T, Windows 11 Pro 10.0.26300, LibreOffice 26.8.3.1 (administrative extract, see Install), 10 runs after 2 warm-ups per case, commit `dc87e755`, `results/libreoffice-times.csv`. Excel's open of the same files (`../excel/README.md`, Results) was 19.8 s for `formulas-1m.xlsx` and 14.8 s for `formulas.xlsx` (open alone); the two are not the same measurement (below).

| Metric | Median | Min | Max | Unit |
|---|---:|---:|---:|---|
| `soffice-open-convert/firewall-1m.csv->xlsx` | 195,091 | 194,789 | 196,805 | ms |
| `soffice-open-convert/formulas.xlsx->csv` | 28,306 | 28,136 | 28,513 | ms |
| `soffice-open-convert/formulas-1m.xlsx->csv` | 67,317 | 65,341 | 73,467 | ms |

- **Read these as "open and convert, with a new profile", not as open alone.** The CSV case includes writing a 1,000,000-row XLSX, the XLSX cases include a recalculation (the generator's files hold placeholder values and LibreOffice calculates them) and writing the CSV; the process start with a fresh profile is in every run. The numbers are an upper bound of LibreOffice's open time and the order of magnitude Sheets has to beat, not a like-for-like comparison with Excel's `Workbooks.Open`.
- The third case rose from 65.3 to 73.5 s over its 12 runs (the cause was not investigated; the max is that drift, not an outlier).
- No row failed and no process had to be stopped.

**Values equal Excel's, and what LibreOffice shows for the probe files: `sheets-read lo-check`** (reading spike, `Probe/LoCheck.cs`; the numbers below are its output, `results/lo-check.txt`, Native AOT build, 2026-12-22). It runs `soffice --headless --convert-to csv` with a fresh profile for every conversion and prints counts and the values of the probe files only:

```
sheets-read lo-check --probes artifacts/spikes/sheets/probe --data artifacts/spikes/sheets [--soffice <path>]
```

It runs on the Linux laptop and the Mac too (it finds `soffice` through `--soffice`, `SOFFICE`, the PATH or the macOS application folder); `--data` needs `formulas.xlsx` and Excel's copy in `excel/` for the value comparison (without it the comparison says NOT RUN). Parameters of the comparison, all in the code: all sheets exported (`--convert-to 'csv:Text - txt - csv (StarCalc):44,34,76,1,,0,false,false,false,false,false,-1'`, one file per sheet), the `Calc` sheet, columns A to K (the volatile column L left out), rows 2 to 3,000, numbers equal within a relative 1e-9 after a decimal comma is read as a point (LibreOffice writes the system's decimal mark; this PC is German), text equal, logicals as TRUE and FALSE. Exit 0 when nothing differs.

- `formulas.xlsx` against Excel's own copy: **32,989 cells compared (11,996 numbers, 20,993 texts and logicals), 0 differ.** Not a full comparison: the spill columns and the later rows are not compared.
- The probe files of `sheets-read probe` (column B, rows 1 to 3, results 6 / 9 / yes; "cache" means the cached value was shown, "calculated" the formula's result):

| Probe file | Cached B1 / B2 / B3 | LibreOffice shows |
|---|---|---|
| `fullcalc.xlsx` (`fullCalcOnLoad="1"`) | 999 / 999 / `stale` | 999 / 999 / yes: the flag does not make LibreOffice recalculate the numbers |
| `novalue.xlsx` | none | 6 / 9 / yes: calculated |
| `stale.xlsx`, `stale-nocalcpr.xlsx`, `stale-asexcel.xlsx` | 999 / 999 / `stale` | 999 / 999 / yes |
| `stale-appxml.xlsx` (`stale.xlsx` plus `docProps/app.xml`, Application `sheets-testdata` as in the generator's files) | 999 / 999 / `stale` | 999 / 999 / yes: the `app.xml` changes nothing |
| `stale-zerocache.xlsx` (`stale.xlsx` with the generator's cache shape `<v>0</v>`, no type) | 0 / 0 / 0 | 6 / 9 / yes: calculated |
| `stale-generatorshape.xlsx` (both) | 0 / 0 / 0 | 6 / 9 / yes: calculated |

**Which factor decides (one-variable controls, shown by the table):** adding `docProps/app.xml` with the generator's Application value to `stale.xlsx` changes nothing (999 stays), while changing only the cache from 999 / 999 / `stale` to the placeholder 0 / 0 / 0 makes LibreOffice calculate. So the cache values decide, not `app.xml`. That explains why the generator's own files (placeholder `<v>0</v>`) are recalculated by LibreOffice and equal Excel's values, and why the probe files with a non-zero stale number are not. Not shown: whether only a cache of exactly 0 is recalculated or other small or typed values are too, and why (LibreOffice's source was not read). A cached text result (`t="str"`) was calculated in every file in which it occurred. What follows is limited to what the files show: **a file with a non-zero stale cached number shows that number in LibreOffice while Excel recalculates it** (`../excel/README.md`), so the cached values Sheets writes must be right, not just present; a placeholder 0 is not trusted by LibreOffice.
