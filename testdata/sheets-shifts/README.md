# What inserted, deleted and moved cells make of references

What Raffica Sheets makes of the references of a formula (`src/Raffica.Sheets.Engine/Formulas/ReferenceRewrite.cs`) is compared with Excel. Everything in the files is made up.

- `sheets.txt`: the sheets of the workbook that is asked, one name a line. A sheet has its zero-based place as its number in the other files.
- `formulas.tsv`: `set<TAB>home<TAB>formula`. The home is the sheet of the formula (`0` or `1`), `moved` for a cell inside the moved area, or `name` for a defined name of the workbook. The formulas are the ones Excel shows, without `=`. The homes `plain` (the first sheet) and `movedplain` hold formulas that are no array formulas: Excel gets them through `Range.Formula`, and `C5:C9*2` then stands for the cell in the row of the formula. Excel shows it as `@C5:C9*2`, a file holds `C5:C9*2`.
- `shifts.tsv`: `kind<TAB>sheet<TAB>area<TAB>to sheet<TAB>to<TAB>sets`, the kinds of `ShiftKind`. Each shift is done in a new workbook with the formulas of its sets.
- `excel.tsv`: a line for each formula of each shift: the first five fields of the shift, the home, the formula before and after. Never edited by hand.

`pwsh tools/excel-edit-probe.ps1 -References` writes `excel.tsv` anew (Windows, Excel, about four minutes). The current file has 14,273 answers of Excel 16.0 build 20625 with German regional settings, asked on 2026-12-28. The workbook has the names `global_name` (of the workbook) and `local_name` (of the first sheet) too.

`ReferenceRewriteTests.EveryProbedRewriteIsExcels` compares every line and counts the ones that differ for a known reason. The rules are in `Docs/sheets-excel-check.md`, "What a shift makes of references (5.3b)".

**Do not add** a move of whole columns or rows over a part of themselves (`B:B` to `A1`), or a move of whole ones to another sheet with ranges such as `B2:XFD1048576` in the formulas: Excel itself crashed three times on such cases.

## Where Sheets differs on purpose

Sheets refuses a shift rather than write a formula that means something else than Excel's. Three differences are no refusals: the name of the old sheet, the quotes, and `A:XFD`, which Excel writes as `1:1048576`.

| Case | Excel | Sheets |
|---|---|---|
| A move along both axes that takes one corner of a range along and covers another, but not all the rest | changes about a third of such ranges and leaves the others, with no rule that was found | refuses the move |
| Cells inserted beside a part of a range that begins at or behind them and whose end they would push out of the sheet (`B3` down, `B5:D1048576`) | moves the start of about a quarter of such ranges (`B6:D1048576`), makes some wider and leaves the others, with no rule that was found | refuses the insertion |
| `local_name` in a formula that moves to another sheet | makes a second name on that sheet | writes `Data!local_name` |
| A move of cells that a formula reads only through ranges that stand for one cell (`C5:C9*2`, `ABS(C5:C9)`, `@C5:C9`) | leaves the formula in most cases, also on the same sheet; it follows when it reads a moved cell in another way too (`C5:C9*2+C6`) or is volatile | refuses the move. An array formula, and a formula that moves too, follow as in Excel |
| A move of a range in parentheses, with a second one or in a function Sheets does not know (`SUM((C5:C9))`, `SUM(C5:C9 B5:D5)`, `UNKNOWN_FN(C5:C9)`), in a formula that is no array formula | follows, or stays when the range stands for one cell | refuses the move, unless the formula surely reads a moved cell in another way |
| A name with one end without dollar signs (`$C$3:C8`) whose fixed end moves to another sheet | writes `$H$11:C8` with the old sheet in front | refuses the move |
| A name with one end without dollar signs, when whole columns or rows that it follows move to another sheet (`Data!$C5`) | not asked | refuses the move |
| A name with columns or rows and one dollar sign (`$C:C`, `$3:5`) | follows with one end (`$D:C`), or writes other cells (`$H$9:C$1048576`, `C$1:$C$1048574`) or `#REF!` | refuses every shift on that sheet but inserted rows for columns, which Excel leaves |
| `LAMBDA(x,x+C5)(1)`, and functions of an add-in or a sheet (`[1]!MyFn(C5)`, `Data!MyFn(C5)`) | follows (the functions of add-ins were not asked) | refused, because the parser of Sheets does not read them |
| Quotes of a sheet name | none for `½`, `x–y`, `x²`, `😀`, `R0`, `XFE1` and a few more | in doubt with quotes. Sheets reads such names without quotes too, and writes the quotes when one is typed: Excel does not read all of them (`€!A1`, `C5–x!A1`) |
