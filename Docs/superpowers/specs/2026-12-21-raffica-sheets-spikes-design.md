# Raffica Sheets – Spikes before the spec (milestone 5)

Status: approved by the owner on 2026-12-21 · Date: 2026-12-21 · Author: brainstorming session (M5)

Items marked **(call)** are decisions made by the author of this document, not by the owner. The owner should check them. Everything else was said by the owner on 2026-12-21 or is settled in a document this one names.

## 1. Intent

Milestone 5 decides what Raffica Sheets is and which formula engine it uses, and writes the Sheets spec. As for Write (milestone 4, `2026-11-12-raffica-write-spikes-design.md`), the decisions rest on measured spikes, not on reading: first the spikes, then the spec brainstorm with the owner, then the spec's milestones in the roadmap (owner, 2026-12-21: approach "spikes first, then the spec").

Why spikes first: the research of 2026-12-21 points to an own C# engine, but no engine and no grid of the kind Sheets needs has been measured on the owner's machines. The Write spike changed a decision the reading alone would have made differently (Rust layout gained nothing and cost memory); an engine chosen without a measurement could fail the speed promise after the spec has ordered its milestones around it.

## 2. What the owner wants from Sheets (input for the spec, not decided here)

From the brainstorm of 2026-12-21:

1. **CSV import is the main path.** The owner mostly imports CSV files, for example exports of firewall rules, and sometimes works with sheets that hold formulas.
2. **CSV is a way in, not a format to keep.** After the import the owner saves the result as Excel (XLSX) or only analyses it and throws it away. Sheets does not have to write a CSV back byte for byte (call: Save as CSV exists as a plain export).
3. **The analysis is colour rules, sort and filter.** Values coloured by rules (conditional formatting, created and edited in Sheets, not only shown from a file), sorting and filtering rows.
4. **The core of what Excel can do must work.** Formulas, formatting, several sheets and the usual commands; files from Excel open and look right.

The author's reading for the spec (proposals the owner did not object to; the spec brainstorm confirms or changes them):
- **Values stay as they are in the file.** Excel turns a port range like `1-2` into a date, `1.10` into `1.1` and `0443` into `443`; Sheets keeps such values as text unless the user chooses a type for the column. The import shows what it detected (encoding, separator, decimal mark, column types) and what it left as text; the separator and the decimal mark are chosen per file, never taken from the system locale.
- **First release, the "Excel core":** several sheets, cell entry and formatting, number formats, sort and filter, freeze panes, find and replace, tables, conditional formatting (create, edit, show), undo without a 100-step limit, print and PDF, and about 100 to 150 of the most used functions including XLOOKUP and spilling dynamic arrays. Pivot tables and charts are kept and shown when an Excel file has them; creating and editing them comes later.

What the research found is in `reports/Spreadsheet apps and Sheets engine.md` (2026-12-21, sources inline; not committed, the spec quotes what it uses). The points this design builds on:
- Every other spreadsheet fails on one axis: Excel on interface lag and silent data conversion, LibreOffice Calc on its translated model (pivot and conditional formatting lost on XLSX save), ONLYOFFICE on recalculation speed, WPS on trust, Gnumeric on platforms, Google Sheets and the new apps on the cloud and on XLSX.
- HyperFormula is now proprietary and out. IronCalc (Rust, MIT or Apache-2.0, v0.9.1, about 498 function names) has no C interface and owns a whole workbook model of its own; Formualizer (Rust, MIT or Apache-2.0, 0.18.0, "400+ functions", dependency graph by region, incremental recalc) is closer to a plain calc engine but young, with one main author and weekly breaking releases. Neither ships a C ABI. The C# options (ClosedXML's CalcEngine, NCalc, XLParser) are narrow or only grammars.
- **An XLSX file stores each formula's last result.** If Sheets never recalculates on open, a file shows Excel's values from the first second, and missing functions are a gradual cost instead of a gate. This is the same idea as Write's cached field results.
- No Avalonia grid fits: TreeDataGrid needs a commercial licence since 11.2.0 and has no merged cells or spill; the grid is drawn by Sheets itself, as Write's pages are.
- No public speed benchmark of spreadsheets exists; Raffica measures against Excel and LibreOffice on its own files.

