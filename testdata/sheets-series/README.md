# What the fill handle continues

What Raffica Sheets makes of cells that are dragged on by the fill handle (`src/Raffica.Sheets.Editing/Fill/SeriesFill.cs`, `SeriesText.cs`) is compared with Excel. Everything in the files is made up.

- `cases.tsv`: `direction<TAB>count<TAB>cells`: `down`, `up`, `right` or `left`, how many cells are filled, and the cells that are dragged, with `|` between them. A cell is `n:number@format` (the format only when it is not General), `t:text`, `b:TRUE`, `f:formula` or `e:` for an empty one. Columns (or rows) that are dragged together have `||` between them.
- `excel.tsv`: the same lines with the filled cells behind them, the nearest one first, or `refused` when Excel does not do it. Never edited by hand.

`pwsh tools/excel-edit-probe.ps1 -Series` writes `excel.tsv` anew (Windows, Excel). The current file has 1,320 answers of Excel 16.0 build 20625 with German regional settings, asked on 2026-12-28. Another Excel knows the names of its own language; Sheets always takes the English and the German ones, and the language of the user only says which of the two a name such as `Jan` belongs to. What an English Excel does with quarters (`Q1`, `Qtr 1`) was not asked.

`SeriesTests.EveryProbedSeriesIsExcels` compares every line but the one that Excel refuses (`- 1` and `2`). The rules are in `Docs/sheets-excel-check.md`, "What the fill handle continues (5.3b)".

## Where Sheets differs on purpose

| Case | Excel | Sheets |
|---|---|---|
| Numbers that get larger than a cell can hold (`1E+308`, `1.5E+308`) | writes 0 or one of them again and again | copies the cells from there on |
| Digits of other scripts (`Item １`, `Item ١`) | goes on | copies the text |
| A year of two digits and one of four (`1. Quartal 26`, `2. Quartal 2026`) | goes on with the years 4026, 6026, 8027 and 1002 | each of the two goes on by itself |
| Two dates with times that are not exact numbers (`46380.9`, `46381.1`) | some thousandths of a second away from the times | the times |
