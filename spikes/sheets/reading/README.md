# Reading (spike 2): CSV import, XLSX open and the round trip

Can Sheets show the first screen of a large CSV or XLSX file within 100 ms, read the whole file in the background, keep every value of a CSV as it was written (no formula, no lost leading zero), and save a changed XLSX so that only the changed sheet part differs? Throwaway spike code (spec: `Docs/superpowers/specs/2026-12-21-raffica-sheets-spikes-design.md`, section 5, spike 2). The cells go into the column store of spike 1 (`engine/Engine.CSharp/Store/ColumnStore`, referenced and **not changed**: see "Calls made").

| File | What |
|---|---|
| `ReadBench.csproj` | the executable `sheets-read` (Native AOT); references `Engine.CSharp` for `ColumnStore` |
| `Csv/CsvSniffer.cs` | `CsvSniffer.Detect(head)`: encoding, separator, quote and decimal mark from the first 64 KiB |
| `Csv/CsvRecords.cs` | the record parser over bytes (`CsvRecordParser`: fields as slices, quotes, doubled quotes, line breaks inside quotes) |
| `Csv/ColumnTyper.cs` | the column type rule (Number, Date, Bool only when every value parses and prints back exactly; else Text) |
| `Csv/CsvReader.cs` | the import: the first screen, then the rest in parallel chunks |
| `Shared/BulkSheet.cs` | writes cells straight into the store's blocks (one block look-up per 1,024 rows, not one dictionary call per cell) and per-cell style indices |
| `Xlsx/SpanXlsxReader.cs` | the hand-written XLSX reader (`System.IO.Packaging` + `XmlReader`, values from spans) |
| `Xlsx/SdkXlsxReader.cs` | the control: the Open XML SDK's `OpenXmlReader` |
| `Xlsx/RawXmlPass.cs` | the floor: a plain `XmlReader.Read()` loop over the same parts |
| `Xlsx/XlsxBook.cs`, `PackageIndex.cs` | what the readers share: the workbook in the store, styles (date detection), formulas, the lazy shared strings, the cell sink |
| `Xlsx/SheetWriter.cs` | the save: every zip entry copied, only the changed sheet part rewritten |
| `Xlsx/PartCompare.cs` | the round-trip proof: decompressed parts compared, package structure checked |
| `Probe/ProbeFiles.cs`, `ProbeCheck.cs`, `LoCheck.cs` | the Excel probe files of spike 4 (`probe`), the checks that each file has the property it claims and the negative controls of those checks (`probe-check`), the round trip of an Excel-saved file (`probe-roundtrip`) |
| `Checks.cs`, `Program.cs` | the checks, the timed runs and the child processes they time |
| `results/` | the CSVs of the timed runs |

## Commands

```
# build and publish (Windows: the folder "Microsoft Visual Studio\Installer" must be on PATH for vswhere)
dotnet publish spikes/sheets/reading -c Release -r win-x64 -o artifacts/spikes/sheets-read/win-x64

# the checks: exit 0 when all pass, 1 at the first failure, 2 for bad input
sheets-read check --data artifacts/spikes/sheets [--excel artifacts/spikes/sheets/excel] [--work <dir>]

# the timed runs (refused with exit 2 unless the executable is a Native AOT publish)
sheets-read run --data artifacts/spikes/sheets [--excel artifacts/spikes/sheets/excel] --runs 10 --warmup 2 --machine <label> --commit <sha> --out spikes/sheets/reading/results/<file>.csv

# the probe files of the Excel probes (spike 4; excel/excel-probes.ps1 opens them): fullcalc, novalue, stale, stale-nocalcpr, stale-asexcel, stale-appxml, stale-zerocache, stale-generatorshape, spill
sheets-read probe --out artifacts/spikes/sheets/probe --data artifacts/spikes/sheets     # writes, checks, runs the negative controls; exit 0 / 1 / 2
sheets-read probe-check --out artifacts/spikes/sheets/probe --data artifacts/spikes/sheets
sheets-read lo-check --probes artifacts/spikes/sheets/probe --data artifacts/spikes/sheets   # LibreOffice on the probes, formulas.xlsx against Excel's copy (see reference/README.md)
sheets-read probe-roundtrip --file <excel-saved.xlsx> --out <saved.xlsx>                # one cell through SheetWriter; only the sheet part may differ

# Excel opens the saved files without repair (Windows PC, needs Excel; exit code = number of files that failed)
pwsh spikes/sheets/excel/excel-open-check.ps1 artifacts/spikes/sheets/roundtrip/rules-saved.xlsx artifacts/spikes/sheets/roundtrip/rules-excel-saved.xlsx
```

