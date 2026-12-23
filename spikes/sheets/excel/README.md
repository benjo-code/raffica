# Excel as the reference (spike 4, the Excel half)

Excel's own numbers and behaviour on the Sheets test files: the expected values for the engine spike, the times Sheets has to beat, and what Excel does to the values of the firewall CSV on import. Windows only (needs Microsoft Excel); everything is driven through COM from PowerShell 7, as `tools/word-*.ps1` drives Word. Throwaway spike code (spec: `Docs/superpowers/specs/2026-12-21-raffica-sheets-spikes-design.md`, sections 4 and 5).

**Machine:** the owner's Windows PC (HP ProDesk 600 G5 Mini, Intel Core i5-9500T), Windows 11 Pro 10.0.26300, German system settings (list separator `;`, decimal comma). **Excel:** Microsoft 365, version 16.0, build 20625 (16.0.20625.20232), German interface. Rows are labelled `Windows Intel Core i5-9500T`, engine `excel`.

**Machine label corrected (2026-12-22):** the Windows PC of these spikes is an HP ProDesk 600 G5 Mini with an Intel Core i5-9500T (6 logical processors, 31.8 GiB). The earlier rows and this README named it "Ryzen 7 7800X3D" (labels `windows-7800x3d`, `Windows Ryzen 7 7800X3D` and `windows-pc`), which was wrong; the labels were corrected to `windows-i5-9500t` (`Windows Intel Core i5-9500T` in the Excel rows), the numbers are unchanged. The owner's Ryzen PC of the Write measurements is another machine.

## The scripts

All take the generator's folder (`-Data`, default `artifacts/spikes/sheets`) and run Excel hidden (`Visible` false, `DisplayAlerts` off, `ScreenUpdating` off, events off). Every script starts its own Excel, quits it in a `finally` and releases the COM objects; none ever kills a process. The process id of the Excel COM returns is checked first, before any property is set: when it was already running (the owner's), the scripts release the COM reference, change nothing, do not quit it and stop with an error, so an Excel the owner has open is left alone. Files are LF, UTF-8 without BOM.

| Script | What | Parameters |
|---|---|---|
| `excel-common.ps1` | helpers dot-sourced by the others: start and stop an Excel instance, `Open-CsvExplicit`, `Set-CellValue`, the result-row format | not run alone |
| `excel-recalc.ps1` | opens each workbook, `Application.CalculateFull()`, `SaveAs` XLSX into `-Out`; prints Excel's version and each copy's SHA-256 (also in `<Out>/sha256.txt`) | `-Data`, `-Out` (default `artifacts/spikes/sheets/excel`), `-Files` |
| `excel-times.ps1` | the timed cases below, a fresh Excel process per run, `-Warmup` runs dropped, median, min and max of `-Runs`; rows are appended per case when it is done | `-Data`, `-Excel` (the copies), `-Out`, `-Cases` (wildcards over the metric names), `-Runs` 10, `-Warmup` 2, `-Machine`, `-Commit`, `-Append`, `-List` |
| `excel-csv-import.ps1` | opens each 50k CSV variant two ways and compares every cell with the generator's exact text (`firewall-50k.values.tsv`) | `-Data`, `-Out` (default `results`), `-PerKind` 200, `-Machine`, `-Commit` |
| `excel-open-check.ps1` | opens each given XLSX read-only with `CorruptLoad` = `xlNormalLoad` (no repair) and says whether Excel accepted it without repair; used for the round-trip files of the reading spike (`reading/README.md`) | the files; exit code = number of files that failed |
| `excel-probes.ps1` | the probes of spike 4: opens the files of `sheets-read probe` and says whether Excel recalculated on open, repaired the file, kept the spill; reads Excel's dynamic-array storage; saves a workbook with a Sheet View through the object model and reads what Excel wrote; writes `results/excel-probes.txt` | `-Probes` (default `artifacts/spikes/sheets/probe`), `-Data`, `-Out` |

