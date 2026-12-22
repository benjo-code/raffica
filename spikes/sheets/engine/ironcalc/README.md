# IronCalc as a third opinion (spike 1)

IronCalc is not a speed candidate for Sheets (spec section 5, spike 1). This folder runs the formula workbook through it once, as a third opinion on the values next to the C# engine and Formualizer, and records, from its source, how it recalculates. Throwaway spike code.

| File | What |
|---|---|
| `ironcalc-check.py` | loads `formulas.xlsx` in IronCalc, evaluates, compares every formula cell and every cell of Excel's spill ranges with Excel's saved value |
| `ironcalc-edit-timing.py` | informal: how long `evaluate()` takes with nothing changed and after one edit |
| `../results/diff-ironcalc.csv` | the differences, in the shape of `diff-csharp.csv` (`cell,excel,ours,explained`); header only, no cell differs |
| `../results/diff-ironcalc.not-computed.csv` | the cells IronCalc did not compute (`cell,excel,ours,reason`); header only, none |
| `../results/ironcalc-check.txt` | the output of the check |

## Package and licence (checked 2026-12-21, before the install)

IronCalc's PyPI package `ironcalc` **0.9.1** (the newest release; GitHub tag `v0.9.1`, commit `eb9ca75bd99160c17902359d2d87225c4571c468`), wheel `ironcalc-0.9.1-cp312-cp312-win_amd64.whl`, SHA-256 `cc4b3f98abc5a34dc8fbac4f42df03e87245a19ad9c14f70c76cd4dcf0b90101` (equal to the digest PyPI lists).

| What | Licence | Where read |
|---|---|---|
| `ironcalc` 0.9.1 (package, `ironcalc_base`, the PyO3 binding) | **MIT OR Apache-2.0** | the wheel's `METADATA` (classifiers MIT and Apache), its `licenses/LICENSE-MIT.md` and `LICENSE-Apache-2.0.md`; the CycloneDX SBOM in the wheel (`ironcalc` and `ironcalc_base`: `MIT OR Apache-2.0`); GitHub's licence API for the repository says Apache-2.0 (the repository ships both licence files) |
| 68 Rust crates compiled into the binary (the SBOM, `pyroncalc.cyclonedx.json`) | 48 `MIT OR Apache-2.0` (45) or `Apache-2.0 OR MIT` (3); 9 `MIT`; 2 `Apache-2.0`; 4 `Unlicense OR MIT` (aho-corasick, csv, csv-core, memchr); one each `Zlib OR Apache-2.0 OR MIT`, `Apache-2.0 OR BSL-1.0`, `Apache-2.0 WITH LLVM-exception`, `(MIT OR Apache-2.0) AND Unicode-3.0` and `Zlib` | the SBOM |
| Python dependencies | none (`Requires-Dist` is empty) | `METADATA`, PyPI JSON |

Everything is permissive and GPL-3.0-or-later compatible. Nothing of it enters the product: the package runs on the Windows PC for this check only.

**Install.** `pip install --user` puts the package where `python -I` (isolated mode, which the check runs under) does not look, so the check runs from a virtual environment under `artifacts/` (git-ignored): `py -3.12 -m venv artifacts/spikes/sheets-ironcalc/venv` and `venv/Scripts/python.exe -I -m pip install ironcalc==0.9.1`. The wheel and the source of the tag were downloaded into their own empty folders (`artifacts/spikes/sheets-ironcalc/wheel`, `.../src`) and only read.

## Run

```
py -3.12 -m venv artifacts/spikes/sheets-ironcalc/venv
artifacts/spikes/sheets-ironcalc/venv/Scripts/python.exe -I -m pip install ironcalc==0.9.1
artifacts/spikes/sheets-ironcalc/venv/Scripts/python.exe -I spikes/sheets/engine/ironcalc/ironcalc-check.py \
    artifacts/spikes/sheets/formulas.xlsx artifacts/spikes/sheets/excel/formulas.xlsx \
    artifacts/spikes/sheets/manifest.json spikes/sheets/engine/results/diff-ironcalc.csv \
    [--values-cache artifacts/spikes/sheets-ironcalc/work/values.pkl]
```

Exit 0 when no cell differs, 1 when some do, 2 for bad input. `--values-cache` keeps what IronCalc answered (the evaluation takes almost four minutes) so a changed comparison can run again; the committed output is from the run that wrote the cache (then the same run again from it).

