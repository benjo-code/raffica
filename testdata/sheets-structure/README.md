# What inserted and deleted cells make of a sheet

What Raffica Sheets makes of a sheet when cells, rows or columns are inserted or deleted (`src/Raffica.Sheets.Editing/Structure`) is compared with Excel. Everything in the files is made up. References in formulas have more cases of their own in `testdata/sheets-shifts`.

- `objects.tsv`: one sheet a line, `name<TAB>XML before the rows<TAB>rows<TAB>XML after them<TAB>names<TAB>table`: the parts of the `worksheet` element around `sheetData`, the names of the sheet (`name|hidden|formula`, more than one with `;` between them) and the table part.
- `shifts.tsv`: `kind<TAB>area`, the kinds of `ShiftKind`. The first line is `None`: the workbook as Excel saves it without a shift.
- `excel.tsv`: a line for each object under each shift: the two fields of the shift, the name of the object and a summary of its sheet as Excel saved it, `refused` when Excel does not do it, or `same` when nothing differs from the line of `None`. Never edited by hand.

A summary is `element(attribute=value,...){children}` with the styles by their name (`s1` to `s4`) and without attributes that say nothing of a place. Two programs write the same sheet in other ways, so `ExcelStructureTests` first brings both sides into one form: empty cells that look as their row or column does, columns beside each other with the same settings, the order of ranges and shared formulas do not count.

`pwsh tools/excel-edit-probe.ps1 -Structure` writes `excel.tsv` anew (Windows, Excel, about a minute). The current file has 2,016 answers of Excel 16.0 build 20625 with German regional settings, asked on 2026-12-28.

`ExcelStructureTests.AShiftGivesWhatExcelMakesOfIt` compares every line; the places where Sheets does something else are named there, one by one, and below. With the environment variable `RAFFICA_EXCEL_CHECK_DIR` this test and `StructureOracleTests` keep the files they save in that folder, for `pwsh tools/excel-open-check.ps1`.

## Where Sheets differs on purpose

| Case | Excel | Sheets |
|---|---|---|
| A shift that would cut a merged range | asks, and takes the merged cells apart | refuses |
| Cells (no whole rows or columns) inserted or deleted beside a part of a filter | shows all rows first, or takes the filter away | refuses |
| Cells deleted to the left over a part of the rows of a table | pulls the cells past the edge of the table, whose columns do not belong together any more | refuses |
| Cells inserted or deleted beside a table over its whole width or height and more | refuses some of them | does it, and the whole table goes along |
| A rule or validation of a whole column, when cells to the left of it are deleted | keeps it a whole column only when all columns of the rule are among the deleted ones | keeps it a whole column |
| New rows in a table with a calculated column whose formula reads a cell below | fills the new cells before the formula has followed the shift | gives them the formula that the other rows have then |
| All rows of data of a table deleted (not among the shifts of this folder) | keeps one empty row | refuses: it would not be what was asked for |
| `SUBTOTAL(109,Table[column])` in the row of totals, when rows of the table go | the new sum | the old value, which the saved file does not vouch for: references to the columns of a table are not calculated yet |
| The first column is hidden after a deletion | scrolls the window past it | leaves the window |

## Refused by Sheets and not among the shifts of this folder

| Case | Reason |
|---|---|
| A table, or a column of one, is deleted while a formula or a name reads it. A column whose name is a part of another one's name (`Name`, `First Name`) counts as read with it | what becomes of such a formula was not asked |
| A colour rule or validation would come apart into more than 4,096 pieces or 256 rules, or has a formula that cannot be read | a bound for hostile files, and no guess |
| The sheet has an `ext` in its extension list, whatever it is for: newer rules, data bars and sparklines, but also harmless ones | Sheets keeps these as they are, with old places in them |
| One formula or name anywhere in the workbook cannot be read | it could refer to the moved cells |
