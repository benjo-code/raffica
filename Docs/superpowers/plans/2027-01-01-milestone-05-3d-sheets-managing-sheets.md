# Milestone 5.3.4: Sheets, managing sheets

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Sheets of a workbook can be added, renamed, deleted and reordered, with undo, and saved.

**Architecture:** A sheet gets a permanent `SheetId`; position is only for the tab order and the file. The four operations are edits of `WorkbookEditor`; the XLSX writer takes the sheet list from the model and adds and removes parts; the app shows the operations on the sheet tabs and as commands.

**Tech Stack:** .NET 10 (Native AOT), Avalonia 12, xUnit; Excel 16 on the Windows PC as the reference.

**Spec:** [Docs/superpowers/specs/2027-01-01-raffica-sheets-5-3-4-managing-sheets-design.md](../specs/2027-01-01-raffica-sheets-5-3-4-managing-sheets-design.md)

## Global Constraints

- Excel is the rule: Task 1's probe wins over this plan and the spec; update both where it differs.
- All or nothing: an operation that cannot be done rightly is an `EditRefusal` and changes nothing.
- Never a wrong value: what cannot be calculated is not current; `CachedValues.NotCurrent` when `Calculator.CachedValuesAreCurrent` is false.
- A save rewrites only what changed; other entries are copied byte for byte.
- Sheet names: 1 to 31 characters, none of `: \ / ? * [ ]`, no apostrophe at either end, unique ignoring case by `ExcelCase`.
- History budget: `EditOptions` (1,000 steps, 16 MiB); the removed sheet itself does not count against the bytes.
- Every string in `Strings.en.resx` and `Strings.de.resx`; every command has its own icon, a reason in every disabled state and a line in `SheetsMacMenu`.
- English in code, docs and commits; no attribution lines; stage files one by one.
- "Done" per task: `dotnet build Raffica.slnx -c Release`, the named tests, `dotnet format Raffica.slnx --verify-no-changes`. Test filters that match nothing pass silently: check the count.

## Review Focus

1. Text typed after a delete and a save that equals a text of the deleted sheet must be there in the next saved file, not empty. (Task 9)
2. Renaming to `My Sheet`, `A1`, `R1C1`, `2024` or `O'Brien` must leave formulas that Excel reads as the same sheet. (Task 4)
3. A rename that changes only the case (`data` to `Data`) is allowed and references follow. (Tasks 3, 4)
4. A new sheet with the name of a deleted one, then both operations undone, gives the first workbook back. (Task 6)
5. Deleting the sheet on screen, or undoing that, shows the right neighbour with its own scroll position and selection. (Task 11)

## Delivery

Two pull requests to `dev`: Tasks 1 to 10 on `feature/m05-3-4-sheets-managing-sheets`, then Tasks 11 to 14 on a branch from the merged `dev`.

---

## Part A: library

### Task 1: Ask Excel

**Files:**
- Modify: `tools/excel-edit-probe.ps1` (new switch `-Sheets`)
- Create: `testdata/sheets-manage/{operations.tsv,formulas.tsv,excel.tsv,README.md}`
- Modify: `Docs/sheets-excel-check.md` (section "Managing sheets (5.3.4)")

**Interfaces:**
- Produces: `excel.tsv`, lines `case<TAB>what<TAB>before<TAB>after` (what = formula, name, rule, validation, link, series, order, refused, xml, and shown and value beside a formula); later tasks' tests read it. Formulas and names are in the form of the file. `testdata/sheets-manage/README.md` describes the fields and names the lines that Sheets answers differently.

