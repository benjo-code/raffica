# Raffica Sheets: managing sheets (milestone 5.3.4)

Date: 2027-01-01. Builds on `2026-12-23-raffica-sheets-design.md`, whose rules hold here (Excel is the rule, all or nothing, atomic save, parts that did not change are copied byte for byte).

## Intent

Sheets of a workbook can be added, renamed, deleted and reordered, with undo, saved, and opened in Excel without repair with the values Sheets shows.

**Not in this milestone:** duplicating a sheet, hiding and unhiding, tab colours, selecting several sheets, moving or copying sheets between workbooks.

**Must never happen:** a reference that silently points at another sheet; a saved file that Excel repairs; a value shown as current that is not; the parts and texts of a deleted sheet left in the saved file (the exceptions are under Saving).

## Approaches

Today a sheet is identified by its position (`Worksheet.Index`, `DefinedName.SheetIndex`, history steps, calculator, app state, save plan).

1. **A permanent id per sheet (chosen by the owner).** History, calculator and app use the id; position is only for tabs and the file. A wide change up front; the operations are simple afterwards.
2. **Keep positions and renumber on each change.** Smaller start, but a missed place points at another sheet without an error.

Clearing the undo history on a sheet operation (Excel has no undo for delete) is out: the acceptance criteria require undo.

## Decisions

### Identity

- `SheetId` is a type of its own (a readonly record struct), not an `int`, so the compiler finds every place that uses a position where an id belongs. Ids are given at read or creation, never reused, and not written to the file.
- `Worksheet.Id` is fixed; `Worksheet.Index` (position) and `Worksheet.Name` change only through the workbook's sheet operations.
- The switch to ids is its own first step, with no change of behaviour; the existing tests stay green.
- The calculator keeps what it knows (waiting, stale, not supported) across a sheet operation. A new calculator would show old values as current.

### Operations (editing library, all or nothing, one history step each)

- **Add:** an empty, visible sheet of cells, active afterwards. From "+": directly behind the active sheet, also before a hidden one; from Shift+F11: directly before it (both as Excel does it). Name: the language's word for sheet plus the lowest free number; hidden sheets and chart sheets count, and case does not. (Excel also does not give a number again in the same session; Sheets does, so that an undo and a new "add" give the same name.)
- **Rename:** 1 to 31 characters, none of `: \ / ? * [ ]`, no apostrophe at either end, unique ignoring case (`ExcelCase`). Nothing else is refused: this Excel takes `History` and `Verlauf` (probe; older versions are known to refuse `History`, which was not asked), spaces alone, and control characters, U+FFFF and half surrogates. Only these last three are escaped in the file (`a_x0001_b`, `a_xffff_b`, `a_xd800_b`).
- **Delete:** no question. A reference becomes `#REF!` as a whole, sheet and cells (`SUM(#REF!)`, `_xlfn.ANCHORARRAY(#REF!)`), and so does a reference to a table of the sheet. Names limited to the sheet go with it, except one that something outside the sheet reads: it becomes a name of the workbook, with `#REF!`, as in Excel. Where the workbook or the reading sheet has a name like it already, Excel reads that one from then on without a word; Sheets refuses the delete (`NameTaken`). Afterwards the next visible sheet to the right is active, else the next to the left. The last visible sheet of cells cannot be deleted, also when a chart sheet stays (Excel allows that; Sheets needs cells to show). Sheets that are not sheets of cells (chart sheets) can be renamed, moved and deleted.
- **Reorder:** "Move left" and "Move right" step over the next visible sheet; drag puts the sheet where it is dropped. Hidden sheets keep their places relative to each other. A move of a visible sheet that leaves the order of the visible ones as it is changes nothing and makes no history step. Any other move of a visible sheet puts it directly before the next visible one to the right of the place asked for, so hidden ones in between stay on its left; with no visible one to the right it stands exactly at that place (as in Excel, menu and drag), and it is active. A hidden sheet, which only the library can move, goes exactly where it is asked to; the next visible sheet to its right is active then, else the next to its left (as in Excel).
- What refers to a sheet follows a rename or delete: formulas, array formulas, names, conditional formats, validations, table column formulas, charts and shapes. Texts such as `INDIRECT("Data!A1")` are not rewritten, and neither are hyperlinks inside the workbook: in Excel their place and text stay after a rename and after a delete.
- Excel saves every conditional format and validation that names another sheet in the extension list (`x14:conditionalFormatting`, `x14:dataValidation`, formulas in `xm:f`). These two follow as well, or no such file could have a sheet renamed or deleted.
- Every operation needs all sheets read and no lost formulas, as a shift does.

### Refusals

What cannot follow rightly is refused with an `EditRefusal` that has words in both languages:

- the workbook structure is protected, or the file is a shared workbook with revisions (all four operations; Excel refuses only the delete in a shared one, but Sheets does not write the revisions);
- **rename and delete only**, because they change what a name of a sheet means, anything that can name a sheet and cannot follow: form controls, ActiveX and web extensions anywhere in the file; a pivot table that reads the sheet or stands on it, and any pivot table whose source does not name its sheet (then no sheet can be renamed or deleted); volatile dependencies and connections that read cells; on any sheet an unknown relationship (slicers, timelines) or an extension with formulas other than the two above;
- **rename and delete only**, a formula, name, chart series or kept element that cannot be rewritten, except where the probe shows what Excel writes there (`#REF!` in a series and in the link of a shape);
- references over several sheets (`A:C!A1`): rename or delete of an end sheet, and a reorder that moves an end sheet. Other reorders are allowed; such formulas are not calculated by Sheets and count as not current. (Excel does all of it and writes the neighbour inside the reference for an end that is deleted or moved past the other end; the rules are in `Docs/sheets-excel-check.md`. Refusing is stricter on purpose.)

