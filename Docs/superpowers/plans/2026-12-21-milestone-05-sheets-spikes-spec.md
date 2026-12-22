# Milestone 5 – Spikes & spec for Raffica Sheets – Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The four Sheets spikes have run on the owner's three machines, their results and the formula engine decision are in `Docs/DECISIONS.md`, and the Sheets spec is approved, linked and split into milestones.

**Architecture:** Throwaway spike projects under `spikes/sheets/`, outside `Raffica.slnx`, under the existing `spikes/Directory.Build.props` and `spikes/Directory.Packages.props`. One deterministic generator writes every test file (firewall CSVs, three workbooks, a manifest). The engine spike puts both candidates (an own C# engine, Formualizer behind a small C layer, statically linked) behind one C# interface, so they differ only in the engine; the reading and grid spikes reuse the C# candidate's column-block store. Excel runs on the owner's Windows PC by PowerShell automation (expected values, Excel's timings, Excel's CSV import); the binding numbers come from a temporary `sheets-spikes` target of `measure.yml` on the owner's runners.

**Tech Stack:** .NET 10 SDK (`global.json`), Native AOT, DocumentFormat.OpenXml 3.5.1, Avalonia 12.1.6 and SkiaSharp 3.119.4 (the repo's versions, pinned per spike project), Rust stable with `rustup` and the `formualizer` crate (MIT OR Apache-2.0, the newest release when Task 5 starts, pinned in `Cargo.lock`), Python 3.12 with IronCalc's PyPI package, Excel (Microsoft 365) through COM automation, LibreOffice (`soffice --headless`).

**Spec:** `Docs/superpowers/specs/2026-12-21-raffica-sheets-spikes-design.md` (approved by the owner on 2026-12-21). Read it first; section numbers below refer to it. Background: `reports/Spreadsheet apps and Sheets engine.md` (research of 2026-12-21, not committed; the spec in Task 12 quotes what it uses).

## Global Constraints

- Everything in English: code, comments, READMEs, commits, roadmap texts, decision entries.
- Spike code is throwaway: it lives only under `spikes/sheets/`, is never referenced by `Raffica.slnx` or a product project, may reference `src/Raffica.Core/Raffica.Core.csproj` and nothing else of `src/`. The one change outside `spikes/` and `Docs/` is the temporary `sheets-spikes` target of `.github/workflows/measure.yml` (Task 10), removed again in Task 11.
- Every package or crate gets a licence check before it is added (suite spec, "License guardrails"; allowed MIT, Apache-2.0, BSD, MPL, LGPL, GPL-compatible); the check and its result are one line in the spike's `README.md`. For Rust, every crate of `Cargo.lock` with its licence.
- Limits (spec section 5), binding on the Linux laptop (on mains power): edit with few dependents ≤ 16 ms; viewport read of 5,000 values ≤ 2 ms; CSV and XLSX first screen ≤ 100 ms (process start to the first 100 rows); hand-written XLSX reader within 2× of a raw `XmlReader` pass; scroll p95 ≤ 16 ms and p99 ≤ 25 ms; jump ≤ 50 ms; sort of 1,000,000 rows ≤ 1 s; filter ≤ 300 ms; every value equal to Excel's (engine) and to the generator's (CSV); the rest recorded. Median of 10 runs after 2 warm-up runs, from a Native AOT publish.
- Decision rule (spec section 5): if both engine candidates meet every limit, C# wins; Rust wins only if C# misses a limit that Rust meets; if neither meets them, the spec decides with the owner. The C# candidate gets one optimisation round after its first measurement; Formualizer is used as released and not patched; a wrong result without an explanation is a missed limit.
- Every recorded number names the command, the machine (Windows Ryzen 7 7800X3D; Linux HP ProBook i5-8265U, CachyOS, mains; the owner's Intel Mac) and the commit. A Linux laptop row records `Mains power online` and the governor from the job's `machine.txt`; a row on battery is invalid.
- Steps marked **Owner** need the owner (starting the runners, installs on the laptop and the Mac, a look at a real display). The executor prepares commands and checklists, asks, and records the answer; it never invents a result. Excel runs on the Windows PC by script; never force-kill Excel (quit it in a `finally`, and leave an Excel the owner has open alone).
- Installs the owner agreed to (2026-12-21): LibreOffice on the three machines, IronCalc's Python package on the Windows PC. Rust is on the three machines since milestone 4.
- Generated files are written to `artifacts/spikes/sheets/` (ignored by git); a file is committed only below 1 MB. Excel's copies stay on the PC; their SHA-256 goes into `spikes/sheets/README.md`.
- No text of a real file of the owner is committed, printed or put into a message.
- Commit with the GitHub noreply address only; Conventional Commits; stage files by name; check `git show --stat HEAD` after each commit. No force push, no `reset --hard`, no `--no-verify`. PRs go to `dev`; Claude merges each once all CI checks are green. Spike files written on Windows are converted to LF before the commit.
- `dotnet format` is not run on `spikes/`. "Done" for the milestone = `dotnet build Raffica.slnx -c Release`, the test command of `CLAUDE.md`, `dotnet format Raffica.slnx --verify-no-changes` and `dotnet run tools/roadmap.cs -- check` green, with commands and results named. No `CHANGELOG.md` entry.

## Review Focus

- **An incremental recalc that differs from a full one** would fake the edit number. After every timed edit the harness loads a fresh engine with the edited workbook, recalculates fully and compares every value; a mismatch fails the run. Pinned in Task 4, step 1 (`IncrementalEqualsFull`), run for both candidates (Task 5, step 4).
- **Volatile cells compared with Excel's saved values** (`NOW`, `TODAY`, `OFFSET`/`INDIRECT` over volatile inputs) differ by nature. The generator lists the volatile cells and every cell depending on one in the manifest; the correctness check skips exactly those, and fails if any other cell differs without an entry in `explained.json`. Pinned in Task 4, step 1 (`MatchesExcel`) and Task 2, step 1 (`ManifestListsVolatileCone`).
- **A CSV value changed on import**: `1-2`, `1.10`, `0443`, a 17-digit id, `=1+1`, `@SUM(A1)`, `21.12.2026`, a multi-line comment. Every cell of every variant is compared with the generator's exact text, and a value that starts with `=`, `+`, `-` or `@` stays text (never a formula). Pinned in Task 7, step 1 (`CsvFidelity`, `NoFormulaFromCsv`).
- **A wrong encoding guess** turns umlauts into mojibake without an error. The Windows-1252 and the UTF-8-with-BOM variants are each detected and compared cell by cell. Pinned in Task 7, step 1 (`EncodingDetected`).
- **A measurement of the wrong build** (JIT, Debug, a Rust `debug` profile) skews the comparison. Every bench refuses to time unless `RuntimeFeature.IsDynamicCodeSupported` is false, and the Formualizer shim reports `release` from `fz_build_profile()`. Pinned in Task 4, step 6 and Task 5, step 1.

---

### Task 1: Plan, design and roadmap on the branch

**Files:**
- Already committed: `Docs/superpowers/specs/2026-12-21-raffica-sheets-spikes-design.md`
- Add: `Docs/superpowers/plans/2026-12-21-milestone-05-sheets-spikes-spec.md`
- Modify: `Docs/roadmap.json` (subproject 6, milestone `5`; `scopeChanges`); regenerate `Docs/ROADMAP.md`

- [ ] **Step 1:** Milestone `5`: add `"plan": "superpowers/plans/2026-12-21-milestone-05-sheets-spikes-spec.md"` and `"spec": "superpowers/specs/2026-12-21-raffica-sheets-spikes-design.md"`, set `"status": "planned"`, change the goal to `The scope of Sheets and the choice of the formula engine (an own C# engine or a Rust core) are decided on measurements.` and put these tasks before the existing one (all `"done": false`):
  - `Spike: formula engine, an own C# engine against Formualizer (Rust), IronCalc as a third opinion`
  - `Spike: CSV import and XLSX open (first screen, whole file, round trip)`
  - `Spike: a self-drawn grid (scroll, sort, filter, colour rules on a million rows)`
  - `Spike: Excel and LibreOffice as the reference (timings, Excel's CSV import, probes)`

  Add the acceptance criterion `The spike results are recorded and the formula engine decision is in \`Docs/DECISIONS.md\`` before the existing one. Leave subproject 6's `spec` as it is.
- [ ] **Step 2:** Append to `scopeChanges`: `{ "date": "2026-12-21", "context": "Milestone 5", "text": "Milestone 5 starts with four measured spikes, as milestone 4 did. The Rust candidate of the engine spike is Formualizer, because IronCalc owns a full workbook model that Sheets would have to mirror; IronCalc is read and run as a third opinion on the results. The binding numbers come from a temporary target \`sheets-spikes\` of \`measure.yml\`. See the spike design \`superpowers/specs/2026-12-21-raffica-sheets-spikes-design.md\`." }`
- [ ] **Step 3:** `dotnet run tools/roadmap.cs -- generate`, then `-- check`. Expected: check passes.
- [ ] **Step 4: Commit** (after the owner has reviewed this plan) `docs: plan milestone 5 (Sheets spikes and spec)` with the plan, the spec (if changed since its last commit), `Docs/roadmap.json` and `Docs/ROADMAP.md`.
- [ ] **Step 5:** When execution starts, set milestone `5` to `"status": "in-progress"`, generate, check, commit `docs: start milestone 5`.

### Task 2: The test file generator

**Files:**
- Create: `spikes/sheets/README.md`, `spikes/sheets/testdata/SheetsTestData.csproj` (`AssemblyName` `sheets-testdata`, DocumentFormat.OpenXml 3.5.1), `spikes/sheets/testdata/*.cs`, `spikes/sheets/testdata/README.md`
- Output: `artifacts/spikes/sheets/` (see Produces)

**Interfaces:**
- Produces: `dotnet run --project spikes/sheets/testdata -c Release -- generate --out <dir>` and `-- verify <dir>` (exit 0 = every file has the shape below and the hashes of `manifest.json`). Files in `<dir>`:
  - `firewall-50k.csv` (comma, UTF-8 without BOM), `firewall-50k-de-1252.csv` (semicolon, decimal comma, Windows-1252), `firewall-50k-de-utf8bom.csv` (semicolon, decimal comma, UTF-8 with BOM), `firewall-1m.csv` (comma, UTF-8);
  - `firewall-50k.values.tsv`: the exact text of every cell of the 50k export, row by row (the CSV oracle; tab-separated with `\t`, `\n`, `\\` escaped);
  - `rules.xlsx`, `formulas.xlsx`, `formulas-1m.xlsx` (spec section 4.2; every formula with a placeholder cached value `0`);
  - `manifest.json`:

```json
{
  "seed": 4242,
  "files": { "<file name>": "<sha256 hex>" },
  "editFew":  { "sheet": "Lookup", "cell": "<A1>", "dependents": 10 },
  "editMany": { "sheet": "Lookup", "cell": "<A1>", "dependents": 50000 },
  "viewport": { "sheet": "Calc", "row": 1000, "col": 0, "rows": 250, "cols": 20 },
  "volatileCone": [ "Calc!<A1>", "..." ],
  "awkward": { "<value kind>": [ "<row>:<col>", "..." ] }
}
```

- [ ] **Step 1:** Write `verify` first. It fails with a message naming the first broken rule:
  - `AwkwardValuesPresent`: the 50k export holds at least 20 of each kind of spec section 4.1 (IPv4, IPv6, subnet, address range, `any`, list in a cell, port range, leading-zero port, version-like, id over 15 digits, leading `=`/`+`/`-`/`@`, comma, quote, semicolon, umlaut, emoji, multi-line comment, ISO date, German date, empty cell, trailing empty column), each listed in `manifest.awkward`;
  - `VariantsAgree`: the three 50k variants give the same cell texts as `firewall-50k.values.tsv` after decoding (the decimal-comma columns compared as text written with a comma);
  - `WorkbookShape`: `rules.xlsx` has a frozen first row, an autofilter, exactly three conditional-formatting rules; `formulas.xlsx` has the sheets `Rules`, `Lookup`, `Calc` and uses every function of the list in spec section 4.2 at least once, the running sum, the 10,000-cell chain, the four volatile functions and the spilling functions; `formulas-1m.xlsx` has 1,000,000 rows with one shared formula;
  - `ManifestListsVolatileCone`: every cell that depends on a volatile cell (walked from the formulas' references) is in `volatileCone`, and no other;
  - `EditCellsHaveTheirDependents`: `editFew` has exactly 10 dependent formulas, `editMany` at least 50,000.
- [ ] **Step 2:** `verify` on an empty folder. Expected: exit 1, message about the first missing file.
- [ ] **Step 3:** Implement `generate`: a seeded generator (seed 4242, FNV-1a for anything derived from text, never `string.GetHashCode`), fixed package timestamps, byte-identical output for the same version. Columns of spec section 4.1; formulas of spec section 4.2 written as Excel writes them (`_xlfn.` prefixes for `XLOOKUP`, `XMATCH`, `LET`, `FILTER`, `UNIQUE`, `SORT`, `SORTBY`, `SEQUENCE`; the dynamic-array cells with the `cm` attribute and `metadata.xml` as Excel writes them for a spilling formula; the 1M formula as a shared formula `t="shared"`).
- [ ] **Step 4:** `generate`, then `verify`. Expected: exit 0. Generate twice into two folders and compare SHA-256 of every file. Expected: equal.
- [ ] **Step 5:** `spikes/sheets/README.md`: what the folder is (throwaway, outside `Raffica.slnx`), the index of the spikes (filled by later tasks), the licence lines. `testdata/README.md`: the commands and the file list. Commit `rules.xlsx` under `spikes/sheets/testdata/` only if it is below 1 MB.
- [ ] **Step 6: Commit** `feat(spikes): test file generator for the Sheets spikes`.

### Task 3: Excel on the Windows PC: expected values, timings, CSV import

**Files:**
- Create: `spikes/sheets/excel/excel-recalc.ps1`, `spikes/sheets/excel/excel-times.ps1`, `spikes/sheets/excel/excel-csv-import.ps1`, `spikes/sheets/excel/README.md`
- Output (PC only): `artifacts/spikes/sheets/excel/{rules,formulas,formulas-1m}.xlsx`, `spikes/sheets/excel/results/*.csv`

**Interfaces:**
- Consumes: the generator's folder and `manifest.json` (Task 2).
- Produces: Excel's copies (the expected values of Task 4 and the PC files of Tasks 7 and 8); `excel-times.csv` and `excel-csv-import.csv` with the columns `date,machine,os,engine,metric,median,min,max,unit,commit` (engine = `excel`), the CSV import list `excel-csv-changes.csv` (`file,row,col,kind,source,excel_value,excel_text,number_format`).

- [ ] **Step 1:** `excel-recalc.ps1 -Data <dir> -Out <dir>`: for each workbook, `Workbooks.Open`, `Application.CalculateFull()`, `SaveAs` into `-Out` (XLSX), close without prompts; Excel started hidden with `DisplayAlerts` off, `Quit()` and COM release in `finally`. Record Excel's version and each copy's SHA-256 in `spikes/sheets/README.md`.
- [ ] **Step 2:** `excel-times.ps1`: 10 runs after 2 warm-ups per case, each in a fresh Excel process: open each workbook and each CSV (time to `Workbooks.Open` returning), `CalculateFull` on `formulas.xlsx` and `formulas-1m.xlsx`, `editFew` and `editMany` from the manifest (`Range.Value2` then `Application.Calculate()`, timed together), sort of `firewall-1m.csv` by the address column and by the hit-count column (`Range.Sort`), autofilter `contains` on the address column, save of `formulas.xlsx`. Writes `excel-times.csv`.
- [ ] **Step 3:** `excel-csv-import.ps1`: open each 50k variant by `Workbooks.Open` (as a double click does) and record, for every cell whose `Text` differs from the generator's text in `firewall-50k.values.tsv`, a row of `excel-csv-changes.csv`, plus counts per awkward kind into `excel-csv-import.csv` (metric `changed-<kind>`, unit `cells`).
- [ ] **Step 4:** Run the three scripts on the PC. Expected: the three copies exist, both CSVs are written, Excel is not left running (`Get-Process EXCEL` shows only an Excel the owner had open before).
- [ ] **Step 5: Commit** `feat(spikes): Excel as the reference for the Sheets spikes` with the scripts, the README and the result CSVs (not the copies).

### Task 4: Spike 1, the shared harness and the C# engine

**Files:**
- Create: `spikes/sheets/engine/Engine.Common/` (`ISheetEngine.cs`, `CellTypes.cs`, `WorkbookLoader.cs`, `ExcelEquality.cs`, `Manifest.cs`), `spikes/sheets/engine/Engine.CSharp/` (`Parser/`, `Store/`, `Graph/`, `Functions/`, `CSharpEngine.cs`), `spikes/sheets/engine/EngineBench/` (`EngineBench.csproj` with `PublishAot` true and `AssemblyName` `sheets-engine`, `Program.cs`, `Checks.cs`), `spikes/sheets/engine/explained.json`, `spikes/sheets/engine/README.md`, `spikes/sheets/engine/results/`

**Interfaces:**
- Consumes: the generator's files and manifest (Task 2), Excel's copies (Task 3).
- Produces (used by Tasks 5, 7 and 8):

```csharp
// Engine.Common
public enum CellKind : byte { Empty, Number, Text, Bool, Error }
public enum ErrorKind : byte { None, Null, Div0, Value, Ref, Name, Num, NA, Spill, Calc }
public readonly record struct CellValue(CellKind Kind, double Number, string? Text, ErrorKind Error);
public readonly record struct CellRef(int Sheet, int Row, int Col);              // zero-based
public readonly record struct CellInput(int Row, int Col, CellValue Value, string? Formula);
public sealed record SheetInput(string Name, IReadOnlyList<CellInput> Cells);
public sealed record WorkbookInput(IReadOnlyList<SheetInput> Sheets, IReadOnlyDictionary<string, string> Names);

public static class WorkbookLoader { public static WorkbookInput Read(string xlsxPath); }   // shared formulas expanded to per-cell text
public static class ExcelEquality { public static bool Same(CellValue excel, CellValue ours); } // numbers equal at 15 significant digits, text ordinal, bool, error kind

public interface ISheetEngine : IDisposable
{
    string Name { get; }
    void Load(WorkbookInput workbook);
    void RecalculateAll();
    void SetValue(CellRef cell, CellValue value);
    void Recalculate();                                   // only what the edits made dirty
    CellValue Get(CellRef cell);
    void ReadRange(int sheet, int row, int col, int rows, int cols, Span<CellValue> into);
    bool Computes(CellRef cell);                          // false: a function or feature the candidate lacks
}

// Engine.CSharp (the column-block store, reused by Tasks 7 and 8)
public sealed class ColumnStore { /* typed blocks per column: numbers, shared strings, booleans, errors, formulas */ }
```

- [ ] **Step 1:** Write the checks in `EngineBench/Checks.cs`, run by `sheets-engine check --engine <csharp|formualizer> --data <dir> [--excel <dir>]` (exit 1 on the first failure, a diff file `results/diff-<engine>.csv` for `MatchesExcel`):
  - `LoadsEveryCell`: after `Load` and `RecalculateAll` on `formulas.xlsx`, `Get` answers for every formula cell (a value or `Computes` false).
  - `MatchesExcel` (only with `--excel`): every formula cell of `formulas.xlsx` that the candidate computes and that is not in `manifest.volatileCone` is `ExcelEquality.Same` as the value in Excel's copy, or its address is in `explained.json` (`{ "<engine>": { "Calc!B2": "<reason>" } }`). Spill ranges: the same size and values.
  - `IncrementalEqualsFull`: for `editFew`, `editMany` and 20 seeded input cells: `SetValue`, `Recalculate`, then a fresh engine with the edited workbook and `RecalculateAll`; every value equal (`ExcelEquality.Same`, volatile cone excluded).
  - `CyclesAreErrors`: a two-cell cycle added to `Calc` gives an error value in both cells and no hang (1 s bound).
- [ ] **Step 2:** `sheets-engine check --engine csharp --data <dir>`. Expected: fails (nothing implemented).
- [ ] **Step 3:** Implement `WorkbookLoader` and `ExcelEquality` (Open XML SDK DOM is fine here: loading is not timed for the engine), then the C# engine (spec section 5, spike 1): the parser for Excel's grammar with `_xlfn.` names; Excel's comparison and coercion rules; the functions `formulas.xlsx` uses (the list goes into the README); `ColumnStore`; a dependency graph with a range index so `$M$2:M2` is one range node per formula, not single edges; dirty marking from `SetValue`; topological recalc of the dirty set; cycle detection; volatile cells always dirty; spill with `#SPILL!` when blocked.
- [ ] **Step 4:** `sheets-engine check --engine csharp --data <dir> --excel <excel dir>` on the PC. Expected: exit 0; every entry of `explained.json` names a documented Excel behaviour.
- [ ] **Step 5:** Licence line for DocumentFormat.OpenXml 3.5.1 (MIT) in the README.
- [ ] **Step 6:** Implement `sheets-engine run --engine <e> --data <dir> --runs 10 --warmup 2 --machine <label> --commit <sha> --out <csv>`. It refuses to run (exit 2, message) unless `RuntimeFeature.IsDynamicCodeSupported` is false. Metrics of spec section 5, spike 1: `load` and `full-recalc` for `formulas.xlsx` and `formulas-1m.xlsx` (each in a fresh child process), `edit-few`, `edit-many`, `viewport-read` (the manifest's 250 × 20 rectangle, per read, median over 1,000 reads), `memory` (working set after load and recalc of `formulas-1m.xlsx`), `native-size` (size of the published executable). CSV columns `date,machine,os,engine,metric,median,min,max,unit,commit`.
- [ ] **Step 7:** Publish for `win-x64`, run `check` and `run --engine csharp` on the PC, keep the CSV under `results/`.
- [ ] **Step 8 (the one optimisation round):** profile the slowest metric relative to its limit (dotnet-trace on a JIT build is fine for finding hot spots), optimise, publish and run again; both CSVs stay in `results/` (`csharp-first`, `csharp`), and the README names what changed.
- [ ] **Step 9: Commit** `feat(spikes): Sheets engine spike, harness and C# candidate`.

### Task 5: Spike 1, the Formualizer candidate

**Files:**
- Create: `spikes/sheets/engine/formualizer-shim/Cargo.toml` (`crate-type = ["staticlib"]`, `formualizer` pinned, `Cargo.lock` committed, `[profile.release]` with `lto = true`), `spikes/sheets/engine/formualizer-shim/src/lib.rs`, `spikes/sheets/engine/Engine.Rust/FormualizerEngine.cs`, `spikes/sheets/engine/Engine.Rust/FormualizerNative.cs`
- Modify: `spikes/sheets/engine/EngineBench/EngineBench.csproj` (`DirectPInvoke` and `NativeLibrary` per RID), `spikes/sheets/engine/README.md`

**Interfaces:**
- Consumes: `ISheetEngine`, `WorkbookInput`, `CellValue` (Task 4).
- Produces: `FormualizerEngine : ISheetEngine`; the C ABI (all `extern "C"`, UTF-8 strings as pointer and length, no Rust type crosses it):

```c
void* fz_new(void);                         void fz_free(void* engine);
int   fz_add_sheet(void* e, const uint8_t* name, size_t len);
int   fz_set_value(void* e, int sheet, int row, int col, uint8_t kind, double number, const uint8_t* text, size_t len, uint8_t error);
int   fz_set_formula(void* e, int sheet, int row, int col, const uint8_t* formula, size_t len);
int   fz_define_name(void* e, const uint8_t* name, size_t nlen, const uint8_t* refers, size_t rlen);
int   fz_recalc_all(void* e);               int fz_recalc(void* e);
int   fz_get(void* e, int sheet, int row, int col, uint8_t* kind, double* number, const uint8_t** text, size_t* len, uint8_t* error);
int   fz_read_range(void* e, int sheet, int row, int col, int rows, int cols, uint8_t* kinds, double* numbers);
int   fz_computes(void* e, int sheet, int row, int col);
const char* fz_build_profile(void);         // "release" or "debug"
```

- [ ] **Step 1:** Write the shim's own Rust test (`cargo test --release`): a two-cell workbook (`A1` = 2, `B1` = `=A1*3`), recalc, `fz_get` gives 6; `fz_set_value` on `A1` = 5, `fz_recalc`, `B1` gives 15; `fz_build_profile()` is `release`. Expected first: fails (nothing implemented).
- [ ] **Step 2:** Licence check: read `formualizer`'s licence and every crate of `Cargo.lock` (`cargo metadata` or `cargo-license`); one line per licence family in the README. Allowed: MIT, Apache-2.0, BSD, Unicode-3.0, Zlib, MPL-2.0; anything else stops the task and goes to the owner.
- [ ] **Step 3:** Implement the shim over Formualizer's engine API (values pushed from C#, as the C# candidate gets them). If Formualizer can only be driven through a workbook of its own, implement that, and record in the README which mirror it needs and what it costs. Parallel evaluation as a switch (`FZ_PARALLEL=1`). Then `FormualizerEngine` with `LibraryImport` over the ABI; `fz_read_range` fills kinds and numbers, text values come through `fz_get`.
- [ ] **Step 4:** `cargo build --release`, publish `EngineBench` for `win-x64` with the static library linked (`<DirectPInvoke Include="formualizer_shim" />`, `<NativeLibrary Include="...formualizer_shim.lib" />`, and the system libraries Rust's standard library needs as further `NativeLibrary` items: `ws2_32.lib`, `userenv.lib`, `bcrypt.lib`, `ntdll.lib`, as the linker asks). Run `sheets-engine check --engine formualizer --data <dir> --excel <excel dir>`. Expected: exit 0, with every function or feature Formualizer lacks listed by `Computes` false in the README (not added in Rust), every unexplained value difference counted as the correctness miss of the decision rule.
- [ ] **Step 5:** `sheets-engine run --engine formualizer` on the PC, with `FZ_PARALLEL` unset and `=1`; CSVs under `results/`. Record the native size the static library adds (publish size with and without it).
- [ ] **Step 6:** The `linux-x64` and `osx-x64` link lines (`.a`, `-lpthread -ldl -lm` on Linux, `-framework CoreFoundation -framework Security` on macOS as the linker asks) are tried by a throwaway push-triggered workflow on a branch `tmp/m05-sheets-link` on hosted `ubuntu-24.04` and `macos-15-intel` (build only, `check` without `--excel`); delete the branch afterwards only with the owner's yes. Expected: both build and `check` passes.
- [ ] **Step 7: Commit** `feat(spikes): Sheets engine spike, Formualizer candidate`.

### Task 6: Spike 1, IronCalc as a third opinion

**Files:**
- Create: `spikes/sheets/engine/ironcalc/ironcalc-check.py`, `spikes/sheets/engine/ironcalc/README.md`

**Interfaces:**
- Consumes: `formulas.xlsx`, Excel's copy, `manifest.json`.
- Produces: `results/diff-ironcalc.csv` in the shape of Task 4's diff files; a paragraph on IronCalc's recalculation model.

- [ ] **Step 1:** Licence check of IronCalc's PyPI package (MIT OR Apache-2.0 expected; read it from the package metadata), then `py -3.12 -m pip install --user ironcalc==<newest>` on the PC (owner agreed); pin the version in the README.
- [ ] **Step 2:** `ironcalc-check.py <formulas.xlsx> <excel copy> <manifest.json> <out.csv>`: load the generator's workbook in IronCalc, evaluate, compare every formula cell outside the volatile cone with Excel's value at 15 significant digits (text exact, error kind equal), write the differences. Run it under `python -I`.
- [ ] **Step 3:** Read IronCalc's source at the pinned version (`base/src/` of `github.com/ironcalc/IronCalc`): does it keep a persistent dependency graph and recalculate incrementally, or evaluate on demand; how it handles volatile functions and spill; record the answer with file paths in the README.
- [ ] **Step 4: Commit** `feat(spikes): IronCalc as a third opinion for the Sheets engine spike`.

### Task 7: Spike 2, CSV import and XLSX open

**Files:**
- Create: `spikes/sheets/reading/ReadBench.csproj` (`PublishAot` true, `AssemblyName` `sheets-read`, references `Engine.CSharp` for `ColumnStore`), `spikes/sheets/reading/Csv/` (`CsvSniffer.cs`, `CsvReader.cs`, `ColumnTyper.cs`), `spikes/sheets/reading/Xlsx/` (`SpanXlsxReader.cs`, `SdkXlsxReader.cs`, `RawXmlPass.cs`, `SheetWriter.cs`, `PartCompare.cs`), `spikes/sheets/reading/Checks.cs`, `spikes/sheets/reading/Program.cs`, `spikes/sheets/reading/README.md`, `spikes/sheets/reading/results/`, `spikes/sheets/excel/excel-open-check.ps1`

**Interfaces:**
- Consumes: the generator's files (Task 2), `ColumnStore` (Task 4), Excel's copies on the PC (Task 3).
- Produces: `sheets-read check --data <dir>` and `sheets-read run --data <dir> [--excel <dir>] --runs 10 --warmup 2 --machine <label> --commit <sha> --out <csv>`; `CsvSniffer.Detect(ReadOnlySpan<byte> head) -> CsvFormat(Encoding, char Separator, char Quote, char DecimalMark)`; `ColumnTyper` (a column becomes Number, Date or Bool only when every value of it parses and prints back to exactly the same text; else Text).

- [ ] **Step 1:** Write the checks (`sheets-read check`, exit 1 on the first failure):
  - `EncodingDetected`: `firewall-50k.csv` UTF-8, `-de-1252` Windows-1252, `-de-utf8bom` UTF-8 with BOM; separators `,`, `;`, `;`; decimal marks `.`, `,`, `,`.
  - `CsvFidelity`: for each 50k variant, every cell's shown text equals `firewall-50k.values.tsv` (the decimal-comma columns as written in the file).
  - `NoFormulaFromCsv`: every cell listed under the awkward kind "leading `=`/`+`/`-`/`@`" is a Text cell.
  - `ColumnTypesKeepText`: the port-range, leading-zero, version-like and long-id columns are Text; the hit-count column is Number; the ISO date column is Date.
  - `RoundTripKeepsUntouchedParts`: open `rules.xlsx` with `SpanXlsxReader`, change one cell, save with `SheetWriter` (only that sheet part rewritten), `PartCompare` of the decompressed parts: only the sheet part changed.
  - `ReadersAgree`: `SpanXlsxReader` and `SdkXlsxReader` give the same cells for `formulas.xlsx`.
- [ ] **Step 2:** Run `check`. Expected: fails.
- [ ] **Step 3:** Implement the CSV path (streaming over a pooled buffer; the first 100 rows first, then the rest in parallel chunks split at record boundaries found by a quote-aware scan) and the XLSX path (`SpanXlsxReader` over `System.IO.Packaging` and `XmlReader` with numbers parsed from spans, shared strings, styles, shared formulas expanded, cached values; the active sheet first, other sheets on demand; `SdkXlsxReader` over the SDK's `OpenXmlReader` as the control; `RawXmlPass` reads the same parts with a plain `XmlReader` and does nothing with them, the floor).
- [ ] **Step 4:** `check`. Expected: exit 0.
- [ ] **Step 5:** `run`: refuses a JIT build (exit 2). Metrics of spec section 5, spike 2: `csv-first-screen` (a fresh child process, process start to 100 typed rows, `firewall-1m.csv`), `csv-whole` (the same file, all rows typed), `xlsx-first-screen` and `xlsx-whole` for `formulas-1m.xlsx` with `span`, `sdk` and `raw` readers (and Excel's copy with `--excel`), `roundtrip-save` of `rules.xlsx`, `memory` with `firewall-1m.csv` and with `formulas-1m.xlsx`. Publish for `win-x64`, run on the PC with `--excel`; CSV under `results/`.
- [ ] **Step 6:** Excel opens the saved `rules.xlsx` without a repair prompt: `pwsh spikes/sheets/excel/excel-open-check.ps1 <files>` (the Excel counterpart of `tools/word-open-check.ps1`: `Workbooks.Open` with `CorruptLoad` normal, exit 1 on a repair or an error). Expected: exit 0.
- [ ] **Step 7: Commit** `feat(spikes): Sheets reading spike (CSV import, XLSX open and round trip)`.

### Task 8: Spike 3, the grid

**Files:**
- Create: `spikes/sheets/grid/GridSpike.csproj` (Avalonia 12.1.6, Avalonia.Desktop 12.1.6, SkiaSharp 3.119.4, `PublishAot` true, `AssemblyName` `sheets-grid`, references `ReadBench` for the readers and `Engine.CSharp` for `ColumnStore`), `spikes/sheets/grid/` (`GridControl.cs`, `GridDrawOperation.cs`, `ViewportSnapshot.cs`, `AxisIndex.cs`, `TextCache.cs`, `ColourRules.cs`, `SortFilter.cs`, `Measurement.cs`, `Program.cs`), `spikes/sheets/grid/CHECKLIST.md`, `spikes/sheets/grid/README.md`, `spikes/sheets/grid/results/`

**Interfaces:**
- Consumes: the readers (Task 7), `ColumnStore` (Task 4), `firewall-1m.csv`, `rules.xlsx`.
- Produces: `sheets-grid <file> [--measure <scroll|jump|sort|filter|rules|all> --machine <label> --commit <sha> --out <csv>]`; without `--measure` an interactive window for the look of step 6.

- [ ] **Step 1:** Write the headless checks (`sheets-grid --check`, Avalonia headless, exit 1 on failure):
  - `AxisIndexFindsRows`: for 1,000 seeded offsets, `AxisIndex.IndexAt(offset)` equals a linear scan over the same heights (with some rows at custom height, as `rules.xlsx` has).
  - `SnapshotIsImmutable`: a `ViewportSnapshot` taken, then the store changed; the snapshot still draws the old values (the render thread never reads the store).
  - `RulesMatch`: for every visible cell of `rules.xlsx`'s first screen, `ColourRules` gives the fill Excel's rule definitions give (red for `deny`, amber for `any` in the address columns, grey for hit count 0).
  - `SortIsStable` and `FilterMatches`: sort by the address column keeps equal keys in their old order; filter "contains `10.0.`" keeps exactly the rows whose address text contains it.
- [ ] **Step 2:** Run `--check`. Expected: fails.
- [ ] **Step 3:** Implement the grid (spec section 5, spike 3): `AxisIndex` as prefix sums over row heights and column widths; `GridControl.Render` hands an immutable `ViewportSnapshot` to `GridDrawOperation : ICustomDrawOperation`, which draws on the render thread with SkiaSharp (and touches no visual); `TextCache` keyed by text and style; frozen header row and first column as separate clip regions; text overflow into empty neighbours; merged cells; General and the formats of the test files; `ColourRules` over visible cells only (the duplicates rule as a separate, whole-column pass, timed apart); `SortFilter` producing a row permutation, never moving cells.
- [ ] **Step 4:** `--check`. Expected: exit 0.
- [ ] **Step 5:** `Measurement`: refuses a JIT build. `scroll` drives 1,000 frames by mouse wheel and 1,000 by scroll-bar drag through injected input, timing each frame as the CPU cost of the input handler, the UI render pass and the render-thread draw (Write's reading of its 16 ms criterion), and records the frame latency apart; `jump` is Ctrl+End and Ctrl+Home, input to the next drawn frame; `sort` and `filter` time the permutation plus the next frame; `rules` times the visible-cell pass per frame and the duplicates pass once. Publish for `win-x64`, run `--measure all` on the PC's real display; CSV under `results/`.
- [ ] **Step 6:** `CHECKLIST.md` for the look on a real display (text sharpness at 100, 125 and 150 % scaling, frozen header and column while scrolling, overflow, merged cells, the three colour rules); on the PC by scripted real input and screenshots (as for Write's checks), on the Linux laptop and the Intel Mac by the **Owner** after Task 10's runs (or the owner closes it without a look, recorded as such).
- [ ] **Step 7: Commit** `feat(spikes): Sheets grid spike`.

### Task 9: Spike 4, the Excel probes and LibreOffice

**Files:**
- Create: `spikes/sheets/excel/excel-probes.ps1`, `spikes/sheets/reference/libreoffice-times.ps1`, `spikes/sheets/reference/libreoffice-times.sh`, `spikes/sheets/reference/README.md`
- Modify: `spikes/sheets/excel/README.md`, `spikes/sheets/reading/Program.cs` (the `probe` verb)

**Interfaces:**
- Consumes: the generator's files, `SheetWriter` (Task 7) to write the probe files.
- Produces: `libreoffice-times.csv` per machine (engine `libreoffice`, same columns), the probe answers in `spikes/sheets/excel/README.md`.

- [ ] **Step 1:** Probe files written by `sheets-read probe --out <dir>` (a verb added to `ReadBench`): `fullcalc.xlsx` (`fullCalcOnLoad="1"` with stale cached values), `novalue.xlsx` (formulas with no `<v>`), `stale.xlsx` (a cached value that disagrees with its formula, no flag), `spill.xlsx` (the dynamic-array cells of `formulas.xlsx` after a `SheetWriter` round trip).
- [ ] **Step 2:** `excel-probes.ps1 <dir>`: for each probe, open in Excel and record whether it recalculates on open (the cell's value after open against the stale value), whether it shows a repair prompt, and for `spill.xlsx` whether the spill survives; and from an Excel-saved file with a checkbox cell and a Sheet View (made by the script through automation where the object model allows it, else recorded as not probed), which parts and attributes Excel writes. Record the answers in `spikes/sheets/excel/README.md`.
- [ ] **Step 3:** `libreoffice-times.(ps1|sh) <data dir> <out csv>`: 10 runs after 2 warm-ups of `soffice --headless --convert-to xlsx` for `firewall-1m.csv` (with the CSV filter options for comma and UTF-8) and of `--convert-to csv` for `formulas.xlsx` and `formulas-1m.xlsx`, each with a fresh user profile folder (`-env:UserInstallation=file:///<temp>`); recorded as "open and convert", not as open alone. Install LibreOffice on the PC (owner agreed) and run it there.
- [ ] **Step 4: Commit** `feat(spikes): Excel probes and LibreOffice reference for the Sheets spikes`.

### Task 10: The binding runs through `measure.yml`

**Files:**
- Modify: `.github/workflows/measure.yml` (target `sheets-spikes`), `spikes/sheets/README.md`

**Interfaces:**
- Consumes: every bench of Tasks 2 to 9.
- Produces: one artifact per machine, `sheets-spikes-<platform>`, with `machine.txt` and every result CSV.

- [ ] **Step 1:** Add `sheets-spikes` to the `target` options. The existing job `measure` gets `if: inputs.target != 'sheets-spikes'`; a new job `sheets-spikes` with `if: inputs.target == 'sheets-spikes'`, the same `runs-on` expression, `concurrency` group and the ref checks (copy the validation steps; a `ref` input works the same way), `timeout-minutes: 120`, and these steps: write `machine.txt` as the `measure` job does (OS, CPU, power state, the note); check `cargo --version` and `dotnet --version` (fail with a message naming the missing tool); `sheets-testdata generate` and `verify`; `cargo build --release` of the shim; publish `sheets-engine`, `sheets-read`, `sheets-grid` for the RID; run `sheets-engine check` and `run` for both engines (Formualizer with and without `FZ_PARALLEL`), `sheets-read check` and `run`, `sheets-grid --check` and `--measure all`, and `libreoffice-times` (a missing `soffice` fails the step with a message); upload the artifact. Not for `macos-hosted` (the step fails with a message).
- [ ] **Step 2:** `actionlint` (or a YAML parse) on the file; `git diff` shows the existing job unchanged except its `if`.
- [ ] **Step 3: Commit** `ci(measure): temporary target for the Sheets spikes`, push the branch, open the PR `feature/m05-sheets-spec` → `dev` titled `feat(spikes): Sheets spikes and their measure target (M5)` (no attribution line), wait for CI, merge (squash) once green.
- [ ] **Step 4: Owner:** start the runners and install LibreOffice on the Linux laptop and the Intel Mac (laptop on mains). Then dispatch from `dev`, one machine at a time: `gh workflow run measure.yml --ref dev -f platform=<windows|linux|macos> -f target=sheets-spikes -f note="<machine note>"`. Expected: three green runs; download the artifacts into `spikes/sheets/*/results/<machine>/`.
- [ ] **Step 5:** A run that fails a `check` is a finding: fix it on a new branch `feature/m05-sheets-results` (from `dev`), merge it the same way, and run that machine again.

### Task 11: Results, the engine decision, and the measure target removed

**Files:**
- Modify: `Docs/DECISIONS.md` (four entries on top, newest first), `spikes/sheets/README.md` and each spike README (summary tables), `Docs/roadmap.json`, `Docs/ROADMAP.md`, `CLAUDE.md` ("Project-specific"), `.github/workflows/measure.yml` (target removed)
- Branch: `feature/m05-sheets-results` from `dev`

- [ ] **Step 1:** Per spike README, a summary table (candidate or reader × metric × machine, limit, verdict) from the CSVs; the Linux laptop rows checked for `Mains power online`.
- [ ] **Step 2:** Apply the decision rule (Global Constraints) to the Linux laptop's numbers and the correctness results. Entries on top of `Docs/DECISIONS.md`, each with Context, Decision or Result, the numbers, the commit and the commands:
  - `## <date> – Raffica Sheets: the formula engine (M5)`: the decision by the rule, the table, Formualizer's gaps, IronCalc's opinion and its recalc model, native size, what the optimisation round changed;
  - `## <date> – Raffica Sheets: CSV import and XLSX open (M5)`: first screen and whole-file numbers against the limits, Excel and LibreOffice, the round trip, Excel's CSV changes per kind;
  - `## <date> – Raffica Sheets: the grid (M5)`: scroll, jump, sort, filter, colour rules, the look per machine;
  - `## <date> – Raffica Sheets: what Excel does with Sheets' files (M5)`: the probe answers.
- [ ] **Step 3:** Remove the `sheets-spikes` target and job from `measure.yml` (the `measure` job loses its `if`); the diff restores the file to its state before Task 10.
- [ ] **Step 4:** `CLAUDE.md`, "Project-specific": a short "Sheets spikes (M5)" bullet: `spikes/sheets/` holds the throwaway spikes outside `Raffica.slnx`; the test files come from `spikes/sheets/testdata`; Excel's copies stay on the PC; the results are the four M5 entries in `Docs/DECISIONS.md`; spike code never becomes product code.
- [ ] **Step 5:** Roadmap milestone `5`: tick the four spike tasks with `evidence` naming the decision entries; tick "The spike results are recorded and the formula engine decision is in `Docs/DECISIONS.md`" with the entry titles. Generate and check.
- [ ] **Step 6: Commit** `docs: record the Sheets spike results and the engine decision (M5)` (and `ci(measure): remove the Sheets spike target` as its own commit).

### Task 12: The Sheets spec

**Files:**
- Create: `Docs/superpowers/specs/<date>-raffica-sheets-design.md`
- Modify: `Docs/roadmap.json` (subproject 6 `spec`, milestone `5`, new milestones `5.1` …), `Docs/ROADMAP.md`, `Docs/DECISIONS.md` (the lasting decisions of the spec)

- [ ] **Step 1:** Brainstorm the Sheets spec with the owner (superpowers:brainstorming), starting from spec section 2 of the spike design (CSV as the main path, colour rules, sort and filter, the Excel core), the research report and the four decision entries. Open items to settle there: the first release's feature cut (the "Excel core" list of section 2, pivot tables and charts later), the import's column-type choices and wording, the open policy (never recalculate on open; what is written for a cell Sheets could not recalculate, from the probes), the library split (model, XLSX layer, engine, app, as Write's), what moves into shared projects (print, recovery, hostile-file limits), the speed budgets from the spike numbers, the corpus of real XLSX files and how Excel checks it, keyboard compatibility with Excel.
- [ ] **Step 2:** Write the spec, run the builder check, bring the owner's questions in one round, get the approval.
- [ ] **Step 3:** Roadmap: subproject 6 `spec` = `{ "text": "Raffica Sheets design, approved <date>", "link": "superpowers/specs/<date>-raffica-sheets-design.md" }`; enter the spec's milestones (`5.1`, `5.2`, …, each with goal, tasks and verifiable acceptance, the first with prerequisite `"5"`); tick milestone `5`'s last task and "The spec is approved and linked here" with evidence; set milestone `5` to `done` with `completedOn`. Generate and check.
- [ ] **Step 4:** The lasting decisions of the spec into `Docs/DECISIONS.md` (one entry, newest on top).
- [ ] **Step 5: Commit** `docs: Raffica Sheets spec and its milestones (M5)`.
- [ ] **Step 6:** Verify: `dotnet build Raffica.slnx -c Release`; `dotnet run tools/native-fetch.cs -- --rid win-x64 --out artifacts/native/win-x64` (once); `RAFFICA_REQUIRE_OCR=1 dotnet test Raffica.slnx -c Release --no-build --max-parallel-test-modules 1`; `dotnet format Raffica.slnx --verify-no-changes`; `dotnet run tools/roadmap.cs -- check`. Expected: all green; name the results.
- [ ] **Step 7:** Push, open the PR `feature/m05-sheets-results` → `dev` (no attribution line), wait for CI, merge (squash allowed) once green.