- [ ] **Step 1:** Add `-Sheets` in the style of `-References` (own hidden Excel, refuses to run while one is open, writes only on success). Cases:
  - delete: references to a cell, a range, whole columns and rows, `C5#`; in cells, arrays, names (of the workbook and of another sheet), conditional formats, validations, hyperlinks, chart series, table columns;
  - rename: the same places; new names `My Sheet`, `A1`, `R1C1`, `2024`, `O'Brien`, `Über`, case only;
  - refused names: `History`, `Verlauf`, `a:b`, `'a`, `a'`, 32 characters, a name differing only in case;
  - add: where `Sheets.Add` and the "+" land; default name; move beside hidden sheets;
  - `A:C!A1` under rename and delete of an end and of a middle sheet, and under moves of each;
  - protected structure: what is refused;
  - saved file: `sheetId`, `r:id`, `localSheetId`, `activeTab`, `firstSheet`, `app.xml`, chart caches after a delete, and an `.xlsm` with a module on the deleted sheet.
- [ ] **Step 2:** Run `pwsh tools/excel-edit-probe.ps1 -Sheets`. Expected: exit 0, `excel.tsv` written. Read it; never edit it by hand.
- [ ] **Step 3:** Record the answers in `README.md` and `Docs/sheets-excel-check.md`; correct the spec and Tasks 3 to 8 where they differ.
- [ ] **Step 4:** Commit: `test(sheets): ask Excel what adding, renaming, deleting and moving sheets does`

### Task 2: `SheetId` instead of positions (no change of behaviour)

**Files:**
- Create: `src/Raffica.Sheets.Model/SheetId.cs`
- Modify: `Model/{Workbook,Worksheet,DefinedName,SheetState,Workbook.Freeze}`, `Engine/Calculation/*`, `Engine/Formulas/ReferenceRewrite.cs`, `Editing/**`, `Xlsx/**`, `Grid/**`, `src/Raffica.Sheets/**`, `bench/sheets-*`, the tests

**Interfaces:**
- Produces: `public readonly record struct SheetId(int Value)`; `Worksheet.Id { get; }`; `Workbook.Sheet(SheetId id) -> Worksheet` (throws for an unknown one); `Workbook.TrySheet(SheetId id, out Worksheet? sheet) -> bool`; `DefinedName.Sheet : SheetId?` (replaces `SheetIndex`); every `int Sheet` that identifies a sheet becomes `SheetId`. `Worksheet.Index` and `Workbook.Sheets[i]` stay for order and file positions only.

- [ ] **Step 1:** Add the type and `Worksheet.Id` (assigned by a counter of the workbook, kept by `Freeze`). Test in `Model/WorkbookModelTests`:

```csharp
[Fact]
public void ASheetIsFoundByItsIdAndIdsAreNotReused()
{
    var workbook = new Workbook();
    var (a, b) = (workbook.AddSheet("a"), workbook.AddSheet("b"));
    Assert.NotEqual(a.Id, b.Id);
    Assert.Same(b, workbook.Sheet(b.Id));
    Assert.False(workbook.TrySheet(new SheetId(999), out _));
}
```

- [ ] **Step 2:** Replace the types, from Model outward, until the solution builds. Each `workbook.Sheets[x]` left over must have a position as `x`.
- [ ] **Step 3:** Run all four Sheets test projects and `sheets-corpus check` and `run`. Expected: all pass, no expected value changed.
- [ ] **Step 4:** Commit: `refactor(sheets): identify a sheet by its id`

### Task 3: The sheet list in the model

**Files:**
- Create: `src/Raffica.Sheets.Model/SheetNameRules.cs`
- Modify: `Model/{Workbook,Worksheet,WorkbookState}.cs`
- Test: `tests/Raffica.Sheets.Tests/Model/SheetListModelTests.cs`

**Interfaces:**
- Produces: `public enum SheetNameProblem { None, Empty, TooLong, Character, Apostrophe, Taken }`; `public static SheetNameProblem SheetNameRules.Check(string name, Workbook workbook, SheetId? self)`; internal `Worksheet Workbook.InsertSheet(int at, string name)`, `void Insert(int at, Worksheet removed)`, `void RemoveSheet(SheetId)`, `void MoveSheet(SheetId, int to)`, `void RenameSheet(SheetId, string)`. `Worksheet.Index` and `Name` get internal setters. `WorkbookState` captures order, names, `ActiveSheet` and the defined names.

