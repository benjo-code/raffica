# Raffica Sheets spikes (milestone 5)

Throwaway spikes that answer the open technical questions before the Sheets spec (design: `Docs/superpowers/specs/2026-12-21-raffica-sheets-spikes-design.md`, plan: `Docs/superpowers/plans/2026-12-21-milestone-05-sheets-spikes-spec.md`).

Spike code never becomes product code. This folder is outside `Raffica.slnx`; `spikes/Directory.Build.props` and `spikes/Directory.Packages.props` stop the repository's build settings and central package management from applying. Every spike project pins its package versions itself. `global.json` still applies. `dotnet format` does not run on `spikes/`.

| Folder | Spike | Result (binding runs of 2026-12-22 on `a85338f3`; the Linux laptop binds) |
|---|---|---|
| `testdata/` | the generator of every test file (firewall CSVs, three workbooks, `manifest.json`) | deterministic, `verify` ok on the three machines; see `testdata/README.md` |
| `engine/` | spike 1, the formula engine: the shared harness (`ISheetEngine`, checks, timed runs), the C# candidate, Formualizer behind a C layer, IronCalc as a third opinion | both candidates meet every limit on the Linux laptop (edit with few dependents C# 3.66 ms, Formualizer 7.63 serial and 12.11 parallel, limit 16; viewport read 0.027 and 0.64 ms, limit 2) and both give 0 of 607,352 cells different from Excel (Windows PC); **C# wins by the rule**; see `engine/README.md` |
| `reading/` | spike 2, reading: CSV import (encoding, separator, typing, no formulas), XLSX open with a hand-written `XmlReader` reader against the Open XML SDK and a raw pass, the round-trip save | the six checks pass on the three machines; first screen CSV 8.5 ms and XLSX 9.4 ms on the Linux laptop (limit 100; the Mac 83 ms), span reader 1.85x the raw pass (limit 2x; the Mac 1.91x); Excel opens the saved files without repair; see `reading/README.md` |
| `grid/` | spike 3, a self-drawn Avalonia grid over 1,000,000 rows: scroll, jump, sort, filter, colour rules | every limit met on the Linux laptop (thumb drag p99 20.0 and 23.3 ms against 25 is the closest); sort by text in ICU collation 872 ms on the laptop, 956 ms on the Windows PC and 1,363 ms on the Mac (limit 1 s; missed there), ordinal 177 ms; see `grid/README.md` |
| `excel/` | spike 4, Excel on the Windows PC as the reference: recalculated copies, timings, CSV import behaviour, probes | Excel changes 12.8 % of the cells of the German CSV files silently and makes formulas of cells starting with `=`; it recalculates every file that does not say Excel wrote it; the spill probe and the checkbox are open (Excel is unlicensed on the PC); see `excel/README.md` |
| `reference/` | spike 4, LibreOffice as the reference: the time to open and convert the test files, headless | open and convert with a new profile on the Linux laptop: the 1,000,000-row CSV 123 s, `formulas.xlsx` 10 s, `formulas-1m.xlsx` 36 s (Windows PC 195, 28, 65 s; Mac 220, 20, 62 s); see `reference/README.md` |
| `machines/` | the `machine.txt` of each binding run | the power state, processor, memory and tool versions of each machine |

The results and the engine decision are the four M5 entries of `Docs/DECISIONS.md` (2026-12-22): "Raffica Sheets: the formula engine (M5)", "... CSV import and XLSX open (M5)", "... the grid (M5)" and "... what Excel does with Sheets' files (M5)".

## The binding runs (the former `measure.yml` target `sheets-spikes`)

The numbers that bind came from the owner's three machines through a **temporary** target of `.github/workflows/measure.yml` (its own job `sheets-spikes`; the job `measure` was unchanged except for an `if`). The target was added with the spike code (squash commit `a85338f3`, "feat(spikes): Sheets spikes and their measure target (M5)") and **removed again on 2026-12-22** once the results were recorded (commit "ci(measure): remove the Sheets spike target"); the workflow file of `a85338f3` is the history of the job. It built the commit of the dispatch ref (or of the optional `ref` input, checked by the rules of the other targets), so the spike code was merged to `dev` first.

The runs that are recorded (all on `a85338f3`; the CSVs are in `*/results/<machine>/`, the machine notes in `machines/<machine>.txt`):