```
pwsh spikes/sheets/excel/excel-recalc.ps1
pwsh spikes/sheets/excel/excel-times.ps1                       # all cases but the Slow one, about 2 hours (more when the CSV imports run)
pwsh spikes/sheets/excel/excel-times.ps1 -Cases 'edit-*' -Runs 3 -Warmup 1 -Out $env:TEMP\try.csv
pwsh spikes/sheets/excel/excel-csv-import.ps1                  # about 8 minutes
```

The commit of a row is `git rev-parse --short HEAD` of the working tree the script ran in.

## Excel's copies (expected values)

`excel-recalc.ps1` produced `rules.xlsx`, `formulas.xlsx` and `formulas-1m.xlsx` in `artifacts/spikes/sheets/excel/` on 2026-12-21 (Excel 16.0 build 20625). They hold the values Excel calculated (they are the expected results of the engine spike and the files the open and grid spikes read on the PC), are larger than 1 MB and stay on the PC (git-ignored). The SHA-256 of the copies is in `spikes/sheets/README.md`. A copy is not byte-reproducible (Excel writes its own times); the values are. Volatile cells (`NOW`, `TODAY`, ...) hold the time of that run.

## The metrics of `results/excel-times.csv`

Unit ms, from a `Stopwatch` around exactly one call; the process start, the open and everything else a case needs are outside it. Median, min and max of the timed runs.