- [ ] **Step 1: Tests**
  - `NamesExcelRefusesHaveAProblem`: theory over `""`, 32 × `x`, `a:b`, `a\b`, `a/b`, `a?b`, `a*b`, `a[b`, `a]b`, `'a`, `a'`, another sheet's name in other case.
  - `NamesExcelTakesHaveNone`: the `refused` lines of the set `names` in `excel.tsv` whose last field is not `refused` (`History`, `Verlauf`, a space, 31 × `x`, `STRASSE` beside `Straße`, control characters). The name to check is the third field with each `<U+XXXX>` decoded to its UTF-16 unit; do not compare it with the last field as text (`<U+FF2C>ast` came back as the character itself). Lengths are UTF-16 units.
  - `ASheetMayChangeTheCaseOfItsName`: `Check("DATA", workbook, dataId) == None`.
  - `InsertRemoveAndMoveKeepIndexAndOrder`: after each call `Sheets[i].Index == i`, `ActiveSheet` still names the same sheet (when it was removed, the next visible one to the right, else to the left).
  - `AStateTakesEveryListOperationBack`: capture, do all four, restore; order, names, active sheet and defined names equal, the removed sheet is the same object.
- [ ] **Step 2:** Run `--filter-class "*SheetListModelTests"`: FAIL.
- [ ] **Step 3:** Implement. A list change raises `Revision` and `ChangedInputs`.
- [ ] **Step 4:** Run: PASS. Commit: `feat(sheets): change the sheet list of a workbook`

### Task 4: References follow a sheet

**Files:**
- Create: `src/Raffica.Sheets.Engine/Formulas/ReferenceRewrite.Sheets.cs` (make the class `partial`)
- Test: `tests/Raffica.Sheets.Tests/Engine/SheetRewriteTests.cs` (reads `testdata/sheets-manage/excel.tsv`)