The rule is Task 4's `ExcelEquality`: numbers equal at 15 significant digits (`E14`), text ordinal, logicals, error kinds equal. Excel's copy is read by the script itself (`zipfile` and `xml.etree`, no other package). Compared: every formula cell of `formulas.xlsx` (510,225) and every cell of Excel's six spill ranges (the sizes of `manifest.json`, `spills`) that is not a formula cell (77,018), minus the 8 cells of `volatileCone`. The other way round, every cell IronCalc holds that is neither an input of the workbook nor one of Excel's values must be empty (`get_all_cells`), as the C# check sweeps. A cell is **not computed** when IronCalc answers `#N/IMPL!`, `#ERROR!` or `#NAME?` and Excel's value is not that error, or is a spill cell of an anchor that is not computed; it is listed apart with the unknown function names of its formula (an unknown function is one for which `=NAME(1)` gives `#NAME?` in IronCalc), not counted as a difference.

## Result (Windows PC, 2026-12-21, Excel 16.0 build 20625 copy, IronCalc 0.9.1)

```
IronCalc 0.9.1; 510,225 formula cells, 77,018 further cells in Excel's spill ranges
compared 587,235 cells (8 in the volatile cone skipped), 0 not computed, 0 differ
```

**IronCalc equals Excel in every compared cell, spills included** (`FILTER` 75,872 cells, `UNIQUE`, `SORT`, `SORTBY`, `SEQUENCE`, `LET` and `SUM` of a `#` reference). It computes all 31 functions of the workbook and the `#` operator (the file's `ANCHORARRAY`), so **the list of functions of `formulas.xlsx` that IronCalc lacks is empty**. The check is not vacuous: with IronCalc's answers changed by hand in the cache (a text, a number by 1e-9, an `#N/IMPL!`, a value outside Excel's cells) the same script reports 4 differences and 1 not computed cell, with the expected cells.

Informal time of one run, one machine, no warm-up, a Python call into the Rust library (not a benchmark, and not comparable with the Native AOT numbers of the candidates): **load 9.5 s, `evaluate()` 226.7 s**. IronCalc is far outside the budget of a Sheets edit on this workbook, and it never claimed otherwise; see the next section for why.

`ironcalc-edit-timing.py` (the same load, one run each): `evaluate()` after the load 231.4 s, `evaluate()` again with **nothing changed 226.5 s**, and after setting `Lookup!E4` (the `editFew` cell, 10 dependents; `Calc!O2` changed from 3864 to 3847, so the edit took effect) **228.8 s**. An edit with ten dependents costs a full evaluation, as the source reading below says it must.

## How IronCalc recalculates (source of tag `v0.9.1`, `base/src/`)

**There is no persistent dependency graph and no incremental recalculation: `Model::evaluate()` recomputes every formula of the workbook each time it is called**, on demand through recursion. Evidence:

- `evaluation.rs`, `Model::evaluate` runs `run_pass` until a pass completes; `run_pass` clears the per-pass state (`evaluation.cells`, `stack`, `seen`, `seen_ranges`), then walks the dynamic anchors in their remembered order and `formula_positions()` (every formula cell of every sheet, in `(sheet, row, column)` order) and calls `evaluate_cell` for each. `evaluate_cell` and `evaluate_formula_cell` evaluate a formula the first time a pass meets it (`CellState::Evaluating`/`Evaluated`, a map valid for that pass) and evaluate the cells it reads, as it meets them, by recursion (a cell met while `Evaluating` closes a cycle: `#CIRC!`). The module comment says it: "a **pass** is the plain top-down recursion". No type holds precedents or dependents; a search of `base/src` (outside tests) for `dependents`, `precedent` and `dependency` finds none. What `evaluation.seen` records is what a formula saw at a position during one pass, used only to order spills (below).
- Nothing marks a cell dirty: `Model::update_cell_with_*` and `set_user_input` write the cell and do not evaluate; the caller calls `evaluate()`. `UserModel` (`user_model/common.rs`) calls `evaluate_if_not_paused()`, which is `self.model.evaluate()`, after every edit, unless `pause_evaluation()` was called. The measurement below agrees: with nothing changed a second `evaluate()` costs as much as the first.
- Recursion depth is bounded in formulas and stack (`max_depth`, `max_stack`, `too_deep`, `replay`): a long chain unwinds and is replayed, so the 10,000-cell chain of the workbook needs no deep stack. That is the engine's one structure for scale; it is not a graph.
- **Volatile functions:** there is no volatile flag, no list of volatile cells and nothing to schedule (`grep` for "volatile" in `base/src` finds tests only): because every `evaluate()` computes everything, `NOW`, `TODAY`, `OFFSET` and `INDIRECT` are simply computed again each time (`functions/date_and_time.rs`, `fn_now`, reads the clock at the call; `Function::returns_reference` in `functions/mod.rs` marks `INDIRECT` and `OFFSET` as returning references, which is about typing the result, not about recalculation). The cost is the point: the cone of a volatile cell is the whole workbook.
- **Spill (dynamic arrays):** supported (`types.rs`: `Cell::ArrayFormula` with `ArrayKind::Dynamic` or `Cse`, and `Cell::SpillCell { a, .. }` pointing at the anchor). An anchor writes its result into spill cells when it runs; a reader that meets a spill cell goes through `evaluate_spill_cell` (`evaluation.rs`), which reads it only after its anchor has run in the current pass. Because the area an anchor fills is known only after it has run, the pass records what formulas saw at positions (`record_seen`, `Seen::Empty`/`Occupied`); when an anchor is about to contradict a record, the pass is abandoned and restarted with that anchor before its readers (`Restart`, `RestartLog`, `sync_anchor_order`); the order of the anchors is kept across evaluations, so a sheet needs the restarts only once. An anchor whose own inputs read its area is circular. The spill functions (`SORT`, `SORTBY`, `FILTER`, `UNIQUE`, `SEQUENCE`, `LET`, `XLOOKUP` and others) are in `functions/spill_functions.rs`, `xlookup.rs` and `functions/lookup_and_reference/`. The result of this workbook agrees with Excel's in every spilled cell.
- **Functions:** **497** (the `Function` enum in `functions/mod.rs` has 497 variants and `Function::into_iter()` returns `IntoIter<Function, 497>`; the documentation tree `docs/docs.ironcalc.com/src/functions` has 472 function pages). The Python package has no list of function names to cross-check against. All 31 functions of the workbook are variants of the enum (checked one by one with `grep` on the enum: `And`, `Countifs`, `Filter`, `Find`, `Hour`, `If`, `Iferror`, `Index`, `Indirect`, `Left`, `Len`, `Let`, `Match`, `Mid`, `Mod`, `Now`, `Offset`, `Or`, `Sequence`, `Sort`, `Sortby`, `Substitute`, `Sum`, `Sumifs`, `Today`, `Trim`, `Unique`, `Vlookup`, `Xlookup`, `Xmatch`, `Year`; the `#` operator is read from the file's `ANCHORARRAY`).

**What it means for Sheets.** IronCalc owns a full workbook model (cells, styles, sheets, defined names, conditional formatting, XLSX import and export in one crate) and an engine that recomputes everything per call. A Sheets edit would be a model edit plus a full evaluation: on this workbook about 227 s, against the 16 ms limit for an edit, where the C# candidate and Formualizer keep a graph and recalculate only the dirty part. The value of IronCalc to the spike is the third opinion above (it agrees with Excel everywhere), its function list, and its test workbooks as a possible later oracle; not its speed. The likely bulk of a full pass is the running sum column (`SUM(Rules!$M$2:M<n>)` over 50,000 rows reads about 1.25 billion cells in one pass; an estimate, not profiled) next to the 50,000 `XLOOKUP`s; no range result is cached across formulas in the code read.

## Calls made

- `python -I` cannot see a `--user` install, so a virtual environment under `artifacts/` runs the check; the `--user` copy installed first was uninstalled again.
- "Not computed" is IronCalc's own answer (`#N/IMPL!`, `#ERROR!`, `#NAME?`) where Excel's is not the same error; an unknown function is told by probing IronCalc, so the script does not carry a list of 497 names. The check found none, so the rule is exercised only by the changed-cache test.
- The spill sizes come from `manifest.json` (`spills`), the anchors from the anchor address; spill cells are every cell of the range that is not a formula cell. The margin of one row and one column that the C# check compares is covered by the sweep of every cell IronCalc holds.
- The timing is one run and informal; nothing was tuned.
