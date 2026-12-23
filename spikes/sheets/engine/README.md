# Formula engine (spike 1): the harness, the C# candidate and the Formualizer candidate

Does an own C# formula engine meet the speed limits on the formula workbooks, and does a Rust core (Formualizer, spike task 5) earn its cost? This folder holds the shared harness both candidates sit behind, the C# candidate and the Formualizer candidate (a Rust engine behind a C interface). Throwaway spike code (spec: `Docs/superpowers/specs/2026-12-21-raffica-sheets-spikes-design.md`, section 5, spike 1).

| Project | What |
|---|---|
| `Engine.Common/` | what both candidates and the checks share: the cell types, `ISheetEngine`, `WorkbookLoader` (reads an XLSX through the Open XML SDK package layer and `XmlReader`, shared formulas expanded, spilled cells kept apart from the input), `ExcelEquality`, `Manifest` (the generator's `manifest.json`) |
| `Engine.CSharp/` | the C# candidate: `Store/ColumnStore` (column blocks of 1,024 rows, free of formula types, reused by the reading and grid spikes), `Parser/` (lexer, recursive-descent parser, tree nodes), `Functions/` (evaluator, coercion, the functions), `Graph/` (dependency graph and recalculation), `CSharpEngine` |
| `Engine.Rust/` | the Formualizer candidate on the .NET side: `FormualizerNative` (the `LibraryImport`s of the shim) and `FormualizerEngine` (`ISheetEngine`) |
| `formualizer-shim/` | the Rust static library: a C interface over Formualizer 0.18.0 (`src/lib.rs`, `Cargo.toml`, `Cargo.lock`) |
| `EngineBench/` | the executable `sheets-engine` (Native AOT): the checks, the timed runs, a profile of one edit |
| `ironcalc/` | IronCalc 0.9.1 as a third opinion (Python, not a candidate): the check against Excel's values (0 of 587,235 cells differ), how it recalculates (a full evaluation per call, no graph); see its `README.md` |
| `explained.json` | differences from Excel that are Excel's documented behaviour, per engine (`{ "<engine>": { "Calc!B2": "<reason>" } }`) |
| `results/` | the CSVs of the timed runs and the diff file of the last check per engine |

## Commands

```
# build and publish (Windows: the folder "Microsoft Visual Studio\Installer" must be on PATH for vswhere)
dotnet publish spikes/sheets/engine/EngineBench -c Release -r win-x64 -o artifacts/spikes/sheets-engine/win-x64

# the checks: exit 0 when all pass, 1 at the first failure, 2 for bad input or an engine that is not built in
sheets-engine check --engine csharp --data artifacts/spikes/sheets --excel artifacts/spikes/sheets/excel

# the timed runs (refused with exit 2 unless the executable is a Native AOT publish: the JIT has compiled methods, Native AOT none;
# RuntimeFeature.IsDynamicCodeSupported is no proof, PublishAot writes its switch into the runtimeconfig of a plain build too)
sheets-engine run --engine csharp --data artifacts/spikes/sheets --runs 10 --warmup 2 --machine <label> --commit <sha> --out spikes/sheets/engine/results/<file>.csv

# where the time of the edit cases goes (C# candidate only; the evaluation counters exist only in this build, never in a timed one)
dotnet build spikes/sheets/engine/EngineBench -c Release -p:SheetsProfile=true
sheets-engine profile --engine csharp --data artifacts/spikes/sheets
```

`--data` is the generator's folder (`dotnet run --project spikes/sheets/testdata -c Release -- generate`); `--excel` the folder of Excel's recalculated copies (`spikes/sheets/excel/excel-recalc.ps1`, Windows PC only). On the Linux laptop and the Mac the check runs without `--excel` (no Excel there; the Excel comparison is a Windows PC result). `--engine formualizer` needs the shim linked in (see "The Formualizer candidate"); without it every command for it exits 2. `Checks.cs` did not change for it.

## The checks (`EngineBench/Checks.cs`)

1. **LoadsEveryCell:** `formulas.xlsx` loads, every input value reads back as it went in, and every formula cell is counted as computed or not (`Computes`).
2. **MatchesExcel** (with `--excel`): after `RecalculateAll`, every formula cell the engine computes, and every cell of Excel's spill ranges plus one row below and one column to the right, equals Excel's saved value (`ExcelEquality`: 15 significant digits, text ordinal, logicals, error kind). The other way round, every cell of each sheet's extent (Excel's values, the inputs and Excel's spill ranges) plus two rows and two columns is read from the engine: a value where Excel's copy has none and the workbook has no input or formula (a spill Excel did not make, or one larger than Excel's) is a difference too. Excel's volatile cells and their dependents (`manifest.json`, `volatileCone`) are skipped. The differences are written to `results/diff-<engine>.csv`; one that has no entry in `explained.json` fails the check.
3. **IncrementalEqualsFull:** the edit-few cell, the edit-many cell and 20 more input cells (seeded, seed 4242) are changed one after another, each followed by `Recalculate`; after each step every value of the engine equals a fresh engine that loaded the edited workbook and ran `RecalculateAll` (the volatile cone excepted).
4. **CyclesAreErrors:** a two-cell cycle (`AZ2 = BA2 + Lookup!$E$4`, `BA2 = AZ2 + 1` on the Calc sheet) gives an error in both cells, within 1 s in a small workbook, and in the formula workbook also after an edit of `Lookup!E4`.

## The C# candidate

- **Store:** per sheet and column, blocks of 1,024 rows; a block allocates its number, text-id, error and formula arrays only when it holds such a value; texts are ids into one string pool; a flag marks a value written by a spill.
- **Formulas:** the lexer turns relative references into offsets from the formula's cell, so every cell of a shared formula (or of a copied formula) has the same tokens; one parsed tree is kept per distinct token key and sheet (the "shared formula group"; `formulas.xlsx` has 510,225 formula cells). Excel's `_xlfn.` and `_xlfn._xlws.` prefixes are stripped, `_xlpm.` names are LET names, `ANCHORARRAY(x)` is the spill operator `x#`. The grammar covers A1 references with `$`, ranges, whole columns and rows, quoted and unquoted sheet names, defined names (a sheet's own first), array constants, the operators of Excel with their precedence, `%`, `@`, `#`, and R1C1 references in `INDIRECT(…, FALSE)`.
- **Values:** Excel's comparison order (numbers < texts < logicals, texts ignoring case, an empty cell takes the other side's type), coercion of texts to numbers (including `%` and ISO dates) and of numbers to texts in General format, error propagation, implicit intersection, array lifting of operators and scalar functions with broadcasting (#N/A outside), the 1900 date system (serial 60, Excel's 29 February 1900, is read approximately).
- **Dependency graph:** single-cell references are one sorted key array (sheet, column, row); a range is one entry per formula in a list per (sheet, column) (ranges wider than 64 columns in one list per sheet), so `$M$2:M2` is one range node per formula, not up to 50,000 single edges. A second index lists formula cells per column in row order.
- **Recalculation:** `SetValue` marks the cell changed (and a spill anchor whose range it falls in); `Recalculate` walks the dependents from the changed cells (and from the spill ranges of dirty anchors), adds the volatile formulas (`NOW`, `TODAY`, `OFFSET`, `INDIRECT`) and their dependents, orders the dirty set with an iterative Tarjan pass (no recursion, so the 10,000-cell chain needs no deep stack) and evaluates each formula when its component is complete. A component of more than one formula, or a formula that reads itself, is a cycle: every formula of it is `#CALC!`. References known only at run time (`OFFSET`, `INDIRECT`, a spill range, `:` between two run-time references) calculate the dirty formulas they reach on demand.
- **Spill:** an array result spills into its range when every cell other than the anchor is empty (or the anchor's own former spill); otherwise the anchor is `#SPILL!`. A spill whose range changes starts one more pass for the formulas that read the old or new range; a blocked anchor is calculated again when its range is freed.

### Functions

The 32 functions `formulas.xlsx` uses, all checked against Excel's values: `AND`, `ANCHORARRAY` (as `#`), `COUNTIFS`, `FILTER`, `FIND`, `HOUR`, `IF`, `IFERROR`, `INDEX`, `INDIRECT`, `LEFT`, `LEN`, `LET`, `MATCH`, `MID`, `MOD`, `NOW`, `OFFSET`, `OR`, `SEQUENCE`, `SORT`, `SORTBY`, `SUBSTITUTE`, `SUM`, `SUMIFS`, `TODAY`, `TRIM`, `UNIQUE`, `VLOOKUP`, `XLOOKUP`, `XMATCH`, `YEAR` (`NOW`, `TODAY`, `HOUR`, `YEAR`, `OFFSET` and `INDIRECT` sit in the volatile cone and are compared between incremental and full recalculation only, not with Excel).

Also implemented, used by no test workbook and **not checked against Excel**: `ABS`, `AVERAGE`, `COLUMN`, `COLUMNS`, `CONCAT`, `CONCATENATE`, `COUNT`, `COUNTA`, `COUNTIF`, `DATE`, `DAY`, `IFNA`, `INT`, `ISBLANK`, `ISERROR`, `ISNUMBER`, `ISTEXT`, `LOWER`, `MAX`, `MIN`, `MINUTE`, `MONTH`, `NOT`, `RIGHT`, `ROUND`, `ROW`, `ROWS`, `SECOND`, `SUMIF`, `UPPER`.

**Not supported:** every other function. A formula that uses one parses with the function as `#NAME?`, and `Computes` is false for its cell (the reason is `UnsupportedReason`). In `formulas.xlsx` and `formulas-1m.xlsx` every formula is computed. Known gaps inside the supported functions: `XLOOKUP` with an array of lookup values (no lifting) returns `#VALUE!`; text comparison and sorting use ordinal comparison ignoring case, not Excel's collation (no test cell depends on it); no `#GETTING_DATA`-style errors (they read as `#VALUE!`).

## The Formualizer candidate

[Formualizer](https://crates.io/crates/formualizer) 0.18.0 (the newest release on crates.io, pinned with `=0.18.0` and `Cargo.lock`), **used as released**: no patch, no fork, no function added in Rust. It sits behind a C interface (`formualizer-shim/`, a Rust `staticlib`) that `Engine.Rust/FormualizerEngine` calls through `LibraryImport`; the Native AOT publish links the static library into `sheets-engine` (`DirectPInvoke` and `NativeLibrary` in `EngineBench/EngineBench.csproj`), so there is no separate DLL.

- **API:** the shim holds a `formualizer::Workbook`, Formualizer's documented integration API over its engine, in the interactive configuration (`WorkbookConfig::interactive()`: dependency graph built at the first calculation, an unparsable formula becomes an error value), changelog off, dates and times handed out as serial numbers (`TemporalEgress::Serial`). Parallel evaluation is off unless `FZ_PARALLEL=1` is set (Formualizer's own default is on; both are measured).
- **Load:** `fz_set_value` and `fz_set_formula` collect the cells; `fz_end_load` (called at the end of `FormualizerEngine.Load`) hands them over in bulk: values with `Workbook::set_values` in blocks of 65,536 rows, each row padded to the block's width with empty cells (bounded at 8 Mi cells a block), then the formula texts staged (`stage_formula_text`). The dependency graph (`prepare_graph_all`) and the evaluation run in the first `fz_recalc_all`. Edits after the load go through `set_value` and `set_formula`; `fz_recalc` is `evaluate_all` (dirty and volatile cells). Cached values of formula cells are not handed over.
- **Equal-width blocks:** a block with ragged rows (a row whose last cells are empty, as the comment column of the rule rows often is) takes Formualizer's non-rectangular write path, one rectangle per run of equally long rows, and its cost grew with every block already written: the first version of the shim spent 380 s handing over the values of `formulas-1m.xlsx` (1.1 s for the first block of 65,536 rows, 22.6 s for the seventh; `FZ_TRACE=1` prints the phases). Padded, every block takes about 73 ms and all values 2.2 s, and load plus full recalc of `formulas.xlsx` fell from about 3.8 s to 3.1 s. This is a way of calling the released API, not a change of it.
- **Spill cap:** `config.eval.spill.max_spill_cells = u32::MAX`. Formualizer's default caps a spill at 10,000 cells ("conservative ... avoid graph blowups"), and the `FILTER` of `formulas.xlsx` spills 75,872 cells, which made it `#SPILL!` where Excel spills. The setting is public and documented; Excel caps a spill only by the sheet.
- **Errors:** Formualizer's kinds map to `ErrorKind` one to one; `#N/IMPL` (not implemented) reads as `#NAME?`, a cycle (`Circ`) as `#CALC!` (the cycle check passes on it), Formualizer's internal `Error` and `Cancelled` as `#VALUE!`.
- **Names and prefixes:** defined names are `NamedDefinition::Formula` (workbook scope, or the sheet scope of `Sheet!name`). The `_xlfn.` and `_xlfn._xlws.` prefixes of the file are kept: Formualizer's function registry resolves them.
- **`Computes`:** false when Formualizer does not compute the formula: the cell has no formula tree; Formualizer could not parse the text (under the interactive `CoerceToError` policy the tree is the literal `#ERROR!` "Malformed formula" and the cell is listed in `formula_parse_diagnostics`; it reads `#VALUE!`); the formula names a function Formualizer's registry does not know (`function_registry::get`, checked over the whole tree); or the value is `#N/IMPL`. A cell set to a good formula after a parse failure counts as computed again. The parse-failure part came after the timed runs (the fix commit after `14e7104f`); `fz_computes` is not on a timed path, so the timed code of `14e7104f` (the commit column of the CSVs) is unchanged.
- **The interface** (`formualizer-shim/src/lib.rs`, module comment): only C types cross it (UTF-8 as pointer and length, zero-based rows and columns, kinds and error kinds as `Engine.Common`'s byte values); every function returns 0 or a negative code (-1 bad argument, -2 engine error, -3 panic); every call runs inside `catch_unwind`, so no panic unwinds into .NET (`panic = "unwind"` in the release profile so it can be caught); the text `fz_get` returns is owned by the handle and valid until the next call on it (the caller copies it and never frees it); `fz_free` releases the handle. `fz_read_range` fills a kind byte and a number per cell (an error's number is its kind; a text cell is then read with `fz_get`).
- **Release only:** `fz_build_profile()` says `release` or `debug` (from `debug_assertions`); `run` refuses with exit 2 when the linked shim is not a release build (`Engines.TimingProblem`), and an executable without the library answers every `--engine formualizer` command with exit 2 ("not linked into this executable"). The Rust tests (`cargo test --release`) assert the profile too.
- **The mirror:** Formualizer keeps its own copy of every value (its Arrow column store) and its own formula trees; Sheets would hold the cells in its own model as well, so a Rust core means two copies of a sheet. The memory row below is the whole process (the harness's `WorkbookInput` included, as for the C# candidate).

### Functions

All 32 functions of `formulas.xlsx` are computed by Formualizer as released: **`Computes` is false for no cell** of `formulas.xlsx` or `formulas-1m.xlsx` (510,225 of 510,225 formula cells computed), and no function had to be left out or added. So the list of functions Formualizer lacks for the test workbooks is empty; functions outside the workbooks were not surveyed.

### Commands

```
# the shim (release; the tests must pass and report the release profile)
cd spikes/sheets/engine/formualizer-shim
cargo test --release
cargo build --release
cargo rustc --release --lib --crate-type staticlib -- --print native-static-libs   # the system libraries to link

# publish with the shim linked (the library is picked up when it exists; Windows needs vswhere on PATH as above)
dotnet publish spikes/sheets/engine/EngineBench -c Release -r win-x64 -o artifacts/spikes/sheets-engine/win-x64-fz
# the same without it (size comparison; --engine formualizer then exits 2)
dotnet publish spikes/sheets/engine/EngineBench -c Release -r win-x64 -p:LinkFormualizer=false -o artifacts/spikes/sheets-engine/win-x64-plain

sheets-engine check --engine formualizer --data artifacts/spikes/sheets --excel artifacts/spikes/sheets/excel
sheets-engine run --engine formualizer --data artifacts/spikes/sheets --runs 10 --warmup 2 --machine <label> --commit <sha> --out spikes/sheets/engine/results/formualizer.csv
FZ_PARALLEL=1 sheets-engine run ... --out spikes/sheets/engine/results/formualizer-parallel.csv
FZ_TRACE=1 sheets-engine measure-file --engine formualizer --file artifacts/spikes/sheets/formulas-1m.xlsx   # the phases of one load on stderr
```

`-p:FormualizerShimDir=<dir>\` links another build of the library (a debug build is refused by `run`).

### Linking per platform

The system libraries are the shim's `--print native-static-libs` output; the Native AOT link brings the C runtime and the platform's base library itself.

| RID | rustc's list | linked in addition by `EngineBench.csproj` | proof |
|---|---|---|---|
| win-x64 | `kernel32.lib ntdll.lib userenv.lib ws2_32.lib dbghelp.lib synchronization.lib /defaultlib:msvcrt` | `ws2_32.lib userenv.lib ntdll.lib dbghelp.lib synchronization.lib` | Windows PC: publish with 0 `IL2xxx`/`IL3xxx` warnings, the check above |
| linux-x64 | `-lgcc_s -lutil -lrt -lpthread -lm -ldl -lc` | `-lgcc_s -lutil -lrt -lpthread -lm -ldl` | hosted `ubuntu-24.04`: shim tests pass, publish without trim or AOT warning, `check` exit 0 for both engines |
| osx-x64 | `-liconv -framework CoreFoundation -lSystem -lc -lm` | `-liconv -framework CoreFoundation` | hosted `macos-15-intel`: the same |

The CI proof ran on the throwaway branch `tmp/m05-sheets-link` (a workflow that exists only there): build and test the shim, publish with and without it (no `IL2xxx`/`IL3xxx` warning), generate the test data and run `check` for both engines without `--excel` (no Excel there; MatchesExcel is skipped, the other three checks pass). Runs: [50844083067](https://github.com/benjo-code/raffica/actions/runs/50844083067) (commit `bb1f9f44`, the first link lines: Linux `-lpthread -ldl -lm`, macOS `-framework CoreFoundation -framework Security`, both green) and [50855829073](https://github.com/benjo-code/raffica/actions/runs/50855829073) (the code of `14e7104f` with the link lines of the table, both green). The branch stays until the owner deletes it. Both runs predate the fix after `14e7104f` (the `Computes` fix and the size row); the link lines did not change since, and the CI proof was not repeated for it.

### Native size

| RID | without the shim | with the shim | added |
|---|---|---|---|
| win-x64 (`sheets-engine.exe`, Windows PC, commit `14e7104f`) | 32,082,432 bytes (30.60 MiB) | 50,644,480 bytes (48.30 MiB) | **18,562,048 bytes (17.70 MiB)** |
| linux-x64 (hosted `ubuntu-24.04`, the code of `14e7104f`) | 28,941,296 bytes (27.60 MiB) | 44,651,104 bytes (42.58 MiB) | 15,709,808 bytes (14.98 MiB) |
| osx-x64 (hosted `macos-15-intel`, the code of `14e7104f`) | 29,072,552 bytes (27.73 MiB) | 43,148,960 bytes (41.15 MiB) | 14,076,408 bytes (13.42 MiB) |

(`native-size` in the CSVs is the executable that was timed.)

**One publish per engine for the size row.** The publish links the shim whenever the library exists, so a C# run from a linked executable would count Formualizer's bytes. `run` therefore writes `native-size` only for `--engine formualizer` or from an executable without the shim; a run of another engine from a linked executable writes `native-size-with-shim` in bytes instead. On the owner's machines the C# rows (`native-size` included) come from the `-p:LinkFormualizer=false` publish and the Formualizer rows from the linked one:

```
# win-x64 (Windows PC; "Microsoft Visual Studio\Installer" on PATH)
dotnet publish spikes/sheets/engine/EngineBench -c Release -r win-x64 -p:LinkFormualizer=false -o artifacts/spikes/sheets-engine/win-x64        # csharp
dotnet publish spikes/sheets/engine/EngineBench -c Release -r win-x64 -o artifacts/spikes/sheets-engine/win-x64-fz                              # formualizer (cargo build --release first)
# linux-x64 (Linux laptop)
dotnet publish spikes/sheets/engine/EngineBench -c Release -r linux-x64 -p:LinkFormualizer=false -o artifacts/spikes/sheets-engine/linux-x64    # csharp
dotnet publish spikes/sheets/engine/EngineBench -c Release -r linux-x64 -o artifacts/spikes/sheets-engine/linux-x64-fz                          # formualizer
# osx-x64 (Intel Mac)
dotnet publish spikes/sheets/engine/EngineBench -c Release -r osx-x64 -p:LinkFormualizer=false -o artifacts/spikes/sheets-engine/osx-x64        # csharp
dotnet publish spikes/sheets/engine/EngineBench -c Release -r osx-x64 -o artifacts/spikes/sheets-engine/osx-x64-fz                              # formualizer
```

`results/csharp.csv` was measured before the shim existed, so its `native-size` is a publish without it.

### Licence of the Rust dependencies

Checked on the real build graphs of `x86_64-pc-windows-msvc`, `x86_64-unknown-linux-gnu`, `x86_64-apple-darwin` and `aarch64-apple-darwin` (`cargo tree --locked --target <t> -e normal,build --prefix none`, the licence of each crate from `cargo metadata`; 83 to 86 crates per target, 89 in their union, Formualizer and all its crates included). Every crate has an allowed licence or offers one. One line per licence family:

- `MIT OR Apache-2.0` (and the spellings `Apache-2.0 OR MIT`, `MIT/Apache-2.0`): Formualizer itself (`formualizer`, `-eval`, `-common`, `-parse`, `-workbook`, `-macros`; LICENSE-MIT and LICENSE-APACHE in each package) and most of the rest.
- `Apache-2.0`: `arrow-arith`, `-buffer`, `-cast`, `-cmp`, `-data`, `-ord`, `-schema`, `-select`, `-string`; `Apache-2.0 AND MIT`: `arrow-array`.
- `MIT`: `atoi`, `bytes`, `libm`.
- `(MIT OR Apache-2.0) AND Unicode-3.0`: `unicode-ident`, `unicode-normalization`.
- `Apache-2.0 WITH LLVM-exception OR Apache-2.0 OR MIT`: `rustix`, `linux-raw-sys` (Linux and macOS only).
- `BSD-2-Clause OR Apache-2.0 OR MIT`: `zerocopy`, `zerocopy-derive`.
- `Unlicense OR MIT`: `aho-corasick`, `memchr`.
- `Apache-2.0 OR BSL-1.0`: `ryu`.
- `Zlib OR Apache-2.0 OR MIT`: `tinyvec`.
- The shim: GPL-3.0-or-later (this repository).

In `Cargo.lock` (151 packages) but in none of these build graphs, among others: `tiny-keccak` 2.0.2 (**CC0-1.0**, not on the allowed list; it comes only through `ahash`'s `compile-time-rng` on `wasm32`, via `const-random-macro`, a build-time proc macro; on the targets above `arrow-array` uses `runtime-rng`) and `r-efi` (`MIT OR Apache-2.0 OR LGPL-2.1-or-later`, UEFI only, with allowed options). CC0 is GPL-compatible and is on the project's corpus allow list; a product that takes the Rust core must keep `wasm32` out or decide on CC0.

## Binding results (three machines, `a85338f3`, 2026-12-22)

The binding runs (`../README.md`, "The binding runs"): Native AOT publish of `a85338f3`, median of 10 runs after 2 warm-ups, CSVs in `results/<machine>/`: `engine-csharp.csv` (the publish with `-p:LinkFormualizer=false`, so its `native-size` is the plain executable), `engine-formualizer.csv` (`FZ_PARALLEL` unset) and `engine-formualizer-parallel.csv` (`FZ_PARALLEL=1`). **The Linux laptop is binding** (on mains power: `machines/linux-hp-probook.txt` says `Mains power online (1 = plugged in): 1`, governor `powersave`, energy preference `balance_performance`, turbo on); the Windows PC (`windows-i5-9500t`, run by hand with the job's steps) and the Intel Mac (`intel-mac`) are recorded. Before the timed runs, `sheets-engine check` without `--excel` passed for both engines on all three machines (LoadsEveryCell, IncrementalEqualsFull, CyclesAreErrors); MatchesExcel needs Excel and is the Windows PC's result (below, and "Formualizer against the C# candidate").

**The limits** (judged on the Linux laptop, in bold):

| Metric | Limit | Candidate | Windows PC | Linux laptop | Intel Mac | Verdict |
|---|---|---|---:|---:|---:|---|
| edit, few dependents (`Lookup!E4`, 10 `COUNTIFS`) | ≤ 16 ms | C# | 3.69 | **3.66** | 4.53 | met |
| | | Formualizer serial | 9.02 | **7.63** | 9.03 | met |
| | | Formualizer parallel | 14.94 | **12.11** | 8.80 | met (on the Mac one of ten runs took 16.45 ms) |
| viewport read (5,000 values) | ≤ 2 ms | C# | 0.0307 | **0.0265** | 0.0361 | met |
| | | Formualizer serial | 0.828 | **0.641** | 0.995 | met (slowest single run 3.46 ms on the laptop, 9.18 on the Mac) |
| | | Formualizer parallel | 0.869 | **0.647** | 0.994 | met (slowest single run 3.49 and 9.62 ms) |
| every value equal to Excel's (`formulas.xlsx`, 607,352 cells) | 0 unexplained differences | C# | 0 differ | no Excel | no Excel | met (Windows PC, 2026-12-21, `31c6ed35`) |
| | | Formualizer | 0 differ | no Excel | no Excel | met (Windows PC, 2026-12-21, `14e7104f`) |

**Recorded** (ms unless noted; the sums are of the medians, because the C# load builds the graph and Formualizer builds it in its first recalculation):

| Metric | Candidate | Windows PC | Linux laptop | Intel Mac |
|---|---|---:|---:|---:|
| load + full recalc `formulas.xlsx` | C# | 4,602 | 3,887 | 4,979 |
| | Formualizer serial | 3,122 | 2,008 | 3,805 |
| | Formualizer parallel | 2,435 | 1,672 | 3,256 |
| load + full recalc `formulas-1m.xlsx` | C# | 5,278 | 4,854 | 6,475 |
| | Formualizer serial | 7,970 | 5,816 | 9,343 |
| | Formualizer parallel | 7,624 | 5,614 | 9,151 |
| full recalc `formulas-1m.xlsx` alone | C# | 349 | 321 | 419 |
| | Formualizer serial / parallel | 2,029 / 1,695 | 1,616 / 1,435 | 2,472 / 2,236 |
| edit, many dependents (`Lookup!E2`, 50,000 `XLOOKUP`) | C# | 304.6 | 282.6 | 336.2 |
| | Formualizer serial / parallel | 121.7 / 57.0 | 84.1 / 46.2 | 162.9 / 102.1 |
| memory after load and recalc of `formulas-1m.xlsx` (working set, MiB) | C# | 1,323 | 1,327 | 720 |
| | Formualizer serial / parallel | 1,013 / 1,008 | 1,545 / 1,572 | 585 / 665 |
| native size of `sheets-engine` (MiB) | C# (no shim) | 30.60 | 27.60 | 27.73 |
| | Formualizer (shim linked) | 48.30 | 42.58 | 41.15 |
| | added by the Rust core | 17.70 | 14.98 | 13.43 |

- The loads and recalculations of `formulas.xlsx` alone: C# 1,298 / 1,185 / 1,579 ms load and 3,303 / 2,702 / 3,400 ms recalc; Formualizer 672 / 420 / 734 ms load and 2,450 / 1,588 / 3,071 ms recalc serial (1,765 / 1,250 / 2,525 parallel), on the Windows PC / the Linux laptop / the Mac (the rows of the CSVs).
- The memory row is the whole process (the harness's own copy of the input included). On the Windows PC Formualizer uses about 310 MiB less than the C# candidate, on the Linux laptop about 220 MiB more; the Mac's numbers (8 GiB of memory) are lower for both. Why the machines differ was not looked into.
- The binding Windows rows agree with the earlier Windows rows of `results/*.csv` (the same PC, see "Results" below): C# edit-few 3.69 against 3.74 ms, full recalc of `formulas.xlsx` 3,303 against 3,310 ms.
- **Decision:** both candidates meet every limit on the Linux laptop, so by the spec's rule the C# engine wins; `Docs/DECISIONS.md`, "Raffica Sheets: the formula engine (M5)".

## Results (Windows PC, Intel Core i5-9500T, Native AOT, median of 10 runs after 2 warm-ups)

**Machine label corrected (2026-12-22):** the Windows PC of these spikes is an HP ProDesk 600 G5 Mini with an Intel Core i5-9500T (6 logical processors, 31.8 GiB). The earlier rows and this README named it "Ryzen 7 7800X3D" (labels `windows-7800x3d`, `Windows Ryzen 7 7800X3D` and `windows-pc`), which was wrong; the labels were corrected to `windows-i5-9500t` (`Windows Intel Core i5-9500T` in the Excel rows), the numbers are unchanged. The owner's Ryzen PC of the Write measurements is another machine.

Check of 2026-12-21 on the AOT publish of commit `31c6ed35`: all four checks pass; 607,352 cells compared with Excel's copy (97,135 of them in or next to Excel's spill ranges and not formula cells), 2,957,198 cells swept for values Excel does not have (0 found), **0 differ**, so `explained.json` is empty; 0 cells not computed.

Both CSVs are from the same PC. `results/csharp.csv` was measured on the AOT publish of commit `31c6ed35` (machine label `windows-i5-9500t`, written `windows-7800x3d` before the correction). `results/csharp-first.csv` carries `826f590e-dirty` and the label `windows-i5-9500t` (written `windows-pc` before the correction): it was measured on an uncommitted earlier working state of this folder, so it cannot be rebuilt from a commit. That state is `csharp.csv`'s code without the `COUNTIFS`/`SUMIFS` change below, without the `profile` command and its build switch, and with the older MatchesExcel (spills compared from Excel's side only). Those are all the differences between the two executables; only the first one is on a timed path. (An intermediate `csharp.csv`, measured on the code of commit `f33b66e6`, had evaluation counters for `profile` in every formula evaluation and was slower where many formulas are evaluated: 382.3 ms on the 1m full recalc (8 percent) and 306.5 ms on edit-many (3 percent); it was replaced by this one and the counters now exist only in a `-p:SheetsProfile=true` build.)

Median (min to max) of 10 runs:

| Metric | `results/csharp-first.csv` | `results/csharp.csv` (after the optimisation) | Limit (spec, binding on the Linux laptop) | Excel on the PC |
|---|---|---|---|---|
| load `formulas.xlsx` | 1,287.6 ms (1,281.1 to 1,314.6) | 1,288.6 ms (1,283.2 to 1,300.9) | recorded | (open 14,845.6 ms, not comparable) |
| full recalc `formulas.xlsx` | 3,568.2 ms (3,553.7 to 3,604.0) | **3,310.3 ms** (3,294.0 to 3,334.2) | recorded | 2,277.4 ms |
| load `formulas-1m.xlsx` | 4,935.6 ms (4,900.0 to 5,016.2) | 4,913.3 ms (4,898.3 to 4,998.8) | recorded | |
| full recalc `formulas-1m.xlsx` | 353.1 ms (349.3 to 364.3) | 352.6 ms (346.2 to 373.4) | recorded | 135.7 ms |
| memory after load and recalc of `formulas-1m.xlsx` (working set) | 1,323.3 MiB (1,323.1 to 1,323.5) | 1,323.3 MiB (1,323.1 to 1,323.4) | recorded | |
| edit, few dependents (`Lookup!E4`, 10 `COUNTIFS`) | 15.57 ms (15.44 to 15.91) | **3.74 ms** (3.73 to 3.99) | ≤ 16 ms | 20.4 ms |
| edit, many dependents (`Lookup!E2`, 50,000 `XLOOKUP`) | 293.0 ms (292.2 to 320.2) | 296.3 ms (295.6 to 299.6) | recorded | 25.0 ms |
| viewport read (250 × 20 = 5,000 values) | 0.0321 ms (0.0314 to 0.0673) | 0.0327 ms (0.0324 to 0.0944) | ≤ 2 ms | |
| native size of `sheets-engine.exe` | 30.572 MiB | 30.582 MiB | recorded | |

Load and full recalc run in a fresh child process per run (`measure-file`); the input is read untimed first. The edit cases alternate two values of the edited cell and read the changed values (`Calc!O2:O11`, `Calc!A2:A50001`) inside the timing. The memory includes the string pool of the one million rule rows. The Linux laptop and the Intel Mac runs are recorded in "Binding results" above.

### The optimisation round

`sheets-engine profile` on the first version: edit-few spent 14.97 of 14.99 ms in formula evaluation (18 formulas: the ten `COUNTIFS` of `Calc!O2:O11` and the eight volatile cells), so the graph was not the cost; each `COUNTIFS` read 2 × 50,000 cells one `Store.Get` at a time and compared texts per cell. The one change: `COUNTIFS` and `SUMIFS` over single-column references now work block by block on the store's arrays (`Functions/Criteria.cs`, `ColumnConditional`): one mask of the rows every criterion accepts, a text criterion judged once per distinct string id instead of once per cell, a numeric criterion compared on the raw doubles. The same `Criterion.Matches` decides every value, so the answers are unchanged (the check passes again on the new publish). edit-few went from 15.57 to 3.74 ms and the full recalc of `formulas.xlsx` (which holds 210 `COUNTIFS` and `SUMIFS`) from 3,568 to 3,310 ms, both with no overlap of the min-to-max ranges. Every other time and the memory overlap with `csharp-first.csv` (within run-to-run noise); the 1m workbook has no `COUNTIFS`. The executable is 10 KB larger (the new code). The profile was taken on a build with evaluation counters; the numbers it printed are in the task report, not in the CSVs.

Not done (one round only), for the record: edit-many is 50,000 linear `XLOOKUP` searches over 1,000 rows (3.7 µs each); an index per lookup range would cut it. The running sum `SUM($M$2:M2)` re-adds its whole range per formula (about 1.25 billion cell reads in a full recalculation); prefix sums would cut the full recalc.

### Formualizer against the C# candidate

Check of 2026-12-21 on the AOT publish of commit `14e7104f` with the shim linked (`check --engine formualizer --data artifacts/spikes/sheets --excel artifacts/spikes/sheets/excel`, exit 0): all four checks pass; 762,915 inputs read back; 510,225 formula cells, 510,225 computed, **0 not computed**; 607,352 cells compared with Excel's copy (97,135 in or next to Excel's spill ranges), 2,957,198 swept (0 found), 8 in the volatile cone skipped, **0 differ, 0 explained** (`explained.json` has an empty `formualizer` entry, `results/diff-formualizer.csv` only its header); the incremental steps equal a fresh full recalculation; the two-cell cycle is `#CALC!` in both cells, also after an edit. The same code without `--excel` passed on hosted `ubuntu-24.04` and `macos-15-intel` (see "Linking per platform").

`results/formualizer.csv` (serial, `FZ_PARALLEL` unset) and `results/formualizer-parallel.csv` (`FZ_PARALLEL=1`) were measured on the AOT publish of commit `14e7104f` (machine label `windows-i5-9500t`, the same PC and day as `results/csharp.csv`); both files say `formualizer` in the engine column. Median (min to max) of 10 runs:

| Metric | Formualizer serial | Formualizer parallel | C# (`csharp.csv`) | Limit (spec) | Excel on the PC |
|---|---|---|---|---|---|
| load `formulas.xlsx` | 667.2 ms (663.8 to 717.4) | 665.6 ms (663.2 to 698.1) | 1,288.6 ms | recorded | |
| full recalc `formulas.xlsx` | 2,455.8 ms (2,424.9 to 2,543.6) | **1,769.6 ms** (1,746.7 to 1,794.9) | 3,310.3 ms | recorded | 2,277.4 ms |
| load + full recalc `formulas.xlsx` (sum of the medians) | 3,123.0 ms | 2,435.2 ms | 4,598.9 ms | | |
| load `formulas-1m.xlsx` | 5,923.6 ms (5,895.0 to 5,969.0) | 5,941.3 ms (5,884.1 to 5,989.2) | 4,913.3 ms | recorded | |
| full recalc `formulas-1m.xlsx` | 2,032.4 ms (2,022.7 to 2,082.4) | 1,692.0 ms (1,681.5 to 1,707.8) | **352.6 ms** | recorded | 135.7 ms |
| load + full recalc `formulas-1m.xlsx` (sum of the medians) | 7,956.0 ms | 7,633.3 ms | **5,265.9 ms** | | |
| memory after load and recalc of `formulas-1m.xlsx` (working set) | **1,012.4 MiB** (1,011.2 to 1,013.2) | 1,008.3 MiB (1,007.0 to 1,011.2) | 1,323.3 MiB | recorded | |
| edit, few dependents (`Lookup!E4`) | 9.24 ms (9.09 to 9.45) | 15.41 ms (15.14 to 16.08) | **3.74 ms** | ≤ 16 ms | 20.4 ms |
| edit, many dependents (`Lookup!E2`) | 121.7 ms (120.0 to 137.5) | **56.6 ms** (55.9 to 68.5) | 296.3 ms | recorded | 25.0 ms |
| viewport read (5,000 values) | 0.844 ms (0.834 to 4.269) | 0.869 ms (0.858 to 3.764) | **0.0327 ms** | ≤ 2 ms | |
| native size of `sheets-engine.exe` | 48.298 MiB | 48.298 MiB | 30.582 MiB (32,082,432 bytes without the shim in this commit) | recorded | |

Reading the rows:

- **Load and recalc split differently.** The C# load parses every formula and builds its graph; Formualizer's load row is the push across the interface plus the handover (values into its Arrow store, formula texts staged), and its graph is built in the first recalculation (`FZ_TRACE` on `formulas-1m.xlsx`: handover 2.7 s of the load, then graph 1.34 s and evaluation 0.69 s of the recalc). Compare the sums. On `formulas.xlsx` Formualizer is ahead (3.12 s serial, 2.44 s parallel against 4.60 s); on `formulas-1m.xlsx` the C# candidate is (5.27 s against 7.96 s and 7.63 s), and its full recalculation of the one million `IF(AND(...))` rows is 5.8 times faster.
- **Limits:** both candidates meet the two binding limits on this PC (edit-few ≤ 16 ms, viewport ≤ 2 ms). Formualizer's edit-few has 7 ms of room serial and none parallel (the median is under the limit, one of the ten parallel runs took 16.08 ms: parallel evaluation makes this small edit slower); its viewport read is 26 times the C# one (one range read across the interface and one more call per text cell) and still under the limit. The binding machine is the Linux laptop ("Binding results" above).
- **Excel column:** measured 2026-12-23 with Office signed in (`../excel/README.md`, Results); it replaces the run of 2026-12-21 from the unlicensed state (edits 68.6 and 59.0 ms).
- **Edit-many** (50,000 `XLOOKUP`s): Formualizer is 2.4 times faster serial and 5.2 times parallel than the C# candidate; Excel takes 25.0 ms, so Formualizer is 2.3 (parallel) to 4.9 (serial) times and the C# candidate 12 times slower than Excel; the C# candidate's note about an index per lookup range applies.
- **Memory:** about 311 MiB less than the C# candidate (the C# string pool of the rule rows against Formualizer's Arrow columns); both numbers include the harness's own copy of the input.
- **Size:** the Rust core adds 17.70 MiB to the Windows executable (13.4 and 15.0 MiB on macOS and Linux).

## Calls

- A cycle gives `#CALC!` in every cell of it (Excel shows 0 and a warning; the check asks for an error, and Sheets should not show a silent 0).
- Every formula is treated as a dynamic-array formula (the interface carries no flag for legacy array or implicit-intersection formulas); an array result of a plain formula spills.
- Texts compare with ordinal comparison ignoring case; `InvariantGlobalization` is on in the bench.
- The loader leaves the spilled cells of Excel's file out of the input (they are results); a spill range Excel wrote is compared as values.
- The viewport of the manifest (row 1000, column 0) is taken as zero-based.
- The edits of IncrementalEqualsFull are cumulative: step n compares against a fresh engine with all n edits applied.

Formualizer candidate:

- Formualizer is used as released; the shim's calls on it are its documented configuration: the interactive workbook, `max_spill_cells` raised to `u32::MAX` (see above), parallel evaluation only with `FZ_PARALLEL=1`.
- `#N/IMPL` reads as `#NAME?` (what Excel shows for an unknown function) and `Computes` is false for it; a cycle (`Circ`) reads as `#CALC!`.
- Load blocks are padded to equal width, and the load ends in `FormualizerEngine.Load` (`fz_end_load`); the graph is built in the first recalculation, so load and recalc are compared as a sum.
- `EngineBench/Program.cs` (shared) got one change: `run` refuses an engine `Engines.TimingProblem` names (a shim that is not a release build). `Checks.cs` and the C# candidate are unchanged.

## Licence

- **DocumentFormat.OpenXml 3.5.1** (`Engine.Common`, reading the workbooks): MIT.
- The C# candidate uses only the .NET base library.
- The Formualizer candidate: Formualizer 0.18.0 is `MIT OR Apache-2.0`; the Rust dependencies are listed by licence family in "Licence of the Rust dependencies" above.