| Machine | Label | Run |
|---|---|---|
| Linux laptop (HP ProBook, Core i5-8265U, CachyOS, on mains power: `Mains power online (1 = plugged in): 1`, governor `powersave` with `balance_performance`) | `linux-hp-probook` | `measure.yml` run [51100752017](https://github.com/benjo-code/raffica/actions/runs/51100752017), green |
| Intel Mac (Core i5-6360U, 8 GiB, macOS 15.8.2, on AC power) | `intel-mac` | `measure.yml` run [50990162832](https://github.com/benjo-code/raffica/actions/runs/50990162832), green |
| Windows PC (HP ProDesk 600 G5 Mini, Core i5-9500T, Windows 11 Pro) | `windows-i5-9500t` | **by hand**, the same steps in the same order from a worktree of `a85338f3`: this PC has no `raffica-measure` runner |

To run the job again, restore it from `a85338f3` into `measure.yml` on `dev` (the workflow builds only commits of `main` or `dev`) and dispatch it per platform (`-f target=sheets-spikes`), one machine at a time; `macos-hosted` was refused (a hosted virtual machine is no measuring machine and the grid spike needs a real display).

What the job did, in order (it stopped at the first failing step; a failed check is a finding, not something to skip):

1. Validates `ref`, checks out the commit, writes `machine.txt` (OS, processor, memory, GPU, the power state: on Linux the governor, `Mains power online` and the temperature; **a run on the Linux laptop on battery fails at once**; on Windows a runner that is not in an interactive session fails too, and on Linux one with no `DISPLAY` and no `WAYLAND_DISPLAY`, because the grid opens a window; on macOS nothing checks it, so the runner must be started from the logged-in (Aqua) session), the measured commit and the versions of `dotnet`, `cargo`, `rustc` and the path of `soffice`. A missing tool fails the run naming it.
2. Generates and verifies the test data (`testdata`, about 340 MB under `out/`, which the next checkout cleans away), runs the tests of the Formualizer shim and builds it with `cargo build --release --locked`.
3. Publishes with Native AOT for the platform's RID (`win-x64`, `linux-x64`, `osx-x64`): `sheets-engine` twice (`-p:LinkFormualizer=false` for the C# rows and `native-size`, with the shim for the Formualizer rows), `sheets-read`, `sheets-grid` and `sheets-grid` with `-p:SheetsCulture=true`. A trim or AOT warning (`IL2xxx` or `IL3xxx`) in a publish log fails the step. A tracked file that changed since the checkout fails the run (every row names the commit).
4. Checks: `sheets-engine check` for both engines (without `--excel`: no Excel here, the Excel comparison is the Windows PC's result in `engine/README.md`), `sheets-read check`, `sheets-grid --check` for both builds.
5. Timed runs (10 runs after 2 warm-ups, `--commit` the first 8 characters of the measured commit, `--machine` `windows-i5-9500t`, `linux-hp-probook` or `intel-mac`; the job's own map still named the Windows label `windows-7800x3d`, wrong like the other old labels, but the Windows run did not go through the job): the C# engine, the Formualizer engine with `FZ_PARALLEL=0` and with `FZ_PARALLEL=1`, the reading spike, the grid with `--measure all` in Avalonia's default and in the software rendering (one file), the culture build with `--measure sort`, and last `reference/libreoffice-times` (a missing `soffice` fails, with a message).
6. Uploads one artifact, `sheets-spikes-<platform>` (also after a failed or cut-off run, so what was measured is kept): `machine.txt`, `engine-csharp.csv`, `engine-formualizer.csv`, `engine-formualizer-parallel.csv`, `reading.csv`, `grid.csv`, `grid-culture.csv`, `libreoffice-times.csv` and `engine-check/` (the diff files of the checks).

Not part of the job: Excel (its scripts run on the Windows PC by hand, `excel/`), IronCalc (Python, a third opinion on the Windows PC only), the look at the grid on a real display (`grid/CHECKLIST.md`) and `sheets-read lo-check` (it needs Excel's copy for the comparison). LibreOffice has to be installed on the machine (`reference/README.md`, "Install"), and the Windows runner needs `pwsh` (PowerShell 7) as well as Windows PowerShell. **The job limit is 240 minutes:** the 12 runs of the three LibreOffice cases alone take about an hour on the Windows PC (`reference/README.md`), so a slower machine can be cut off in that last step; the artifact then holds everything before it.

## Licence checks (suite spec, "License guardrails")

- **DocumentFormat.OpenXml 3.5.1** (`testdata/`, used by `verify` to open the packages; the generator writes the parts as XML text itself): MIT.
- **DocumentFormat.OpenXml 3.5.1** (`engine/Engine.Common`, reading the workbooks for the engine spike): MIT. The C# engine candidate uses nothing but the .NET base library.
- **DocumentFormat.OpenXml 3.5.1** (`reading/`, the SDK control reader only): MIT; it brings **System.IO.Packaging 10.0.2** (MIT), which the hand-written reader and the raw pass open the package with.
- **reference/** (a script driving the owner's installed LibreOffice, MPL-2.0, The Document Foundation; only a reference program, no package and nothing of it is linked or shipped).
- **excel/** (PowerShell scripts driving Excel through COM): no package; Excel is the owner's installed product and only a reference.

## Excel copies (Windows PC)

The copies Excel wrote with `excel/excel-recalc.ps1` (after `CalculateFull`) stay on the PC in the git-ignored `artifacts/spikes/sheets/excel/`. Excel 16.0 build 20625 (16.0.20625.20232), German UI.

| File | SHA-256 |
|---|---|
| `rules.xlsx` | `ed83bc2f9e2f9010d470659c13543fae8fcbd5ccfe6a06719fe6ab36a1f3513a` |
| `formulas.xlsx` | `a73e5216dd588639bcd394e1149d81284d66e46a031a1c2fc57ace776515a955` |
| `formulas-1m.xlsx` | `875b53ab3b930867207863d5a8613f45a4f62c4eb0d9c7d9235848f195c52922` |