`--data` is the generator's folder (`dotnet run --project spikes/sheets/testdata -c Release -- generate`), `--excel` the folder of Excel's recalculated copies (`excel/excel-recalc.ps1`, Windows PC only; on the Linux laptop and the Mac the check and the run go without it). The round trip writes its files into `--work` (default `<data>/roundtrip`). The `run` command starts `sheets-read csv-load` and `sheets-read xlsx-load` as child processes, one per sample.

The JIT refusal of `run` asks `JitInfo.GetCompiledMethodCount() > 0`: `RuntimeFeature.IsDynamicCodeSupported`, which the engine spike's `run` asks, is **false in a plain JIT build too**, because `PublishAot` writes its feature switch into the `runtimeconfig.json` of every build; the first version of this spike started a full timed run under the JIT that way.

## The checks (`Checks.cs`)

1. **EncodingDetected:** `firewall-50k.csv` is UTF-8 with `,` and decimal point, `firewall-50k-de-1252.csv` Windows-1252 with `;` and decimal comma, `firewall-50k-de-utf8bom.csv` UTF-8 with BOM, `;` and decimal comma. Also synthetic heads: zip bytes and a head full of control bytes are refused, a German head of ASCII only gives `;` and `,` (provisional UTF-8), a tab head gives tab, a UTF-16 LE BOM is detected (and refused for reading, see the limits), and a file whose first 64 KiB are ASCII and whose later bytes are Windows-1252 is read as Windows-1252 in the end.
2. **CsvFidelity:** every cell of the three 50k variants equals `firewall-50k.values.tsv` (the generator's oracle; the decimal-comma column of the German variants as written, `?` where Windows-1252 has no character), also when read in 4 KiB chunks (1,709 chunks, no sequential fallback, so the quote-aware chunk split is exercised on every multi-line comment), and `firewall-1m.csv` reads 1,000,001 records whose first 50,001 equal the oracle.
3. **NoFormulaFromCsv:** the 800 cells of the formula-like kinds (leading `=`, `+`, `-`, `@`) are text in all three variants, and no store block holds a formula.
4. **ColumnTypesKeepText:** the port-range, leading-zero port, version-like and long-id columns (`manifest.json`, awkward kinds) are Text, the hit count Number, the ISO last-hit column Date; a small file of 16-digit ids below 2^53 is Text and its 15-digit column Number.
5. **RoundTripKeepsUntouchedParts:** `rules.xlsx` (and Excel's copy with `--excel`) is read with the span reader, three cells are changed (a number in `M3`, a text with `&` and `<` in `B4`, a new cell in the empty `N2`) and saved with `SheetWriter`; `PartCompare` finds only `/xl/worksheets/sheet1.xml` changed (decompressed), entries in the same order, every relationship resolving and every content type present; the saved file read back has every cell equal but the three, which hold the new values.
6. **ReadersAgree:** the span and the SDK reader give the same sheets, active sheet, date styles and, for every cell, the same value (numbers bitwise), style index and formula text (shared formulas expanded), for `formulas.xlsx` and Excel's copy of it.

## CSV

- **Encoding** (`CsvSniffer`, first 64 KiB): a BOM decides (UTF-8, UTF-16 LE or BE; UTF-32 is refused). Without one: NUL bytes mean UTF-16 when at least 90 % of the byte pairs have the zero in the same position, else the file is **refused as binary** (not guessed); more than 1 % C0 control bytes other than tab, line feed, form feed and carriage return is refused as binary too. A head of ASCII only is **provisional UTF-8**: when a later chunk is not valid UTF-8 the whole file is read again as Windows-1252 (`FellBackTo1252`). A head that is valid UTF-8 (an incomplete sequence at its end is allowed) is UTF-8, anything else Windows-1252. UTF-16 is detected and refused for reading in this spike (transcoding is the follow-up, see the limits).
- **Separator and quote:** the separator is the one of `,` `;` tab `|` that gives the most of the first 50 records the same field count (more than one field); the quote is `"` (or `'` when no field starts with `"` and some start with `'`). The **decimal mark** comes from the columns whose values are all plain numbers: `,` when such a column has a comma and no point; with none, `,` for a `;` file and `.` otherwise.
- **Typing** (`ColumnTyper`): a column is Number, Date or Bool only when **every** non-empty value parses and prints back exactly as written and has at most 15 significant digits, as Excel keeps (so `08080`, `1.10`, `1-1024`, `3.2.1` and a 16-digit id stay Text, also one a double holds exactly; `1,5` is 1.5 only in a decimal-comma file); dates are `YYYY-MM-DD` or `DD.MM.YYYY` (one style per column) from 1900-03-01 on; Bool is `TRUE`/`FALSE`. Everything else is Text. A quoted field is typed by its content; one with a doubled quote inside, or text after its closing quote, counts as Text.
- **No formula from a CSV:** a cell that starts with `=`, `+`, `-` or `@` is **text, never a formula** (and the typer makes `-5` a number only when the whole column is numbers). **Excel does the opposite**: a double-clicked CSV turns such cells into formulas (`excel/README.md`, CSV import behaviour), which is the classic CSV-injection hole; Raffica must not.
- **Reading:** the first screen reads the head buffer (64 KiB, from `ArrayPool`, grown when a record is longer) and parses the header and the first 100 records, types them provisionally and writes them into a store. Then the rest is read in pooled segments (size `rest / (2 × processors)` clamped to 256 KiB to 16 MiB); each segment ends at the last record end found by a **quote-parity scan** (a line feed after an even number of quotes), so a line break inside a quoted comment never splits a record; the segments are parsed in parallel, each checking that it ends at a complete record (else the file is read again sequentially). Then the column types are decided over all segments, and the columns are written into a new store in parallel (column-local string dictionaries, merged into the pool once).

## XLSX

- **The span reader:** the package through `System.IO.Packaging`, the workbook, its relationships and the active sheet (`workbookView activeTab`) first, styles (`cellXfs` number formats, built-in date formats 14 to 22 and 45 to 47, custom codes with date letters outside quotes and brackets), then the active sheet with one `XmlReader` (atomized name table, element and attribute names compared by reference). Attribute values (`r`, `t`, `s`) and the text of `v` are taken as `XmlReader.Value` and parsed as spans (`double.TryParse`, the A1 parser of spike 1, `int.TryParse`); only text goes into the string pool. (The first version copied them into a reused buffer with `ReadValueChunk` to avoid the string; that was slower, see "Optimisation round".) **Shared strings are read lazily**: a cell that asks for index *n* pulls items until *n* is there, so the first screen reads only the head of the string table. Shared formulas are kept as one entry per group (the master's text), each follower cell holding the group id; a cell's text is made when asked for, by moving the relative references (`FormulaShift` of spike 1). Cached values of formulas are read as values; `t="str"` with an empty `<v/>` (Excel's own files, a formula that gives "") is an empty text. Other sheets are read when asked (`LoadSheet`).
- **The SDK reader** (control): `SpreadsheetDocument` for the workbook and styles, `OpenXmlReader` with `LoadCurrentElement` for every cell and every string item, into the same sink.
- **The raw pass** (floor): the same parts, the same settings, a bare `Read()` loop; for the first screen it reads the rows and the head of the string table the span reader would.
- **First screen** = the active sheet's rows with index below 101 (the header row and 100 data rows), every style and shared string they need, in the store, in a fresh process. It **includes** the process start (runtime start of the Native AOT executable), opening the package (zip central directory), the workbook part and its relationships, the styles part and, for the CSV, the encoding and format detection and the provisional column types. It **excludes** drawing (no grid, spike 3), the rest of the sheet and of the string table, other sheets, defined names, and for the CSV the final column types (the first screen's types are those of its 100 rows; the whole file can turn a column back to Text). Timed from right before `Process.Start` in the parent until the child's line arrives on its standard output (`*-first-screen`); the child's own count from the OS start time of its process is the `*-in-process` row.

## The round trip (`SheetWriter`, `PartCompare`)

The save copies the package entry by entry with `System.IO.Compression.ZipArchive`: every entry other than the changed sheet is read decompressed and written again in the same order with the same name and time (`CompressionLevel.Optimal`; the compressed bytes may differ, the decompressed ones do not), and the sheet part is rewritten by a byte-level splice of its `sheetData`: each changed cell is replaced in place (its `s` attribute kept), a new cell or row is inserted in order, and everything else of the part stays byte for byte. Numbers are written with `R`, text as an inline string (`t="inlineStr"`, so the shared-string part need not change), logicals with `t="b"`; a cell that is the master of a shared formula is refused. The file is written next to the target and moved into place. No Open XML SDK serialisation is involved, so no part is re-serialised by the SDK. `PartCompare` compares every entry decompressed (streamed byte for byte), the entry order, every internal relationship target and the content types.

## Licences (suite spec, "License guardrails")

- **DocumentFormat.OpenXml 3.5.1**: MIT (the SDK control reader only).
- **System.IO.Packaging 10.0.2** (from the SDK's dependencies): MIT.
- Nothing else; `System.IO.Compression` and `System.Xml` are part of .NET.

## Binding results (three machines, `a85338f3`, 2026-12-22)

The binding runs (`../README.md`, "The binding runs"): Native AOT publish of `a85338f3`, the generator's files (no Excel copy on the Linux laptop and the Mac, so the `excel/` rows are not in these CSVs), median of 10 runs after 2 warm-ups, each run a fresh child process, CSVs `results/<machine>/reading.csv`. **The Linux laptop is binding** (on mains power, `../machines/linux-hp-probook.txt`); the Windows PC (by hand with the job's steps) and the Intel Mac are recorded. `sheets-read check` (the six checks, without `--excel`) passed on all three before the timed runs.

| Metric | Limit | Reader | Windows PC | Linux laptop | Intel Mac | Verdict |
|---|---|---|---:|---:|---:|---|
| CSV first screen, `firewall-1m.csv` (process start to the first 100 rows) | ≤ 100 ms | csv | 24.5 | **8.5** | 83.2 | met (the Mac with 17 ms of room) |
| XLSX first screen, `formulas-1m.xlsx` | ≤ 100 ms | span | 20.8 | **9.4** | 83.2 | met (the Mac with 17 ms of room) |
| | (control) | sdk | 128.8 | 60.1 | 211.3 | |
| | (floor) | raw | 19.6 | 9.3 | 82.9 | |
| span reader over the raw pass, whole `formulas-1m.xlsx` | ≤ 2 | span | 1.851 | **1.846** | 1.912 | met (the Mac with little room) |
| CSV fidelity, no formula from a CSV, encodings, column types, round trip, readers agree | every cell equal | | pass | **pass** | pass | met |
| CSV whole file, `firewall-1m.csv` (ms) | recorded | csv | 2,027 | 2,121 | 3,373 | |
| XLSX whole active sheet and all shared strings (ms) | recorded | span | 10,887 | 10,043 | 12,662 | |
| | | sdk | 49,691 | 43,456 | 58,482 | |
| | | raw | 5,883 | 5,440 | 6,621 | |
| round-trip save of `rules.xlsx`, three cells (ms) | recorded | span | 516 | 444 | 605 | |
| working set, `firewall-1m.csv` read whole (MiB) | recorded | csv | 1,134 | 1,049 | 809 | |
| working set, `formulas-1m.xlsx` read whole (MiB) | recorded | span / sdk / raw | 476 / 467 / 18 | 491 / 494 / 27 | 434 / 461 / 26 | |
| native size of `sheets-read` (MiB) | recorded | | 31.33 | 28.29 | 28.43 | |

- The Mac (Core i5-6360U, 2 cores, 8 GiB) has its first screens inside the limit but close to it, and both are near the raw floor there (82.9 ms): the time is the process start and the package open, not the reader. Its ratio 1.91 is inside 2 with little room.
- On the Linux laptop the child's own count from the start time of its process (`*-in-process` rows: 13.3 ms CSV, 15.3 ms span) is higher than the parent's timing from `Process.Start` (8.5 and 9.4 ms) and spreads more (up to 18 and 19 ms); the judged rows are the parent's. Why the in-process count is higher there was not looked into.
- The Windows rows of this run agree with the earlier ones (`results/reading.csv`, the same PC): first screens 24.5 and 20.8 ms against 24.7 and 20.5 ms, ratio 1.85 against 1.84.
- Excel opened the saved round-trip files without repair (Windows PC, `excel/excel-open-check.ps1`, on `11542be4`; no Excel elsewhere).

## Results (Windows PC)

**Machine label corrected (2026-12-22):** the Windows PC of these spikes is an HP ProDesk 600 G5 Mini with an Intel Core i5-9500T (6 logical processors, 31.8 GiB). The earlier rows and this README named it "Ryzen 7 7800X3D" (labels `windows-7800x3d`, `Windows Ryzen 7 7800X3D` and `windows-pc`), which was wrong; the labels were corrected to `windows-i5-9500t` (`Windows Intel Core i5-9500T` in the Excel rows), the numbers are unchanged. The owner's Ryzen PC of the Write measurements is another machine.

Windows PC (Intel Core i5-9500T, Windows 11), Native AOT publish of `11542be4` (`results/reading.csv`; the optimisation round is `eb1a93c7`, the 15-digit typing fix after it is `11542be4`), median of 10 runs after 2 warm-ups, each run a fresh child process; `results/reading-first.csv` holds the same run of `d330363f`, before the optimisation round. Limits from the spec (binding on the Linux laptop, not run in this task; here indicative):

| Metric | Reader | Result | Limit |
|---|---|---|---|
| CSV first screen, `firewall-1m.csv` (141 MB) | csv | **24.7 ms** (21.4 in-process) | 100 ms |
| CSV whole file | csv | 2.02 s | none |
| XLSX first screen, `formulas-1m.xlsx` (596 MB sheet XML, 95 MB shared strings) | span | **20.5 ms** (19.0 in-process) | 100 ms |
| | sdk | 128.4 ms | (control) |
| | raw | 19.5 ms | (floor) |
| XLSX whole active sheet and all shared strings | span | 10.94 s | |
| | sdk | 49.46 s | |
| | raw | 5.93 s | |
| span over raw, whole file | | **1.84** (before the round 2.24) | within 2x |
| Excel's copy of `formulas-1m.xlsx`: first screen span / sdk / raw | | 20.9 / 102.9 / 19.8 ms | 100 ms |
| Excel's copy: whole span / sdk / raw, span over raw | | 11.11 / 49.73 / 6.07 s, **1.83** (before 2.22) | within 2x |
| Round-trip save of `rules.xlsx` (three cells, 26 MB sheet part) | span | 521 ms | none |
| Working set after reading whole: `firewall-1m.csv` / `formulas-1m.xlsx` span, sdk, raw | | 1,136 / 476, 491, 18 MiB | none |
| Native AOT executable | | 31.2 MiB | |

Both first screens meet the 100 ms limit by a wide margin; the span reader's first screen is within 2 ms of the raw floor (the head of the string table and 101 rows). The SDK reader is above 100 ms already for the first screen and takes 4.5 times the span reader for the whole file. The checks passed on the same build (`sheets-read check --data artifacts/spikes/sheets --excel artifacts/spikes/sheets/excel`, exit 0), and Excel opened both saved round-trip files without repair (`excel/excel-open-check.ps1`, exit 0; the broken control file exit 1).

### Optimisation round

The first timed run (`results/reading-first.csv`, `d330363f`) missed the ratio: span over raw 2.24 (2.22 on Excel's copy). The profile build (`dotnet publish ... -p:SheetsProfile=true`, symbol `PROFILE`, `Shared/Profile.cs`: time spent reading and interning shared strings; the timed build has none of it) showed the shared strings at about 2.0 s of the 13.5 s (1.27 s reading, 0.72 s interning) and the sheet at the rest. The change (`eb1a93c7`): attribute values and the text of `v` and `f` are taken as `XmlReader.Value` instead of being copied into a reused buffer with `ReadAttributeValue` and `ReadValueChunk`. In `XmlTextReaderImpl`, `ReadAttributeValue` builds the attribute's string anyway and adds a value node, and `ReadValueChunk` puts the reader into its chunked mode for each value, so the "no string" path cost more than the short string. Profile build: 13.5 s, then 11.85 s with the attribute change, 11.0 s with the value change too. Tried and dropped: non-concurrent GC (`ConcurrentGarbageCollection=false`), 11.66 s and 120 MB more working set. Not tried (the round allows one change set): reading the shared strings on a second thread beside the sheet (about 2 s of the span reader's time, but then the comparison with a one-thread raw pass says less), and a parser over the decompressed bytes without `XmlReader` (that is another reader, not this one).

### Awkward values of the firewall CSV (`manifest.json`, 200 cells each unless noted)

| Kind | Result |
|---|---|
| `ipv4`, `ipv6`, `subnet`, `addressRange`, `any`, `list` | Text, as written |
| `portRange` (`1-1024`), `leadingZeroPort` (`08080`) | Text, as written (the port column is Text) |
| `versionLike` (`3.2.1`) | Text, as written (no date, no number) |
| `longId` (51 rule ids of 16 digits or more) | Text, as written (no 15-digit rounding) |
| `leadingEquals`, `leadingPlus`, `leadingMinus`, `leadingAt` | Text, as written; no formula in the store (800 cells) |
| `comma`, `quote`, `semicolon` | Text, as written (quoting and doubled quotes undone) |
| `umlaut`, `emoji` | Text, as written in UTF-8; Windows-1252 has `?` where the generator wrote one (no emoji in 1252) |
| `multilineComment` | Text with its line breaks, one record; also when a 4 KiB chunk boundary falls inside it |
| `isoDate` | Date in the last-hit column (serial number, shown as `YYYY-MM-DD`); Text in the created column, which mixes ISO and German dates |
| `germanDate` (created column, mixed with ISO dates) | Text, as written (one date style per column) |
| `emptyCell`, `trailingEmptyColumn` | empty |

All of it is checked cell by cell against `firewall-50k.values.tsv` (`CsvFidelity`); the hit count column is Number (with decimal comma in the German variants).

## Calls made

- **`ColumnStore` unchanged.** The readers write through `Shared/BulkSheet` into the store's public block arrays (one block look-up per column and 1,024 rows); a column is created with one `Set` and that placeholder is cleared, and `Finish` sets the last cell again so the store's extent is right. Per-cell style indices live beside the store (`StyleColumns`), because the store has no style.
- **Shared formulas** are one entry per group (the master's text), each cell of the group holds the group's id; a cell's text is made when it is asked for (`FormulaShift`). `ReadersAgree` compares the expanded text of every cell.
- **First screen** = the rows with index below 101 (the header and 100 data rows) of the active sheet or the CSV, with their strings and styles, timed from the parent's `Process.Start` to the child's line (see "XLSX", "First screen"). The child's own count from the OS start time is recorded as `*-in-process` beside it.
- **Excel's copy** of `formulas-1m.xlsx` is a second input of the same three readers: rows `xlsx-*/excel/formulas-1m.xlsx` with the reader as `engine` (the brief's example named an engine `excel-copy`; the reader is the engine here and the file label says whose file it is).
- **The ratio rows** `span-over-raw/<file>` divide the medians of `xlsx-whole` (span by raw) per input; the limit is judged on the generator's file and on Excel's copy alike.
- **UTF-16** CSV files are detected (BOM, or NUL bytes in one position of nearly every byte pair) and refused with a message; reading them needs a transcoding step that is the follow-up, not part of this spike. Binary garbage is refused, never guessed.
- **The round trip writes text as an inline string** (`t="inlineStr"`), so the shared-string part stays byte-identical and only the sheet part changes; a real save may add to the shared strings instead and then changes two parts. Numbers are written with the round-trip format `R`.
- **The three edits** of the round trip are a number over a number (`M3`), a text with `&` and `<` over a text (`B4`) and a new cell in a row that had none in that column (`N2`), so replace, escape and insert are all exercised.
- **Excel's open check** calls `Workbooks.Open` through `IDispatch` with named arguments (`Filename`, `UpdateLinks` 0, `ReadOnly`, `IgnoreReadOnlyRecommended`, `Notify` false, `AddToMru` false, `CorruptLoad` 0 = `xlNormalLoad`): PowerShell cannot pass `[Type]::Missing` into the gaps of the positional call. A file fails when the call throws, when the workbook's name or window caption says "Repaired"/"Repariert", or when Excel writes a repair log (`error*.xml` in `%TEMP%`). A broken control file (an unknown cell type `t="zz"` in `rules-saved.xlsx`) fails it (exit 1), so the check can fail.
- **The JIT refusal** of `run` asks `System.Runtime.JitInfo.GetCompiledMethodCount() > 0` (see "Commands").
- **RED before GREEN:** the readers and the checks were written together, not checks first; the first `check` run failed (`ReadersAgree`: Excel's `<v/>` on `Calc!E2` read as empty by the span reader and as "" by the SDK), and the fix made it pass. The 15-digit rule came later, test first: the 16-digit case of `ColumnTypesKeepText` failed ("the 16-digit id column is Number") before `11542be4` fixed the typer. The negative cases the checks contain (refused heads, the ASCII-head fallback file, the 4 KiB chunks, the broken control file of the Excel check) show that they can fail.

## Limits of this spike

- **The binding numbers** of the Linux laptop are in "Binding results" above (every limit met); the ratio has little room on every machine (1.85 to 1.91 against 2).
- **Memory:** the 141 MB `firewall-1m.csv` takes about 1.1 GiB of working set when read whole (UTF-16 strings, a string object per text cell, the pooled segment buffers that `ArrayPool` keeps); `formulas-1m.xlsx` about 470 MiB. No memory limit was set; a store that keeps text as UTF-8 or interns per column would be the lever.
- **CSV:** UTF-16 is refused (above); the separators are `,` `;` tab `|` only; a quoted field with text after its closing quote is read leniently (the quotes are removed, the rest kept, the cell is Text); a file whose first 64 KiB are ASCII and later bytes Windows-1252 is read twice.
- **XLSX:** only the active sheet is read in the timed runs (other sheets on demand); no defined names, no merged cells, no conditional formats, no rich-text formatting (the runs' text is joined), no 1904 date system, no `t="d"` dates (kept as text); shared strings must be in first-use order for the first screen to stay short (Excel and the generator write them so).
- **Round trip:** a sheet part only; a cell that is the master of a shared formula is refused; the zip entries are recompressed (equal content, not equal compressed bytes); no Open XML validation beyond Excel's open check.
