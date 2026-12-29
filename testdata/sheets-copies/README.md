# What moved, copied and filled cells take along

What Raffica Sheets makes of a sheet when cells are moved, copied, pasted or filled (`src/Raffica.Sheets.Editing/Structure/Move*.cs`, `src/Raffica.Sheets.Editing/Fill`) is compared with Excel. Everything in the files is made up. The references in formulas that a move changes have more cases of their own in `testdata/sheets-shifts`, and what a fill goes on with is in `testdata/sheets-series`.

- `objects.tsv`: one sheet a line, as in `testdata/sheets-structure`: `name<TAB>XML before the rows<TAB>rows<TAB>XML after them<TAB>names<TAB>table`.
- `edits.tsv`: `kind<TAB>cells<TAB>sheet<TAB>target`. The kinds are `Move`, `FillDown`, `FillRight`, `Fill` (the handle), `Copy` and the kinds of `PasteWhat`. The sheet is 0 for that of the object and 1 for an empty one that belongs to it. The first line is `None`: the workbook as Excel saves it without an edit.
- `excel.tsv`: a line for each object under each edit: the four fields of the edit, the name of the object and a summary of its sheet as Excel saved it, `refused` when Excel does not do it, or `same` when nothing differs from the line of `None`. An edit that goes to the other sheet has a second line for that one, with `to_` before the name. Never edited by hand.

`pwsh tools/excel-edit-probe.ps1 -Copies` writes `excel.tsv` anew (Windows, Excel; it uses the clipboard and does nothing when there is something in it). The current file has 2,479 answers of Excel 16.0 build 20625 with German regional settings, asked on 2026-12-28. **Excel ends itself when a script moves a formula that fills other cells to another sheet**, so these edits have no line, and what Sheets does there is not compared with anything.

`ExcelCopyTests.AnEditGivesWhatExcelMakesOfIt` compares every line; the places where Sheets does something else are named there, one by one, and below. With the environment variable `RAFFICA_EXCEL_CHECK_DIR` this test and `StructureOracleTests` keep the files they save in that folder, for `pwsh tools/excel-open-check.ps1`.

## Where Sheets differs on purpose

| Case | Excel | Sheets |
|---|---|---|
| A whole table is copied | makes a second table with a name of its own | refuses |
| Cells are moved, copied or filled beside a table | makes the table larger | leaves it |
| Cells of the head of a table are written over | changes the names of its columns, and formulas with them | refuses. Only a text that is typed or set into one header cell renames its column (`HeaderRenameTests`) |
| A whole table, a filter, a protected range or the cells of a scenario go to another sheet; a rule then reads another sheet | does it | refuses: Sheets cannot write that yet |
| Protected ranges are copied to another sheet | makes a second range with a name of its own | refuses |
| A formula with columns of a table is filled to the side | goes on with the next columns | refuses |
| Values of formulas that Sheets does not calculate | pastes them | refuses (`NotCalculated`): they would stay wrong for good |
| Values of a circle | its own last value | that of Sheets: it depends on where the calculation begins |
| A formula that reads whole relative rows or columns is turned | becomes a part of a column or a row | refuses |
| Both ranges of a formula with a space between them (the cells they share) are gone | writes the function `SINGLE` | keeps the space |
| A shared formula is filled up, past the first row | loses a reference that is still there | keeps it |
| Cells that a formula fills are written over | does it, and the formula shows `#SPILL!` | refuses |
| An array formula is copied to a place that overlaps its own | refuses | does it |
| Whole columns, or their formats, are copied over a part of a merged range | takes the merged cells apart, or leaves them | refuses |
| Merged cells are filled down or to the right, and do not fit | does nothing, without a word | refuses |
| One cell of a merged range is copied, or a part of one several times | takes the whole merged range each time, so the copies cover each other | copies what was selected |
| Merged cells are moved to a place that overlaps their own | loses them | moves them |
| Values are pasted into merged cells | refuses | refuses too, a single value as well, except from cells that are merged in the same way, where none is lost |
| A colour rule in cells that are written over, when all of them have another rule that the copied cells have too | stays | goes, as everywhere else |
| Rules, validations and links, when cells are filled up or to the left over a target that is no multiple | counts from the first cell, although the cells count from the nearest one | they go with their cells |
| Links of cells that are filled or copied several times, or cut by a move | the last ones get a wrong link, a cell gets two, or cells between two parts get one | each copy has the link of its cell |
| Links when cells are filled down or to the right | go | stay, or come along |
| A part of a formula that fills other cells is moved | does nothing, without a word | refuses |
| The first cell of such a formula is moved alone | forgets its results | keeps them until they are calculated again |
| Whole rows or columns are moved out of a filter | cuts the hidden name `_FilterDatabase`, not the filter | leaves both |
| Cells with notes or comments are copied | copies these too | leaves them behind without a word: Sheets keeps notes in the file and does not know them |
| A formula is copied to so many cells that more than 5,000,000 would have one, or 2,000,000 one with a text of its own (it names a sheet, or is turned), or these texts together more than 128 Mi characters | does it | refuses (`TooLarge`) |

Not among the edits of this folder: a rule for `J1:K30` that reads `C1` (`C1>1`), when `C5:E9` moves to `J12`. Excel leaves `C5` in the rule for `J5:K9`, whose cells have moved; Sheets writes `J12` there, as Excel does everywhere else.

Asked on 2026-12-29 with single workbooks (`Docs/sheets-excel-check.md`, "What copied, filled and moved cells take along"):

| Case | Excel | Sheets |
|---|---|---|
| Cells are copied or filled from rows that a filter hides, or copied several times or filled over them | leaves the hidden rows out | refuses (`HiddenByFilter`), for every hidden row of a filtered sheet: a file does not say which of them the filter hides. One copy over them, and moved cells, are done as in Excel |
| A formula, a rule or a validation with a name that only the sheet it comes from has is copied to another sheet | gives the other sheet a copy of the name | refuses (`CannotMove`); when the other sheet or the workbook has the name, it is copied as in Excel |

## Not asked of Excel

| Case | Sheets |
|---|---|
| Such a formula is moved, and the name is one of the workbook that the other sheet has too | refuses (`CannotMove`); a name of the sheet that it leaves is written with that sheet, as Excel does it (`testdata/sheets-shifts`) |
| A filter with a condition is moved up or down with all its cells, but not with whole rows | refuses (`CannotMove`) |
| A formula that fills other cells is moved to another sheet | does it; Excel ends itself when a script asks (see above) |
| A colour rule or validation that would come apart into more than 4,096 pieces or 256 rules when cells move, or that cannot be read | refuses (`CannotMove`) |
| Notes and comments of copied cells | what the table above says of Excel is known from its use, not from an answer in this folder |