**Interfaces:**
- Produces:
  - `public static bool TryRenameSheet(string formula, string from, string to, out string result)`
  - `public static bool TryRemoveSheet(string formula, string name, IReadOnlySet<string> tables, out string result)`: the whole reference becomes `#REF!`, and so does a whole structured reference to one of `tables` (those of the sheet). `Data!local_name` loses its prefix (`local_name`, which is what Excel's `[0]!local_name` means where the reading sheet has no such name; Task 6 refuses the other cases)
  - `public static bool IsEndOfSpan(string formula, string name)`
  - Same contract as `TryRewrite`: false with the formula itself when it cannot be read or the result could mean something else; only what changes is written again.

- [ ] **Step 1: Tests:** `RewritesAsExcelDid` (theory over the `formula` and `name` lines of `rename` and `delete` in `excel.tsv`; the lines of the set `table` are among those that have to equal Excel, with `Table_D` given as `tables` when Data is deleted; except references over several sheets and the differences listed in `testdata/sheets-manage/README.md`, each asserted as such); `AnEndOfAReferenceOverSheetsIsFound` (the set `span`; the ends may be quoted together, `'A:C'!A1`); `OtherWorkbooksAndTextsAreLeft` (`[1]data!A1`, `INDIRECT("data!A1")` come back unchanged); `ARenamedSheetIsQuotedWhenItHasToBe` with the names of Review Focus 2, each result parsed again and naming the new sheet.
- [ ] **Step 2:** Run: FAIL. **Step 3:** Implement over the lexer's tokens, with the quoting the lexer already knows. **Step 4:** PASS.
- [ ] **Step 5:** Commit: `feat(sheets): formulas follow a renamed or deleted sheet`

### Task 5: The calculator across a sheet change

**Files:**
- Modify: `src/Raffica.Sheets.Engine/Calculation/Calculator.cs`
- Test: `tests/Raffica.Sheets.Tests/Engine/SheetChangeCalculationTests.cs`

**Interfaces:**
- Produces: `public void Calculator.SheetsChanged()`, called after the model's list changed: it drops what belongs to removed ids, keeps waiting, stale and not-supported states of the others, marks formulas that use `INDIRECT`, `SHEET`, `SHEETS` or `CELL` or span sheets (an added, moved or deleted sheet changes their value and not their text), and then does what `Reset()` does. `Reset()`'s remark that sheets stay in their places goes.

- [ ] **Step 1: Tests:** `AfterEachSheetChangeTheResultsEqualAFullCalculation` (insert, rename, delete, move, and each taken back, on a workbook with cross-sheet references, names and `INDIRECT`, compared with `CalculationOracle.NewCalculator`); `AStaleCellStaysStaleAfterAMove`; `AReferenceOverSheetsIsNotCurrentAfterAMove`.
- [ ] **Step 2:** FAIL. **Step 3:** Implement. **Step 4:** PASS; `Calculator.Failures == 0` in each. Commit: `feat(sheets): calculate across sheet changes`

### Task 6: The four edits

**Files:**
- Create: `src/Raffica.Sheets.Editing/WorkbookEditor.Sheets.cs`, `Structure/SheetFollower.cs`
- Modify: `Editing/{EditRefusal,EditResult,History/EditStep,WorkbookEditor}.cs`
- Test: `tests/Raffica.Sheets.Tests/Editing/SheetEditTests.cs`; `EditSteps` kinds and `EditOracleTests`

**Interfaces:**
- Consumes: Tasks 3 to 5.
- Produces:
  - `EditOutcome AddSheet(int at, string name)`, `RenameSheet(SheetId sheet, string name)`, `DeleteSheet(SheetId sheet)`, `MoveSheet(SheetId sheet, int to)`
  - `EditOutcome.Sheet : SheetId?` (the sheet to show, also after undo and redo) and `EditOutcome.NameProblem : SheetNameProblem`
  - new `EditRefusal`: `SheetName`, `LastSheet`, `StructureProtected`, `SharedWorkbook`, `SheetSpan`, `CannotChangeSheet` (with `Obstacle`), `NameTaken` (a name limited to the deleted sheet is read elsewhere, and the workbook or the reading sheet has one like it already; not for the name of a sheet, which is `SheetName` with `NameProblem`). The doc comment of `Nothing` speaks of cells only and is widened to sheets
  - `Workbook.ObstacleToSheetChange : Func<SheetId, MoveObstacle>?` (set in Task 7; null allows)

- [ ] **Step 1: Tests**, one fact each:
  - `ADeletedSheetLeavesRefAsInExcel`, `ARenameFollowsInFormulasNamesRulesAndValidations`, `LinksInsideTheWorkbookStayAsInExcel`;
  - `AReadNameOfADeletedSheetBecomesOneOfTheWorkbook`, and `NameTaken` when the workbook or the reading sheet has that name already (Excel would read the other one without a word);
  - `AMovedSheetStandsBeforeTheNextVisibleOne` and `TheSheetShownAfterADelete`: all lines of the set `order`, the active sheet (`*`) included, except the numbers of added sheets. A move of a **visible** sheet that leaves the order of the visible ones as it is (`move/C/after B/order`) is `Nothing` and makes no step. A **hidden** one goes exactly where it is asked to and is not active afterwards: the next visible sheet to its right is, else the next to its left (`move/H/before A/order`, `move/H/after C/order`);
  - `UndoAfterEachSheetOperationGivesTheWorkbookBack` and redo, by `WorkbookComparer`;
  - `ANewSheetWithADeletedNameThenBothUndone`;
  - one per refusal (`LastSheet` with a chart sheet left; `StructureProtected` from `lockStructure="1"`; `SheetSpan` for rename, delete and a move of an end sheet; `SheetNotLoaded`; `LostFormulas`; a formula that cannot be rewritten), each leaving revisions, history and calculator as they were;
  - `DeletingALargeSheetDoesNotAskForTheHistory` (a sheet above 16 MiB deletes with default options);
  - `RemovedSheetsBeyondTheCellLimitsDropTheOldestSteps`.
- [ ] **Step 2:** FAIL. **Step 3:** Implement: plan first (rewrite every formula, name, rule, validation and table column formula, and the `xm:f` formulas of `x14:conditionalFormatting` and `x14:dataValidation`, the form in which Excel saves every rule that names another sheet), then apply, as `ShiftPlan` does. The step holds the removed `Worksheet`.
- [ ] **Step 4:** Add the four kinds to `EditSteps`; run `--filter-class "*SheetEditTests"` and `"*EditOracleTests"`: PASS, `WorkbookEditor.Failures == 0`.
- [ ] **Step 5:** Commit: `feat(sheets): add, rename, delete and move sheets with undo`

### Task 7: What the model does not hold

**Files:**
- Modify: `Model/WorkbookState.cs` (recorded changes), `Xlsx/{FixedParts,XlsxFile}.cs`, `Xlsx/Writing/{MovingParts,ChartPatch,DrawingPatch,CellStep}.cs`
- Test: `tests/Raffica.Sheets.Tests/Xlsx/SheetObstacleTests.cs`, `ShiftedSaveTests.cs`

**Interfaces:**
- Produces: `abstract record RecordedChange(object Edit)` with `RecordedShift(Shift, Rewrite, IReadOnlyDictionary<SheetId,string> Names, Edit)`, `RecordedRename(SheetId, string From, string To, Edit)`, `RecordedRemoval(SheetId, string Name, Edit)`; `Workbook.Shifts` becomes `Changes`. `XlsxFile` sets `ObstacleToSheetChange`.

- [ ] **Step 1: Tests:** `AShiftAndThenARenameLeaveTheChartOnTheRightCells`; `ADeletedSheetsSeriesInAChartIsAsExcelWritesIt` (`#REF!` with one point in the cache, no text of the sheet left; `#REF!` and not the localized error of `excel.tsv`; a series that reads through a name of the workbook keeps `[0]!g_data` and gets an empty cache; the link of a shape is `#REF!` and its text stays); `ARenameAndItsUndoLeaveThePartsByteForByte`; one obstacle test per line of the spec's "rename and delete only" refusal (controls anywhere, pivot source on the sheet, pivot source that is a name, volatile dependencies, unknown sheet relationship, extension with formulas other than the rules and validations of Task 6); `AddAndMoveIgnoreThem`.
- [ ] **Step 2:** FAIL. **Step 3:** Implement. A change and the one that takes it back share `Edit` and cancel, as shifts do now. **Step 4:** PASS, and `*Shift*` tests still pass.
- [ ] **Step 5:** Commit: `feat(sheets): charts follow renamed and deleted sheets`

### Task 8: Save the sheet list

**Files:**
- Create: `Xlsx/Writing/SheetListWriter.cs`
- Modify: `Xlsx/{PackageIndex,NewWorkbook,XlsxFile,XlsxFile.Save,XlsxFile.Copy}.cs`, `Writing/{SavePlan,WorkbookWriter,PackageXml,SaveGuard,SelectedSheet}.cs`, `Model/WorkbookComparer.cs`
- Test: `tests/Raffica.Sheets.Tests/Xlsx/SheetSaveTests.cs`

**Interfaces:**
- Produces: `XlsxFile` maps `SheetId` to its `SheetPart` (replaces lookup by position); a save after any of the four operations succeeds, also from a text file and a new workbook.

- [ ] **Step 1: Tests**, each saving, reopening and comparing with `SavedBook.AssertSame`:
  `SavesAnAddedARenamedADeletedAndAMovedSheet` (theory); `KeptSheetsKeepTheirPartSheetIdAndRelationship`; `LocalNamesActiveTabAndFirstSheetFollow`; `ARemovedSheetLeavesNoPartBehind` (also its drawing, chart, comments, table, printer settings); `AppXmlNamesTheSheets`; `SaveUndoSaveGivesTheSheetBackWithItsNotesPicturesAndTables`; `ATextFileCanGetASecondSheet`; `ARecoveryCopyHasTheSameSheets`; `SaveGuardRefusesAMissingOrExtraSheet`.
- [ ] **Step 2:** FAIL. **Step 3:** Implement. The `<sheets>` element is written from the model in place of the kept raw one; a removed part is kept in memory (`KeptPart`) before `Take` replaces the package. A new `sheetId` is the highest ever given plus 1. `customWorkbookViews` stays as it is (Task 1); `app.xml` leaves out names with `#REF!` and ordinary names for several areas, but lists print titles with two areas (`Data!Drucktitel`); `calcChain.xml` is dropped. A sheet's `codeName` stays, and the macro project is copied as it is, also without its sheet.
- [ ] **Step 4:** PASS; `sheets-corpus check` and `run` pass. Commit: `feat(sheets): save added, removed, renamed and moved sheets`

### Task 9: Texts of a removed sheet

**Files:**
- Create: `Xlsx/Writing/SharedStringsWriter.cs`
- Modify: `Writing/{SavePlan,SaveGuard}.cs`, `Xlsx/XlsxFile.cs`
- Test: `tests/Raffica.Sheets.Tests/Xlsx/RemovedTextTests.cs`

- [ ] **Step 1: Tests:**
  - `TheTextsOnlyTheRemovedSheetUsedAreGoneFromThePackage` (no entry of the zip holds the marker text);
  - `ATextAlsoUsedElsewhereStays`;
  - `SaveUndoSaveBringsRichTextBack` (runs equal);
  - `ATextTypedAfterwardsIsNotEmpty`: delete, save, type the removed text elsewhere, save, reopen, the cell holds it;
  - `WithoutARemovedSheetTheTableIsCopiedByteForByte`.
- [ ] **Step 2:** FAIL. **Step 3:** Implement: each save writes the table from the opened file's, kept in memory; an entry is emptied when a removed sheet used it and no present cell does (pool ids for written sheets, the part's `t="s"` cells for copied ones).
- [ ] **Step 4:** PASS. Commit: `feat(sheets): leave no texts of a deleted sheet in the file`