| Metric | The timed call |
|---|---|
| `open/<workbook>` | `Workbooks.Open` (read-only) of the generator's workbook until it returns |
| `open-excel-copy/<workbook>` | the same on Excel's own copy |
| `csv-open/<file>` | `Workbooks.Open` of the CSV, what a double click does: the separator and the decimal mark come from the system settings and the encoding is Excel's guess |
| `csv-open-explicit/<file>` | `Workbooks.Open(path, Format)` with the separator named (2 = comma with US number rules for the comma file, 4 = semicolon with the system's rules for the German file) |
| `calc-full/<workbook>` | `Application.CalculateFull()` on Excel's copy, opened and untouched before |
| `edit-few/formulas.xlsx` | `Lookup!E4 = 101` (10 dependent formulas) and `Application.Calculate()` together, calculation set to manual before, after an untimed `CalculateFull` |
| `edit-many/formulas.xlsx` | `Lookup!E2 = "other"` (50,000 dependent formulas) and `Application.Calculate()` together, the same way |
| `sort-address/rules-1m`, `sort-hits/rules-1m` | `Range.Sort` of the 1,000,001 rows A1:P1000001 (header row) ascending by column F (source address, text) or M (hit count, number) |
| `autofilter-contains-address/rules-1m` | `Range.AutoFilter(6, "*10.7.*")`, rows whose source address contains `10.7.`; the row `.../visible-rows` (unit `rows`) is how many data rows stayed visible |
| `save/formulas.xlsx` | `SaveAs` (xlOpenXMLWorkbook) of Excel's copy of `formulas.xlsx` to a temporary file |

Caveats to read before using a number:

- **`Workbooks.Open` returning is not "the first screen".** Excel finishes loading, and for a workbook it did not save itself (the generator's files have no cached values, no `calcChain` and no `calcPr`) it recalculates on load, so `open/formulas.xlsx` includes a calculation that `open-excel-copy/formulas.xlsx` mostly does not. What Excel draws and when is not in the number.
- **Edits are CPU time of the calculation, with the user interface off** (hidden, `ScreenUpdating` off). A visible Excel adds drawing. The volatile cells of `Calc!L2:L9` are recalculated by every `Calculate()`; they are part of the number.
- **Sort and filter run on Excel's own copy of `formulas-1m.xlsx`, `Rules` sheet, with the formula column Q deleted before the stopwatch starts** (the data of `firewall-1m.csv` as Excel typed it from the workbook: ids, ports and hit counts that are plain numbers are numbers, the rest is text). A CSV import of `firewall-1m.csv` was not usable for this (see the next section).
- **A run is a fresh process, not a cold machine:** the file system cache is warm after the first run, which is why the warm-up runs exist.

## What Excel does to the CSV (`results/excel-csv-import.csv`, `excel-csv-changes*.csv`)

Every cell of every 50k variant is compared with the generator's exact text (for the German files after the decimal comma and, for Windows-1252, after the one `?` per emoji code point, as the file holds them). A cell is *changed* when Excel did not keep it as the same text: it stored a number or a date, made a formula, turned characters into others, or dropped it. A number counts as kept when its shortest round-trip text equals the source text (`111697`, `48.5`). This PC is German, so the double click reads a file the way a German user's Excel does.

`results/excel-csv-import.csv` has one row per count; the metric is `<mode>/<file>/<name>`, unit `cells` (median, min and max are the count, it is one run), `<mode>` is `open` (`Workbooks.Open`, the double click) or `explicit` (`Workbooks.Open` with the separator named). Names: `changed-<kind>` and `total-<kind>` for the 24 kinds of the generator (`manifest.json` `awkward`), `changed-total`, `changed-none` (changed cells of no awkward kind), `formula-cells` (cells Excel made a formula of), `used-rows` and `used-columns`. `excel-csv-changes.csv` (the `open` mode) and `excel-csv-changes-explicit.csv` list the changed cells, at most 200 per kind and file: `file,row,col,kind,source,excel_value,excel_text,number_format`; `row` and `col` are 0-based like the manifest (row 0 is the header), `kind` is the awkward kind (kinds joined with `+` when a cell has two), and `source`, `excel_value` and `excel_text` write tab, line feed and backslash as `\t`, `\n` and `\\` like the values file. `excel_value` is `Value2` (a date is its serial number), `excel_text` is what the cell shows.

Changed cells per kind (of 850,017 cells, 50,001 rows by 17 columns). The two German files (Windows-1252 and UTF-8 with BOM) give the same counts both ways in, and the comma file with the comma named; a cell can be of two kinds, so the kinds do not add up to the total.

| Kind | Cells in the file | Comma file, comma named (US rules) | German files, either way in |
|---|---:|---:|---:|
| `ipv4` | 64,697 | 0 | 14,601 |
| `isoDate` | 56,667 | 56,667 | 56,667 |
| `trailingEmptyColumn` | 50,001 | 0 | 0 |
| `emptyCell` | 39,339 | 0 | 0 |
| `germanDate` | 33,333 | 0 | 33,333 |
| `any` | 10,232 | 0 | 0 |
| `subnet` | 10,066 | 0 | 0 |
| `ipv6` | 7,908 | 0 | 0 |
| `addressRange` | 6,554 | 0 | 0 |
| `list` | 5,013 | 0 | 0 |
| `portRange` | 2,174 | 891 | 891 |
| `leadingZeroPort` | 1,649 | 1,649 | 1,649 |
| `leadingMinus` | 1,245 | 0 | 0 |
| `leadingPlus` | 1,097 | 0 | 0 |
| `leadingEquals` | 1,027 | 1,027 | 1,027 |
| `versionLike` | 928 | 621 | 772 |
| `multilineComment` | 820 | 0 | 0 |
| `leadingAt` | 763 | 253 | 0 |
| `comma` | 237 | 0 | 0 |
| `quote` | 224 | 0 | 0 |
| `semicolon` | 219 | 0 | 0 |
| `umlaut` | 217 | 217 | 0 |
| `emoji` | 211 | 211 | 0 |
| `longId` | 51 | 48 | 48 |
| **all cells** | 850,017 | **61,584** | **108,988** |

The double click on the comma file (`open`, `firewall-50k.csv`) did not split it: `used-columns` 2, `used-rows` 51,641 (this PC's list separator is `;`), so nothing is compared. Cells Excel made a formula of (`formula-cells`): 1,280 in the comma file (1,027 starting with `=` and 253 starting with `@`), 1,027 in the German files.

## Findings

**Excel's CSV import (the ground truth for "values stay as they are"; this PC is German):**

- **A double click on the comma file does not split it** (2 columns, 51,641 rows: the multi-line comments also break the rows). A user has to name the separator.
- **12.8 % of the cells of the German files change** (108,988 of 850,017), the same with the double click and with the separator named, in Windows-1252 and in UTF-8 with BOM; Excel detects both encodings (no umlaut or emoji changes). The comma file in UTF-8 without BOM is read as ANSI: 217 names with umlauts and 211 with emoji come out as mojibake (`BÃ¼ro-Zugang`), with the comma named; in all, 61,584 cells change there.
- **Silent conversions** (every one of them comes with no message): ISO dates and German dates become date serial numbers (56,667 and 33,333 cells; in the comma file only the ISO ones, German dates stay text under US rules); port ranges `1-2` and `10-12` become dates (`01. Feb`, `10. Dez`: 891 cells); `0443` becomes `443` (1,649); version-like values lose their form (`1.10` becomes `1.1` or a date `10. Okt`, `3.4.10` becomes `03.04.2010`: 772 German, 621 US); 48 of the 51 identifiers of 16 digits or more are rounded to 15 significant digits (`52150115831211642` becomes `52150115831211600`).
- **In the German files 14,601 of 64,697 IPv4 addresses become numbers** (the points read as thousands separators: `172.217.115.204` is stored as `172217115204`, shown with the format `#.##0` and still looking like the address). IPv6, subnets, ranges and lists stay text.
- **A value starting with `=` becomes a formula and is evaluated** (1,027 cells: `=1+1` shows `2`, `="x"&"y"` shows `xy`); `@SUM(A1)` becomes a formula under US rules only (253 cells, not in the German files, whose function is `SUMME`). Values starting with `+` or `-` stay text. Quotes, commas, semicolons and multi-line comments survive.
- **Excel needs about 100 s for a 50,000-row CSV that has cells starting with `=`** (single exploratory opens: 85.7 s and 124 s of `Workbooks.Open` and `OpenText` of a German file; a 3,000-row sample: 62 `=` cells cost 2.5 s, 40 ms each, and without them 87 ms). A 1,000,000-row import with every column General (`Workbooks.OpenText`) had not finished after 31 minutes (started 12:42, still working at 13:13; the end was not recorded, so no time is claimed). That is why the sort and filter cases do not start from a CSV import.
- A CSV that is not split (the double click on the comma file) opens in 0.52 s (`csv-open/firewall-50k.csv`, 5 runs).

**Excel's own speed (spike numbers to beat):** `edit-few` 68.6 ms and `edit-many` 59.0 ms (set a value and `Calculate()`, 10 and 50,000 dependents, calculation in all cores), `CalculateFull` 2.4 s on `formulas.xlsx` and 0.11 s on `formulas-1m.xlsx` (one cheap shared formula over 1,000,000 rows), open 1.0 s, 14.8 s (13.1 s for Excel's own copy: the generator's file is recalculated on load, which is most of the difference) and 19.8 s (21.7 s) for `rules.xlsx`, `formulas.xlsx` and `formulas-1m.xlsx`, save of `formulas.xlsx` 3.0 s, sort of 1,000,001 rows 6.5 s by the text column and 5.4 s by the number column, autofilter 1.56 s (1,351 rows stay visible).

**Open points, not run or in doubt (nothing below is invented; each needs the owner's machine):**

1. **Excel on this PC reports itself as unlicensed** (`Application.Caption` is `Excel (Nicht lizenziertes Produkt)` checked after 15:00; a window "Anmelden, um Office einzurichten" showed on instances started from 13:23 on and one visible Excel window with that caption appeared at 14:17). The times were taken between 13:36 and 14:50, the copies at 12:25 and the CSV counts at 13:15 to 13:22; it is **not known when the state began** and whether it changes a time. An early exploratory `edit-few` of 2 runs gave 23 and 30 ms where the 10 recorded runs give 67 to 72 ms; a reason was not found (the unlicensed state is one candidate). **Office is signed in since 2026-12-23; rerun `excel-times.ps1` (about 2 hours) before these times are used as the number to beat;** the expected values (copies) and the import counts do not depend on speed.
2. **Not run: `csv-open` of the two German files, `csv-open-explicit` of the 50k files, `csv-open` and `csv-open-explicit` of `firewall-1m.csv`.** From about 14:17 on, Excel crashes (a `0xe0000002` exception in `KERNELBASE.dll`, the call returns `0x800706BE`) when it opens any CSV that splits into columns and has cells starting with `=` (the same files opened in 13:15 to 13:22); the first crash was a `Workbooks.OpenText` with a `FieldInfo` array on `firewall-50k.csv`. The double click on a CSV that is not split still works. `Workbooks.Open` of `firewall-1m.csv` by double click fails too ("the Open property cannot be assigned"; the cause was not looked into, probably more physical lines than a sheet has rows). The scripts have these cases. `excel-times.ps1` **overwrites** `results/excel-times.csv` on a full run; a run of fewer cases refuses to overwrite an existing file without `-Append`. To add the missing rows to the recorded ones, run each group on its own, always with `-Append` (the 50k imports take about 2 minutes a run, 6 runs each):

```
pwsh spikes/sheets/excel/excel-times.ps1 -Append -Cases 'csv-open/firewall-50k-de-*'
pwsh spikes/sheets/excel/excel-times.ps1 -Append -Cases 'csv-open-explicit/firewall-50k*'
```

The two 1,000,000-row cases are marked Slow, run only when named exactly and are likely to fail (`csv-open/firewall-1m.csv`: COM error) or to take hours (`csv-open-explicit/firewall-1m.csv`, one run):

```
pwsh spikes/sheets/excel/excel-times.ps1 -Append -Cases 'csv-open/firewall-1m.csv'
pwsh spikes/sheets/excel/excel-times.ps1 -Append -Cases 'csv-open-explicit/firewall-1m.csv'
```
3. **Idle Excel processes were left behind:** two instances of this task (pid 360 and 2672, started 13:23 and 12:42 by runs I stopped from outside) are still running, idle; they were asked to close (`WM_CLOSE`) and ignore it (a sign-in dialog of Office may be what keeps them open), and were not killed. They end at a log-off or restart. Everything in this folder was started with no Excel of the owner running.
4. The 1,000,000-row sort and filter start from Excel's own copy of `formulas-1m.xlsx` (the `Rules` sheet without column Q), not from a CSV import; the sort result was not read back to check the order.


## The probes (`excel-probes.ps1`, 2026-12-21 and 2026-12-22)

The questions of the spec that only Excel can answer: what does Excel do with a file another program saved? The probe files are written by `sheets-read probe --out artifacts/spikes/sheets/probe` (reading spike, `Probe/ProbeFiles.cs`); the verb checks each file from its bytes and feeds every check a file that lacks the property (nine negative controls, all detected), so a probe that does not have its property cannot pass. The small files hold `A1:A3` = 1, 2, 3 and three formulas (`SUM(A1:A3)` = 6, `A3*A3` = 9, `IF(A1>0,"yes","no")` = yes) with the cached values 999, 999 and `stale` where a file has cached values. `excel-probes.ps1` opens a copy of each read-only with `CorruptLoad` = `xlNormalLoad`, waits for `CalculationState` = `xlDone` and reads the cells without calling `Calculate`. The full output is `results/excel-probes.txt`.

**The table and the text below are the runs of 2026-12-21 and 2026-12-22, when this Excel reported itself as unlicensed. Rerun on 2026-12-23 with Office signed in (`results/excel-probes.txt` is that run, done twice):** `stale-asexcel.xlsx` is recalculated too (6 / 9 / yes), so the stale cache is kept by no probe file, and all six spills survive the round trip (`HasSpill` True, 0 of the sampled cells differ from Excel's copy). The other answers are unchanged.

| Probe file | What it has | Excel's answer |
|---|---|---|
| `fullcalc.xlsx` | `<calcPr calcId="191029" fullCalcOnLoad="1"/>`, cached 999 / 999 / `stale` | opened without repair; **recalculated on open**: 6 / 9 / yes |
| `novalue.xlsx` | the formulas with no `<v>`, the same `calcPr` without the flag | no repair; **calculated on open**: 6 / 9 / yes |
| `stale.xlsx` | stale cache, `calcPr calcId="191029"`, no flag | no repair; **recalculated on open**: 6 / 9 / yes (the stale cache is not trusted) |
| `stale-nocalcpr.xlsx` | stale cache, no `calcPr` at all (what the generator's files look like) | no repair; **recalculated on open**: 6 / 9 / yes |
| `stale-asexcel.xlsx` | as `stale.xlsx` plus `<fileVersion appName="xl" lastEdited="7" lowestEdited="7" rupBuild="30625"/>` (the element Excel writes about itself) | no repair; **the stale cache was kept**: 999 / 999 / `stale` |
| `spill.xlsx` | `formulas.xlsx` after a `SheetWriter` round trip (`Calc!N2` replaced) | no repair, 14 s to open; the edited cell reads back; **the spill cannot be judged here** (below) |

What follows for Sheets:

- **Excel recalculates every probe file on open**, whatever the flag, the `calcId` and the cache (on 2026-12-22 the unlicensed Excel had trusted `stale-asexcel.xlsx`). A file Sheets saves therefore shows Excel's results in Excel even when Sheets' cached values are stale or absent, and `fullCalcOnLoad` is not needed for that. (**Corrected 2026-12-23:** the licensed Excel recalculates the `appName="xl"` file as well, so `fileVersion` does not decide; Sheets still does not claim to be Excel.) Cached values still matter for every reader that does not calculate (previews, a CSV export, LibreOffice: see `reference/README.md`).
- **No repair prompt** for a file with formulas and no cache, a stale cache, the flag, or a round-tripped sheet with dynamic-array cells.
- `Workbook.Saved` was True after every one of these opens: Excel did not mark the read-only workbook as changed by its recalculation, so the "do you want to save" question cannot be used as the signal; the cell values are.

**Dynamic arrays.** Excel's own copy of `formulas.xlsx` stores the six spills as the generator wrote them: `<c r="V2" cm="1"><f t="array" ref="V2:Y18969">…</f>` (also `AA2`, `AC2`, `AE2`, `AG2`, `AK2`), `xl/metadata.xml` with content type `application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml` and workbook relationship type `…/relationships/sheetMetadata`; its `metadata.xml` equals the generator's except that Excel's has CRLF after the XML declaration. The `SheetWriter` round trip keeps the six `cm="1"` cells, the six `t="array"` formulas and `xl/metadata.xml` byte for byte (checked by `sheets-read probe`; every part but the edited sheet is the original's bytes). **Whether the spill survives in Excel could not be answered:** after the open, Excel reports `#NAME?` for `XLOOKUP`, `FILTER`, `UNIQUE`, `SORT`, `SEQUENCE` and `LET` (all 1,200 sampled cells of the first spill, and the other five), and `Range.HasSpill`, `SpillingToRange` and `Formula2` give no answer (`HasArray` is True: Excel read the formulas as old array formulas of the `ref` ranges). It did the same in every run of the script (2026-12-21 evening and 2026-12-22); the copies Excel made at 12:25 on 2026-12-21 hold computed values (spike 1 compares the engine with them: 0 of 607,352 cells differ). NOT ANSWERED; rerun after the owner has signed in to Office: `pwsh spikes/sheets/excel/excel-probes.ps1` (about 3 minutes, prints `SPILL ANSWER: NOT AVAILABLE` while the functions are unknown, otherwise `HasSpill` and the spill range of each anchor and a comparison of a sample with Excel's copy).

**Answered on 2026-12-23 with Office signed in:** Excel calculates the functions, and the six anchors (`V2`, `AA2`, `AC2`, `AE2`, `AG2`, `AK2`) spill the ranges the file names with no differing cell in the sample.

**Sheet Views and the checkbox.** A workbook made through the object model (a frozen first row, zoom 120, no grid lines, one named sheet view `probe-view`) and saved by Excel: the classic view is `<sheetViews><sheetView showGridLines="0" tabSelected="1" zoomScale="120" zoomScaleNormal="120" workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozenSplit"/><selection pane="bottomLeft"/></sheetView></sheetViews>` in the sheet part (`frozenSplit`, where the generator writes `frozen`); the named sheet view (`Worksheet.NamedSheetViews.Add`) is the part `xl/namedSheetViews/namedSheetView1.xml` (`<namedSheetViews xmlns="http://schemas.microsoft.com/office/spreadsheetml/2019/namedsheetviews" …><namedSheetView name="probe-view" id="{GUID}"/></namedSheetViews>`, content type `application/vnd.ms-excel.namedsheetviews+xml`), tied to the sheet **only by a relationship** of type `http://schemas.microsoft.com/office/2019/04/relationships/namedSheetView` in `xl/worksheets/_rels/sheet1.xml.rels` (no element in the sheet XML names it). A writer that drops the sheet's relationships part loses the named views silently. **Survives the round trip:** `sheets-read probe-roundtrip` (a number written into `B2` through `SheetWriter`) changes only `xl/worksheets/sheet1.xml`, the `<sheetViews>` element is byte-identical, and Excel opens the result without repair, reads `B2` = 4242, still has 1 named sheet view, the frozen pane, zoom 120 and no grid lines. **Checkbox cells: not probed.** The object model has no member for Insert > Checkbox (`Range` has no checkbox property; `CommandBars.GetEnabledMso` knows no identifier for it among 6,071 candidate names; `FormControlCheckBox` is the old form-control checkbox). Writing the XML by hand would test the hand-written XML, not what Excel writes: a checkbox cell must be made by a person in Excel once (Insert > Checkbox on `A1`, save as `excel-saved-checkbox.xlsx`), then `sheets-read probe-roundtrip --file excel-saved-checkbox.xlsx --out <file>` and `excel/excel-open-check.ps1 <file>` answer whether it survives.

## A file Excel saved, changed by another program (`excel-probe-saved.ps1`, 2026-12-23)

Excel 16.0 build 20625 saves a small workbook (`A1:A3` = 1, 2, 3; `B1` = `SUM(A1:A3)`, `C1` = `A1*2`, `D1` = `A2*3`; `fileVersion appName="xl"`, `calcId="191029"`, `calcChain.xml`); the script then changes it and opens each result with no repair.

| Change | Excel's answer |
|---|---|
| `A1` set to 10, the cached 999 left in `B1` | **the cache is trusted**: `B1` = 999, `C1` = 2 (both wrong) |
| the same with `fullCalcOnLoad="1"` | recalculated: 15 and 20 |
| the same with only the `<v>` of `B1` removed | `B1` calculated (15), `C1` still 2 |
| the formula of `C1` removed, `calcChain` unchanged | **not opened without repair** |
| the same with `calcChain` (part, relationship, content type) removed | opened |

So a writer that leaves a formula it could not recalculate sets `fullCalcOnLoad="1"`, and one that changes which cells hold formulas drops `calcChain`.

## Results

2026-12-21, commit `02bcbfab`, Windows Intel Core i5-9500T, 10 timed runs after 2 warm-ups unless the case says otherwise (`csv-open`: 5 after 1). Read the caveats above and the open points below first.

| Metric | Median | Min | Max | Unit |
|---|---:|---:|---:|---|
| `open/rules.xlsx` | 1,035 | 1,026 | 1,062 | ms |
| `open/formulas.xlsx` | 14,807 | 14,732 | 14,916 | ms |
| `open/formulas-1m.xlsx` | 19,776 | 19,606 | 22,948 | ms |
| `open-excel-copy/rules.xlsx` | 1,145 | 1,127 | 1,184 | ms |
| `open-excel-copy/formulas.xlsx` | 13,097 | 13,046 | 13,345 | ms |
| `open-excel-copy/formulas-1m.xlsx` | 21,700 | 21,515 | 22,149 | ms |
| `calc-full/formulas.xlsx` | 2,427 | 2,344 | 2,583 | ms |
| `calc-full/formulas-1m.xlsx` | 113 | 110 | 214 | ms |
| `edit-few/formulas.xlsx` | 68.6 | 66.8 | 72.4 | ms |
| `edit-many/formulas.xlsx` | 59.0 | 47.0 | 74.9 | ms |
| `save/formulas.xlsx` | 2,992 | 2,973 | 3,046 | ms |
| `sort-address/rules-1m` | 6,525 | 6,482 | 6,593 | ms |
| `sort-hits/rules-1m` | 5,416 | 5,290 | 5,559 | ms |
| `autofilter-contains-address/rules-1m` | 1,561 | 1,556 | 1,573 | ms |
| `autofilter-contains-address/rules-1m/visible-rows` | 1,351 | 1,351 | 1,351 | rows |
| `csv-open/firewall-50k.csv` | 521 | 519 | 523 | ms |