## 3. Goals, non-goals, anti-goals of this milestone

Goals:
- Four spikes run on the owner's three machines and their results (numbers, logs, what failed) are recorded in `Docs/DECISIONS.md`.
- The formula engine decision (own C# engine or a Rust core) is recorded with the rule in section 5.
- The Sheets spec is brainstormed with the owner, approved, linked in the roadmap, and its milestones are entered.

Non-goals:
- No Sheets app, no Sheets UI beyond the grid spike's bare window, no document model beyond what a spike needs. Spike code is throwaway.
- No change to Raffica PDF, Write, the shell or Hosting.
- No new package in a product project. Spike projects may reference packages and crates; each gets a licence check first (suite spec, licence guardrails), also in a spike.

Anti-goals:
- A decision taken on a toy file (one sheet of plain numbers).
- A result that cannot be reproduced: every number names the command, the machine and the commit.
- Spike code that silently becomes product code. Whatever is kept later is rewritten under the Sheets milestones with tests.

## 4. The test files

All generated by one deterministic `dotnet run` generator under `spikes/sheets/testdata` (call: generated, so they carry no licence question, stay small in the repo, and every machine measures the same bytes; a fixed seed, FNV-1a for anything derived from text, never `string.GetHashCode`). Files above 1 MB are not committed; the generator writes them before a run and a `verify` command checks their SHA-256.

### 4.1 The firewall export (CSV)

A synthetic export of firewall rules in the shape real exports have (call: columns modelled on common firewall exports, no vendor's name or format copied): rule id, name, enabled, action, source zone, source address, destination zone, destination address, service, port, protocol, schedule, hit count, last hit, created, comment.

Every awkward value the owner's files hold, on purpose:
- IPv4 and IPv6 addresses, subnets (`10.0.0.0/8`), address ranges (`10.0.0.1-10.0.0.9`), `any`, and lists in one cell;
- port ranges (`1-2`, `10-12`, `8080-8090`) that Excel reads as dates, ports with a leading zero (`0443`), version-like values (`1.10`), long numeric ids (more than 15 digits), values starting with `=`, `+`, `-` or `@`;
- names with commas, quotes, semicolons, umlauts and emoji; comments over several lines;
- dates in ISO form and in German form (`21.12.2026`), empty cells, a trailing empty column.

Variants:
- **Normal:** 50,000 rules, comma-separated, UTF-8 without BOM (call: the size of a large firewall).
- **German:** the same rows with semicolons and decimal commas in Windows-1252, as a German Excel writes it, and once in UTF-8 with BOM.
- **Large:** 1,000,000 rows of the same shape (the size of a log export), for speed.

### 4.2 The workbooks (XLSX)

Written by the generator with the Open XML SDK (spike 1 of milestone 4 proved it under Native AOT for XLSX).

- **Rules workbook:** the normal firewall export as a sheet with a frozen header row, an autofilter, three conditional-formatting rules (action `deny` red, `any` in an address column amber, hit count 0 grey) and column widths. Small, for the round trip and the grid.
- **Formula workbook:** the rules sheet plus a lookup sheet (about 1,000 ports to service names) and a calculation sheet:
  - per rule: `XLOOKUP` and `VLOOKUP` of the service name, `INDEX`/`MATCH`, text functions on the address (`LEFT`, `FIND`, `MID`, `SUBSTITUTE`, `TRIM`, `LEN`), `IF`/`IFERROR`/`AND`/`OR`;
  - per zone pair: `COUNTIFS` and `SUMIFS` of hit counts;
  - a running sum down 50,000 rows (`=SUM($M$2:M2)`, the n² dependency case);
  - a chain of 10,000 cells each depending on the one before;
  - volatile cells: `NOW`, `TODAY`, `OFFSET`, `INDIRECT`;
  - spilling arrays: `FILTER` of the deny rules, `UNIQUE` of the services, `SORT` and `SORTBY`, `SEQUENCE`, and a `LET`.
- **Big formula workbook:** 1,000,000 rows with a copied (shared) formula per row, to measure load, memory and full recalc at size.

**Excel is the rule** (as Word was for Write): the generator writes formulas without results; a script opens each workbook in Excel on the owner's Windows PC, recalculates fully and saves a copy (`tools/excel-recalc.ps1` in the spike folder, call). Excel's saved values are the expected results of spike 1, and Excel's copy is the file the open and grid spikes read on the Windows PC, so it carries cached values the way real files do. Excel's copies are larger than 1 MB and stay on the PC (their SHA-256 in the spike README); on the Linux laptop and the Intel Mac the spikes read the generator's workbooks, which write a placeholder cached value for every formula, so the file has the shape of an Excel save (call, from the plan: timing depends on the shape, not on the values; the PC times both files, so the difference is recorded).

## 5. The spikes

All spike code lives under `spikes/sheets/<name>/` (call), outside `Raffica.slnx`, under the existing `spikes/Directory.Build.props` and `spikes/Directory.Packages.props` (no repo analyzers, no central package management, versions pinned per project). A spike may reference `src/Raffica.Core`; it never references an app, the shell, Hosting or a Write library. Each spike has a `README.md` with its command and result.

The binding machines are the owner's measurement machines (Windows: Ryzen 7 7800X3D; Linux: HP ProBook, Core i5-8265U, CachyOS, on mains power; macOS: the Intel Mac). For speed the **Linux laptop is binding** (the slowest), the others are recorded, as in milestone 4. Every timing is from a Native AOT publish, the median of 10 runs after 2 warm-up runs, with machine, command and commit. A run on the laptop records the power state (mains, governor), since a run on battery is about twice as slow.

### Spike 1: formula engine, C# against Formualizer

Question: does an own C# engine meet the speed limits on the formula workbooks, and does a Rust core (Formualizer) earn its cost?

Two candidates calculate the same workbooks behind one C# interface (load the cells and formulas, full recalc, set a value and recalc incrementally, read a rectangle of values):

- **C#:** an own engine built for the spike: a formula parser for Excel's grammar (A1 and R1C1 references, ranges, whole columns, cross-sheet references, defined names, the spill operator `#`), operators and Excel's comparison and coercion rules, the functions the formula workbook uses (about 40; the list is in the spike's README), a column-block cell store with shared formula groups, a dependency graph with a range index (so a range like `$M$2:M2` is not 50,000 single edges), incremental recalc of only the dirty part, cycle detection, volatile cells, and spill for the dynamic-array functions.
- **Rust: Formualizer** (call: the Rust candidate, because it is a calc engine with a dependency graph and incremental recalc; IronCalc owns a full workbook model, which Sheets would have to mirror edit by edit). A minimal `extern "C"` layer written for the spike, built as a static library per target and linked into the AOT executable with `<DirectPInvoke>` and `<NativeLibrary>`; Rust is installed with `rustup` on the three machines (as in milestone 4). If Formualizer cannot be driven as a plain engine over values pushed from C#, the spike records what the mirror costs instead.

**IronCalc** is not a speed candidate (call), but it is read and used: the spike records how it recalculates (a persistent graph or on demand, from its source) and runs the formula workbook through its Python binding as a third opinion on the results. Its 331 MIT/Apache test workbooks are looked at as a possible later oracle.

Measured for each candidate, on each machine:

| Metric | What | Limit (call) |
|---|---|---|
| Load | cells and formulas of the formula workbook into the engine, graph built | recorded, and for the big workbook |
| Full recalc | every formula of the formula workbook, and of the big one | recorded, and compared with Excel's full recalc (spike 4) |
| Edit, few dependents | set one input cell that about ten formulas depend on, recalc, read the changed values | ≤ 16 ms on the Linux laptop |
| Edit, many dependents | set a lookup value that 50,000 formulas read, recalc | recorded, and compared with Excel |
| Viewport read | read 5,000 values (a full screen with room) from C# | ≤ 2 ms on the Linux laptop |
| Memory | working set after load and recalc of the big workbook | recorded |
| Native size | what the candidate adds to a published executable | recorded |
| Correctness | every cell of the formula workbook against Excel's saved value (numbers to 15 significant digits, text exact, error kinds equal, spill ranges equal) | every cell equal, or each difference explained |

**Decision rule (call, Write's rule):** if both candidates meet every limit, **C# wins**: one language, one toolchain, one model, no native build on four targets and no extra Mach-O signing. Rust wins only if C# misses a limit that Rust meets. If neither meets the limits, the spike records why and the spec decides with the owner.

**A fair comparison (call):**
- **Tuning.** The C# candidate is measured, profiled and gets one round of optimisation (spike code, the same rules), then measured again; a limit it misses after that round is missed. Formualizer is used as released (the newest version when the spike starts, pinned), configured as its documentation says, with its parallel evaluation measured both on and off; it is not patched.
- **What each computes.** The speed rows are compared on the formulas both candidates compute. A function or feature Formualizer lacks is recorded, not added in Rust; the spec weighs the gap. The correctness row counts as a limit for the decision: a candidate that gives a different result than Excel on a formula it computes, without an explanation (a documented Excel quirk the spike did not implement), misses it.

### Spike 2: reading, CSV import and XLSX open

Question: how fast can Sheets get a file's first screen and the whole file into memory, and does an XLSX round trip keep what it did not touch?

- **CSV:** a streaming reader that detects the encoding (UTF-8 with and without BOM, UTF-16, Windows-1252), the separator, the quote and the decimal mark from the first rows, types each column without changing a value (the rules of section 2: anything that would lose characters stays text), and stores the cells in the column blocks of spike 1. The 1,000,000-row file is read in parallel chunks after the first screen (call: the first screen is read first and alone).
- **XLSX:** a hand-written low-allocation reader over the package layer (`System.IO.Packaging` with `XmlReader`, numbers parsed from spans), against the Open XML SDK's `OpenXmlReader` as the control; shared strings, styles, shared formulas and cached values read; sheets loaded lazily, the active sheet first. A save writes the changed sheet back and keeps every other part byte-identical (the guard of milestone 4.1, compared part by part).

| Metric | What | Limit (call) |
|---|---|---|
| CSV first screen | process start to the first 100 rows parsed and typed, headless, large firewall file | ≤ 100 ms on the Linux laptop |
| CSV whole file | the large file in memory, with column types | recorded, compared with Excel and LibreOffice (spike 4) |
| CSV fidelity | every cell of the three variants equals the generator's value | every cell equal |
| XLSX first screen | process start to the first 100 rows of the active sheet with cached values and styles | ≤ 100 ms on the Linux laptop |
| XLSX whole file | the big formula workbook, both readers | recorded; the hand-written reader within 2× of a raw `XmlReader` pass over the same parts |
| Round trip | change one cell, save, compare | untouched parts byte-identical; Excel opens the saved file without a repair (owner's PC, by script) |
| Memory | working set with the large CSV and the big workbook loaded | recorded |

### Spike 3: the grid

Question: does a self-drawn Avalonia grid scroll a million rows with colour rules smoothly on all three systems, and how fast are sort and filter?

A bare Avalonia 12 window (no shell, no ribbon) with a grid drawn through `ICustomDrawOperation` and SkiaSharp, as Write's `PageDrawOperation` draws pages: the visible rows and columns found by prefix sums over heights and widths, an immutable snapshot of the viewport handed to the render thread, shaped text cached per string and style, a frozen header row and column as separate clip regions, text that overflows into empty neighbours, a few merged cells, the General number format and the formats the test files use (call: the spike does not render every Excel format). It shows the large firewall file and the rules workbook with its three conditional-formatting rules evaluated for the visible cells.

| Metric | What | Limit (call) |
|---|---|---|
| Scroll | frame time while scrolling the large file by wheel and by dragging the scroll bar, 1,000 frames | p95 ≤ 16 ms, p99 ≤ 25 ms on the Linux laptop (Write's scroll limit) |
| Jump | Ctrl+End and back on the large file | the next frame within 50 ms |
| Sort | sort the 1,000,000 rows by a text column and by a number column | ≤ 1 s on the Linux laptop |
| Filter | show only rows whose address column contains a text | ≤ 300 ms on the Linux laptop |
| Colour rules | the three rules over the visible cells | inside the scroll frame budget; a rule that needs the whole column (duplicates) recorded separately |
| Memory | working set with the large file shown | recorded |

The grid is looked at on a real display on each machine (owner, or Claude with scripted real input on the Windows PC and hosted runners, as for Write): text sharpness at 100, 125 and 150 % scaling, the frozen header, overflow, the colour rules.

### Spike 4: Excel and LibreOffice as the reference

Question: what are the numbers Sheets has to beat, and what do Excel and LibreOffice do with the owner's kind of file?

- **Excel on the Windows PC,** by PowerShell automation (as `tools/word-*.ps1` drives Word; never force-kill Excel): time to open each test file, a full recalc (`CalculateFull`), the edit cases of spike 1 and a save; Excel's saved values for spike 1. Excel's import of the firewall CSV (double-click open and the import from text) is recorded cell by cell: which values it changed (the ground truth for the "values stay as they are" promise).
- **LibreOffice on all three machines,** headless where it can be timed (open and convert), recorded as the control.
- **Probes** the spec needs (Excel, by script): how Excel treats `fullCalcOnLoad`, a formula with no cached value, and a file Sheets saved with a stale cached value; how it stores the dynamic-array metadata (`metadata.xml`, the `cm` attribute), checkboxes and Sheet Views, and whether they survive the spike-2 round trip.

## 6. After the spikes

1. The results go into `Docs/DECISIONS.md`: one entry per spike, plus the formula engine decision with the rule and the numbers.
2. The Sheets spec is brainstormed with the owner, starting from section 2 and the research report, and written to `Docs/superpowers/specs/YYYY-MM-DD-raffica-sheets-design.md`. It splits Sheets into milestones (5.1, 5.2, …), which are entered in the roadmap.
3. The roadmap ticks the tasks and the acceptance criterion of milestone 5 with their proof.

**Scope change (call, recorded in the roadmap on the milestone branch):** the roadmap's goal names "IronCalc or an own one"; the spike's Rust candidate is Formualizer for the reason in spike 1, and IronCalc is read and used as a third opinion. Milestone 5's task list gains the four spikes, as milestone 4's did.

## 7. Constraints

- Everything in English. GPL-3.0-or-later; every package and crate gets a licence check first (Formualizer and its crates, IronCalc's Python package, the Open XML SDK, SkiaSharp, Avalonia).
- The product build, tests and format check stay green and untouched (`spikes/` is outside `Raffica.slnx`; `dotnet format` is not run on it).
- **The binding numbers come through `measure.yml`** (owner, 2026-12-21): a temporary target `sheets-spikes` runs the published spikes on the owner's runners (Windows PC, Linux laptop, Intel Mac), the grid spike on the real display of each, and uploads the result files. `measure.yml` builds only commits on `main` or `dev`, so the spike code is merged to `dev` first (as `spikes/write` was), and the target is removed again when the results are recorded (call). The Rust toolchain is already on the three machines (milestone 4). Hosted runners are a record only. Nothing else in CI changes (call).
- **Installs (owner, 2026-12-21):** LibreOffice on the Windows PC, the Linux laptop and the Intel Mac, and IronCalc's Python package (pip) on the Windows PC.
- Excel exists only on the owner's Windows PC; those checks run there by script (Claude, as the Word checks of Write), with date and machine recorded.
- No document text from a real file of the owner is committed or printed; the test files are generated.

## 8. Left to the builder

- The structure of each spike project, the generator code, how timings are taken (Stopwatch, BenchmarkDotNet where it fits).
- The exact function list of the C# candidate, as long as it covers the formula workbook.
- How the C layer over Formualizer is shaped, as long as both candidates sit behind the same C# interface.
- The order of the spikes (the generator and the Excel copies come first, because every spike reads them).

## 9. Calls and open questions

Calls, for the owner to check: the tuning and correctness rules of the comparison (spike 1); the generated test files and their sizes (50,000 and 1,000,000 rows); Formualizer as the Rust candidate and IronCalc as a third opinion; Write's decision rule; the limits in the tables (taken from Write where a Write limit exists: 16 ms an edit, 100 ms the first screen, p99 25 ms scrolling; sort 1 s, filter 300 ms and viewport read 2 ms set by the author); the `sheets-spikes` target of `measure.yml` removed after the results are recorded; the spike folder `spikes/sheets`.
