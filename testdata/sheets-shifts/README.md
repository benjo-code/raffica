# What inserted, deleted and moved cells make of references

What Raffica Sheets makes of the references of a formula (`src/Raffica.Sheets.Engine/Formulas/ReferenceRewrite.cs`) is compared with Excel. Everything in the files is made up.

- `sheets.txt`: the sheets of the workbook that is asked, one name a line. A sheet has its zero-based place as its number in the other files.
- `formulas.tsv`: `set<TAB>home<TAB>formula`. The home is the sheet of the formula (`0` or `1`), `moved` for a cell inside the moved area, or `name` for a defined name of the workbook. The formulas are the ones Excel shows, without `=`.
- `shifts.tsv`: `kind<TAB>sheet<TAB>area<TAB>to sheet<TAB>to<TAB>sets`, the kinds of `ShiftKind`. Each shift is done in a new workbook with the formulas of its sets.
- `excel.tsv`: a line for each formula of each shift: the first five fields of the shift, the home, the formula before and after. Never edited by hand.

`pwsh tools/excel-edit-probe.ps1 -References` writes `excel.tsv` anew (Windows, Excel, about three minutes). The current file has 11,897 answers of Excel 16.0 build 20625 with German regional settings, asked on 2026-12-28. The workbook has the names `global_name` (of the workbook) and `local_name` (of the first sheet) too.

`ReferenceRewriteTests.EveryProbedRewriteIsExcels` compares every line and counts the ones that differ for a known reason. The rules are in `Docs/sheets-excel-check.md`, "What a shift makes of references (5.3b)".

**Do not add** a move of whole columns or rows over a part of themselves (`B:B` to `A1`), or a move of whole ones to another sheet with ranges such as `B2:XFD1048576` in the formulas: Excel itself crashed three times on such cases.

## Where Sheets differs on purpose

| Case | Excel | Sheets |
|---|---|---|
| A move along both axes that takes one corner of a range along and covers another, but not all the rest | changes about a third of such ranges and leaves the others, with no rule that was found | refuses the move |
| Cells inserted beside a part of a range that goes to the end of the sheet (`A2:B4` down, `B3:D1048576`) | moves the start of the range (`B6:D1048576`), so it no longer reads cells that did not move | the range stays, as every other range of which only a part moves |
| `local_name` in a formula that moves to another sheet | makes a second name on that sheet | writes `Data!local_name` |
| `@C5:C9` when cells move to another sheet | leaves the text, so the formula reads the empty cells | follows like every other range |
| A name with one end without dollar signs (`$C$3:C8`) whose fixed end moves to another sheet | writes `$H$11:C8` with the old sheet in front | refuses the move |
| A name with columns or rows and one dollar sign (`$C:C`, `$3:5`) | writes other cells or `#REF!` | stays; a move of the whole columns or rows is refused |
| `LAMBDA(x,x+C5)(1)` | follows | refused, because the parser of Sheets does not read a LAMBDA that is called where it stands |
| Quotes of a sheet name | none for `½`, `😀`, `R0`, `XFE1` and a few more | in doubt with quotes; both read both forms |