### Undo

- A history step holds the removed `Worksheet` object and puts it back with the same id, contents, formulas that became `#REF!`, and names.
- Against the 16 MiB budget a delete counts what it rewrote, not the removed sheet, which is memory that was in use already. So deleting a large sheet does not ask "cannot undo".
- The removed sheets that the history still holds are bounded together by the workbook's own cell limits; beyond that the oldest steps go.
- After a save that removed a sheet, undo and a second save give the sheet back with its notes, pictures, charts and tables: the file object keeps the removed parts in memory for as long as it is open.

### Recorded changes

Shifts are recorded and replayed on the parts the model does not hold (charts, drawings, notes), and they read sheet names while doing so. A rename or delete joins the same ordered record, and each entry carries the names as they were at that time.

### Saving

- The `sheets` list of the workbook part is written from the model (today it is kept as raw XML). `sheetId` and the relationship id of an existing sheet stay; a new sheet gets the highest `sheetId` ever given plus 1, as in Excel, and an unused relationship id.
- New sheets get a part, a relationship and a content type; removed sheets lose these and every part only they reach. `localSheetId`, the active and first tab and `docProps/app.xml` follow. The list of custom views stays as it is, as in Excel; what a sheet holds of them goes with the sheet.
- `calcChain.xml` is dropped. The file asks for a full calculation unless the caller says the results are current.
- After a sheet operation the calculator itself marks what the operation can change without changing a formula's text (`INDIRECT`, references over several sheets) to be calculated again. What it cannot calculate and what depends on the sheets (`SHEET`, `SHEETS`, `CELL`) is not current afterwards.
- **Shared strings:** once a sheet was removed, every entry that no present cell uses is emptied, keeping every index, so the texts of the sheet do not stay in the file. Not only the entries the sheet used when it was deleted: a text that was cleared and saved before the delete would stay then. The price is that entries of another program's file that no cell used are emptied too. Each save makes this anew from the table of the opened file, which stays in memory: after an undo the entries are back as they were, rich text too, and no cell ever points at an emptied one. This is the one exception to "the shared strings are never rewritten".
- **Charts of other sheets:** a reference that becomes `#REF!` keeps none of its cached values; Excel writes one point (the error for the series name, 1 for values). A series that reads through a name of the workbook keeps that name, which is `#REF!` itself then, and its cache is emptied, as in Excel.
- **What can still hold contents of a deleted sheet:** the text of a shape that was linked to a cell of it, which Excel leaves too; the sheet module in a macro project, which Excel removes and Sheets cannot (such a file opens without repair); caches of external links and the preview thumbnail, which were not asked; and the stored result of a formula on another sheet that read the deleted one, until that formula is calculated (manual calculation, or a save before the calculation ends). The file asks for a full calculation then. Excel keeps such values in manual mode too, and an emptied result would be an invented value.
- `SaveGuard` and `WorkbookComparer` learn the sheet list, and added and removed entries. Recovery copies (`Freeze`) carry the same.
- A workbook that came from a text file, and a new workbook, can get sheets too.

### App

- Tabs: a "+" behind them; double-click or F2 renames in place (Enter takes, Esc cancels, a refused name keeps the box with the reason); a menu (right click, Shift+F10, Menu key) with Add, Rename, Delete, Move left, Move right; drag to reorder with a drop line.
- The same five commands are catalog commands on the Home tab, each with its own icon, both languages, a reason in every disabled state and a line in the macOS menu. Shift+F11 is the only new key.
- An open cell entry is committed first. Undo of a sheet operation shows the sheet concerned. Each sheet keeps its scroll position and selection by id; the navigator follows.

### Excel first

A new mode `-Sheets` of `tools/excel-edit-probe.ps1` records, in `testdata/sheets-manage`, what Excel does before the code is written: the form of references after a delete (cells, ranges, whole columns, names, other sheets' rules and charts), quoting after a rename, refused names, where added and moved sheets land, references over several sheets, protected structure, hidden neighbours, what it keeps in chart caches and macro projects, whether it rewrites the ends of a reference over several sheets, and what it writes to `workbook.xml`. Where the probe contradicts a line above, the probe wins and this document is updated.

## Tests

- Unit tests per operation, with undo, redo, every refusal, and the calculator's results equal to a full calculation.
- The edit oracle (`Support/EditSteps`) gets the four operations, over the corpus.
- Save: reopen and compare; save, undo, save; a removed sheet leaves none of its texts in the package.
- Excel: `-Compare` runs the operations on the same workbooks, and `tools/excel-open-check.ps1` opens the saved files without repair.
- App: headless tests for tabs, rename box, menu, drag, commands.

## Delivery

Two pull requests: library (model, engine, editing, XLSX), then app.

## Left to the builder

Class layout inside the libraries, how removed parts are held, how the shared-string use is found, the exact look of the rename box and drop line.