### Task 10: Excel, docs, pull request

- [ ] **Step 1:** Extend `ExcelEditFilesTests` and `-Compare` with the four operations and an `order` line per state.
- [ ] **Step 2:** `pwsh tools/excel-edit-probe.ps1 -Compare -Files artifacts/excel-edits` (commands in the script's help). Expected: exit 0.
- [ ] **Step 3:** Keep the files of `SheetSaveTests` (`RAFFICA_EXCEL_CHECK_DIR`) and run `pwsh tools/excel-open-check.ps1` on them. Expected: exit 0, no repair.
- [ ] **Step 4:** Decision "Raffica Sheets: managing sheets (M5.3.4)" in `Docs/DECISIONS.md`; `Docs/sheets-excel-check.md`; `CLAUDE.md` "Sheets editing (M5.3b)"; roadmap tasks 1 and 2 of 5.3.4 ticked, `dotnet run tools/roadmap.cs -- generate` and `check`.
- [ ] **Step 5:** Full build, test and format; push; pull request to `dev`; merge when CI is green.

## Part B: app

### Task 11: The session

**Files:**
- Modify: `src/Raffica.Sheets/Reading/{WorkbookSession,WorkbookSession.Edits,WorkbookOutline}.cs`, `Documents/{SheetsTab,SheetsTab.Csv}.cs`, `SheetsWindow.Sides.cs`, `Panes/NavigatorRows.cs`, `Editing/EditCommands.cs`
- Test: `tests/Raffica.Sheets.App.Tests/Editing/SheetCommandTests.cs`, `Reading/`

**Interfaces:**
- Produces: `SheetEntry(SheetId Id, int Index, ...)`; sheet edits go through `EditAsync` with `EditNeeds` for all sheets; scenes, failures, positions and pending types are keyed by `SheetId`; `EditReply` carries `EditOutcome.Sheet`, which the tab shows.

- [ ] **Step 1: Tests:** `DeletingTheSheetOnScreenShowsTheNeighbour`; `UndoShowsTheSheetAgainAtItsPosition` (scroll position and selection kept); `TheNavigatorAndTabsFollowEachOperation`; `AnOpenEntryIsCommittedFirst`; `ASheetChangeMakesTheTabDirtyAndUndoCleanAgain`.
- [ ] **Step 2:** FAIL, implement, PASS. Commit: `feat(sheets): sheet operations in the app session`

### Task 12: Commands

**Files:**
- Modify: `Commands/{SheetsCommandIds,SheetsCommandCatalog,SheetsCommandRules,SheetsRibbon}.cs`, `SheetsWindow.Commands.cs`, `Platform/MacOS/SheetsMacMenu.cs`, `Editing/RefusalText.cs`, `Strings.en.resx`, `Strings.de.resx`, shell `Icons.axaml`

**Interfaces:**
- Produces: `sheet.add` (Shift+F11), `sheet.rename`, `sheet.delete`, `sheet.moveLeft`, `sheet.moveRight`, a group "Sheet" on Home. `sheet.add` inserts before the active sheet (the "+" of Task 13 behind it; Excel does both). The new sheet's name: string `DefaultSheetName` (`Sheet{0}`, `Tabelle{0}`) with the lowest free number.

- [ ] **Step 1: Tests:** extend `SheetsCommandTests` (reasons: one visible sheet, first or last tab, protected, still reading), `CommandIconTests`, `SheetsMacMenuTests`, `RibbonFitTests`, the refusal wording guard; check Shift+F11 against `ReservedShortcuts`.
- [ ] **Step 2:** FAIL, implement, PASS. Commit: `feat(sheets): commands to add, rename, delete and move sheets`

### Task 13: The sheet tabs

**Files:**
- Modify: `src/Raffica.Sheets/Bars/SheetTabStrip.cs`, its styles, `SheetsWindow.Sides.cs`
- Create: `Bars/SheetTabStrip.Rename.cs`, `Bars/SheetTabStrip.Drag.cs`
- Test: `tests/Raffica.Sheets.App.Tests/Bars/SheetTabStripTests.cs`

**Interfaces:**
- Produces: events `AddRequested`, `RenameRequested(SheetId, string)`, `MoveRequested(SheetId, int to)`, `MenuCommand(SheetId, string commandId)`.

- [ ] **Step 1: Tests:** "+" adds behind the active sheet; F2 and double-click open the box with the name selected; Enter takes, Esc cancels; a refused name keeps the box and says why; the menu opens by right click, Shift+F10 and the Menu key and holds the five commands; a drag over 4 DIP moves, Esc cancels it; hidden sheets keep their relative places; one Tab stop remains; every control has an automation name; nothing of box, menu or drag exists before first use (`StartupTests`).
- [ ] **Step 2:** FAIL, implement (`DocumentChipDrag` is the model for the drag), PASS. Commit: `feat(sheets): manage sheets on the sheet tabs`

### Task 14: Look, docs, pull request

- [ ] **Step 1:** Native AOT publish; on a real display do each operation, undo, save, open the file in Excel and compare values. Record in `Docs/sheets-app-look.md`.
- [ ] **Step 2:** `CHANGELOG.md` `[Unreleased]`; `CLAUDE.md` "Sheets editing in the app"; tick the last task and both acceptance criteria with their evidence, status `done`; regenerate the roadmap.
- [ ] **Step 3:** Full build, test, format, CI size check; push; pull request to `dev`.
