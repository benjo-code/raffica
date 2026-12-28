# Sheets: The Editing Library (Milestone 5.3b) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every edit of milestone 5.3 is an operation on the model that can be undone and saved.

**Architecture:** A new UI-free library `Raffica.Sheets.Editing` runs each edit as one step: it checks first, changes the model, tells the `Calculator`, and records what it replaced (whole column blocks and whole lists). References are rewritten by one pass in the engine, which owns the lexer. The XLSX writer learns what editing produces: new parts for a new workbook and rewritten positions in parts the model does not hold.

**Tech Stack:** .NET 10, Native AOT, xunit.v3, PowerShell with Excel COM.

**Spec:** `Docs/superpowers/specs/2026-12-23-raffica-sheets-design.md`, section 6 ("Editing", "Opening and saving", "CSV and the import") and row 5.3 of section 7. Decisions "Raffica Sheets: model and XLSX layer (M5.1)" and "Raffica Sheets: the formula engine library (M5.3a)".

## Global Constraints

- `Raffica.Sheets.Editing` references `Raffica.Sheets.Model` and `Raffica.Sheets.Engine` only; no package, no Avalonia type; `IsAotCompatible`; no `IL[23][0-9]{3}` in a publish log; no network or process type. `ProjectGuardTests` pins it.
- **Excel is the rule:** probe before writing a rule; a difference is recorded in `Docs/sheets-excel-check.md`. Never force-close Excel; a script runs only when no `EXCEL` process exists.
- **Never a wrong value** shown or saved as current. An operation that cannot do all of its work correctly refuses with a reason and changes nothing.
- A refused operation leaves `Workbook.Revision`, the history and the calculator as they were.
- History: at most 1,000 steps and 16 MiB. Clipboard fragment: at most 8 MiB, 200,000 cells, read as untrusted data.
- A conversion of typed or pasted text happens only when the value prints back exactly in the cell's format.
- Limits: 1,048,576 rows, 16,384 columns, 32,767 characters a text, 8,192 characters a formula.
- One thread at a time uses a workbook, its `Calculator` and its editor.
- No exception message, log line or tool output holds cell text, formula text or a sheet name of a user file.
- Code, comments and docs in English. No suppressed warnings, no loosened test or limit. LF line endings.
- Build `dotnet build Raffica.slnx -c Release`; format `dotnet format Raffica.slnx --verify-no-changes`; one class with `dotnet test tests/Raffica.Sheets.Tests -c Release --filter-class "*Name"` and check the count.

**Out of scope:** anything in the app, background scheduling, recovery, the system clipboard (5.3c); HTML paste (5.6); paste special beyond values, formulas, formats and transposed; sort and filter commands (5.4); adding, renaming, deleting or reordering sheets (in no milestone; open for the owner); iterative calculation.

**Calls of this plan** (record in `Docs/DECISIONS.md`, Task 11):
1. Undo stores the replaced blocks and lists, not inverse operations. Shared strings and styles stay after an undo.
2. An edit that does not fit the history is refused with `DoesNotFitHistory`; run again with `AllowUnrecorded`, it runs and clears the history.
3. An operation that rewrites references needs every sheet loaded and no lost formula (`Worksheet.HasLostFormulas`), else it refuses.
4. Insert and delete move what the model or the writer can move (below). They refuse where the sheet holds something with positions that cannot be moved: a pivot table on the sheet or using it as source, `x14` rules, validations or sparklines in `extLst`, a data table formula.
5. Chart series formulas (`c:f`) that point at moved cells are rewritten now, not in 5.7, so that a saved chart never shows other cells.
6. Pasted plain text that starts with `=` is a formula, as in Excel; text starting with `+`, `-` or `@` that is no number stays text. (A CSV file still never gives a formula.)
7. The fill handle continues numbers, dates, weekday and month names (English and German) and a text ending in a number; anything else is copied.

## Review Focus

1. **Insert rows in a file with notes, a picture, a chart and a filter:** all of them stay with their cells after saving and opening in Excel. Task 9.
2. **Delete the row a formula reads:** the formula shows `#REF!` as in Excel, and undo restores the text and the value. Tasks 4, 5.
3. **Undo after a change that moved flagged cells** (stale, cycle, spill): no cell is shown as current that is not. Task 5.
4. **Clear or delete a whole column of a large sheet:** bounded time, and the history either holds it or says it cannot. Tasks 2, 5.
5. **A hostile or cut-off clipboard fragment:** refused, pasted as text if text is there, never a crash or a huge allocation. Task 7.

## File Structure

```
src/Raffica.Sheets.Editing/
    WorkbookEditor.cs (+ .Cells.cs, .Structure.cs, .Fill.cs, .Clipboard.cs)
    EditResult.cs, EditRefusal.cs, History/EditHistory.cs, History/EditStep.cs
    Entry/EntryParser.cs, Fill/SeriesFill.cs, Clipboard/{CellFragment,TabText}.cs
src/Raffica.Sheets.Engine/Formulas/   ReferenceRewrite.cs, Shift.cs
src/Raffica.Sheets.Engine/Calculation/ Calculator.Room.cs, Calculator.Moved.cs
src/Raffica.Sheets.Model/             Cells/CellStore.cs, Worksheet.State.cs (capture and restore, internal)
src/Raffica.Sheets.Xlsx/              NewWorkbook.cs, Writing/{SavePlan,NotesPatch,DrawingPatch,ChartPatch,SheetPatch}.cs
tests/Raffica.Sheets.Tests/           Editing/*, Engine/ReferenceRewriteTests.cs, Xlsx/{NewWorkbookTests,ShiftedSaveTests}.cs
tools/                                excel-edit-probe.ps1
bench/sheets-corpus/                  EditCommand.cs (new operations)
```

---

### Task 1: Carried engine work

**Files:** Modify `Calculation/Calculator.Room.cs`, `Calculator.Spills.cs`; `tests/.../Engine/FilledCellsTests.cs`, `CorpusCalculationTests.cs`, `Engine/Support/CalculationOracle`.

The three limits of "Raffica Sheets: the formula engine library (M5.3a)": the used cells are kept per change instead of recounted (`SetRange` adjusts `_used`), `WaitAgain` drops the count, and a round in which an asked array took less than was held asks the others again. The oracle gets the two planted faults it misses: its edits also type spilling formulas.

- [ ] Tests, each red first: `APausedArrayNearTheBoundIsFinishedByTheNextRun` (100,000 cells, bound 101,000, one pause, `Run`: no `Stale`); `AnArrayThatFitsAfterAnotherShrankIsAskedInTheSameRun`; `ManyResizingSpillsInAWideWorkbookCountTheCellsOnce` (counted by an internal counter, not by time); `TheOracleTypesSpills` (at least one spill edit per corpus file with formulas).
- [ ] Implement; class runs green; delete the three bullets from the decision's known limits.
- [ ] Commit `fix(sheets): keep the count of filled cells and ask crowded arrays again`.

### Task 2: The editor, the history and plain cell edits

**Files:** Create the project, `WorkbookEditor.cs`, `.Cells.cs`, `History/*`, `EditResult.cs`, `EditRefusal.cs`; `Model/Worksheet.State.cs`; tests `Editing/{EditorTests,HistoryTests}.cs`; `Raffica.slnx`, `tools/licenses.cs`, `ProjectGuardTests.cs`.

**Interfaces (Produces):**
```csharp
public sealed class WorkbookEditor(Workbook workbook, Calculator calculator, EditOptions options)
{
    public EditOutcome SetValues(int sheet, CellRef at, CellValue[,] values);
    public EditOutcome SetFormula(int sheet, CellRef at, string text);       // the file form, without "="
    public EditOutcome Clear(int sheet, CellRange range, ClearWhat what);    // Contents, Formats, All
    public EditOutcome SetStyle(int sheet, CellRange range, int style);
    public EditOutcome Undo();  public EditOutcome Redo();
    public bool CanUndo { get; }  public bool CanRedo { get; }
}
public sealed record EditOptions(int MaxSteps = 1000, long MaxBytes = 16L << 20, bool AllowUnrecorded = false);
public readonly record struct EditOutcome(EditRefusal Refusal, IReadOnlyList<(int Sheet, CellRange Range)> Changed);
public enum EditRefusal { None, PartOfArray, SheetNotLoaded, LostFormulas, DoesNotFitHistory, WouldPushCellsOff, SplitsMerge, SplitsTable, TableHeader, CannotMove, TooLarge, Nothing }
```
The editor calls `CellsChanged` or `Reset` itself; the caller only calls `Run`. `Worksheet.State.cs` gives `internal SheetState Capture(CellRange range)` and `Restore(SheetState)`: the block references of the columns touched (copy-on-write through `CellStore.Snapshot`), row and column infos, extras, and the tracked lists that changed.

- [ ] Tests: `UndoGivesTheWorkbookBack` (`WorkbookComparer`, over SetValues, SetFormula, Clear, SetStyle); `ARefusedEditChangesNothing`; `ClearingAWholeColumnOfAMillionRowsIsOneStep`; `AnEditThatDoesNotFitIsRefusedThenRunsUnrecordedAndEmptiesTheHistory`; `OldStepsFallOutAt1000`; `TheCalculatorSeesUndoAndRedo` (values after `Run` equal a full calculation).
- [ ] Implement; commit `feat(sheets): add the editing library with undo for cell edits`.

### Task 3: What typed text becomes

**Files:** Create `Entry/EntryParser.cs`; `testdata/sheets-entry/` (`inputs.tsv`, `excel.tsv`), probe in `tools/excel-edit-probe.ps1 -Entry`; tests `Editing/EntryTests.cs`.

**Interfaces:** `public static Entry EntryParser.Parse(string typed, CultureInfo culture, NumberFormat current, bool date1904)`; `public sealed record Entry(CellValue Value, string? Formula, string? NumberFormatCode, bool KeptAsText)`; `WorkbookEditor.Enter(int sheet, CellRef at, string typed, CultureInfo culture)`.

Rules from the spec: `=` starts a formula (read through `FormulaText.Read`, which now refuses a lone surrogate); a leading apostrophe means text; a leading zero, more than 15 digits, or anything that would print back otherwise stays text with `KeptAsText`; percentages, currency and dates set a number format only on a General cell.

- [ ] Probe Excel with `inputs.tsv` (numbers, percent, currency, dates, times, fractions, `0443`, `1-2`, `3.4.10`, `1E5`, `TRUE`, `WAHR`, `=1+`, `+A1`) under the PC's German locale; en-US forms are inferred and marked so.
- [ ] Tests: `EveryProbedEntryIsExcelsOrKeptAsText` (no row may give another number or date than Excel); `AFormulaThatDoesNotParseIsRefused`.
- [ ] Implement; commit `feat(sheets): read typed entries without changing what was typed`.

### Task 4: One pass that rewrites references

**Files:** Create `Engine/Formulas/{Shift,ReferenceRewrite}.cs`; probe `tools/excel-edit-probe.ps1 -References`, `testdata/sheets-shifts/`; tests `Engine/ReferenceRewriteTests.cs`.

**Interfaces:**
```csharp
public enum ShiftKind { InsertRows, DeleteRows, InsertColumns, DeleteColumns, InsertCellsDown, InsertCellsRight, DeleteCellsUp, DeleteCellsLeft, Move }
public readonly record struct Shift(int Sheet, ShiftKind Kind, CellRange Area, int ToSheet = -1, CellRef To = default);
public static bool ReferenceRewrite.TryRewrite(string formula, int formulaSheet, Shift shift, Workbook workbook, out string result);   // false: cannot be read, the caller refuses
```
Covers relative, absolute and mixed references, ranges with each end moved on its own, whole rows and columns, sheet-qualified and quoted names, 3-D and external references (unchanged), names, `#REF!` where Excel writes it. Everything else in the text stays byte for byte.

- [ ] Probe Excel for each kind against a fixed set of formulas; commit its answers as `excel.tsv`.
- [ ] Tests: `EveryProbedRewriteIsExcels`; `ATextThatIsNotAReferenceIsUntouched`; `InsertThenDeleteGivesTheTextBack` (random shifts, seeded).
- [ ] Implement; commit `feat(sheets): rewrite references for inserted, deleted and moved cells`.

### Task 5: Insert, delete, hide

**Files:** Create `WorkbookEditor.Structure.cs`, `Calculation/Calculator.Moved.cs`; tests `Editing/{StructureTests,MovedStateTests}.cs`.

**Interfaces:** `EditOutcome Insert(int sheet, CellRange area, ShiftKind kind)`, `Delete(...)`, `SetHidden(int sheet, int first, int count, bool rows, bool hidden)`; `public void Calculator.Moved(Shift shift)` (remaps the stale, cycle and waiting cells, then `Reset`).

One shift moves: cells, styles, extras, formulas everywhere, defined names, merges, conditional-format and validation ranges and formulas, hyperlinks, table ranges and columns, `autoFilter` and `sortState`, row and column breaks, `ignoredErrors`, `protectedRanges`, the frozen pane and active cell. Calls 3 and 4 decide the refusals. Inserted rows take the format of the row above, as Excel does (probe).

- [ ] Tests: `InsertThenDeleteGivesTheOriginalWorkbook` (every corpus file, rows, columns and cells); `DeletingWhatAFormulaReadsGivesRefAndUndoRestoresIt`; `EveryRefusalLeavesTheWorkbookAsItWas` (one case per `EditRefusal` value that applies); `AStaleCellStaysStaleWhereItMovedTo`.
- [ ] Implement; commit `feat(sheets): insert, delete and hide rows, columns and cells`.

### Task 6: Fill, copy and move

**Files:** Create `WorkbookEditor.Fill.cs`, `Fill/SeriesFill.cs`; make `FormulaShift.Shift` visible to Editing; tests `Editing/{FillTests,MoveTests}.cs`.

**Interfaces:** `EditOutcome FillDown(int sheet, CellRange range)`, `FillRight(...)`, `Fill(int sheet, CellRange source, CellRange target)`, `Copy(CellAddress from, CellRange source, CellAddress to, PasteWhat what)`, `Move(int sheet, CellRange source, int toSheet, CellRef to)`; `enum PasteWhat { All, Values, Formulas, Formats, Transposed }`.

Move rewrites with `ShiftKind.Move`; copy shifts relative references. A copy whose target is a whole multiple of the source repeats it.

- [ ] Probe the series rules of call 7 (`-Series`) before writing `SeriesFill`.
- [ ] Tests: `FillDownShiftsRelativeReferences`; `EveryProbedSeriesIsExcels`; `MovingCellsFollowsTheirReferences`; `OverlappingCopyReadsTheOldValues`; `UndoGivesTheWorkbookBack` for each.
- [ ] Implement; commit `feat(sheets): fill, copy and move ranges`.

### Task 7: Clipboard formats

**Files:** Create `Clipboard/{CellFragment,TabText}.cs`, `WorkbookEditor.Clipboard.cs`; tests `Editing/ClipboardTests.cs`.

**Interfaces:** `string TabText.Write(Workbook, int sheet, CellRange range, CultureInfo culture)` (displayed text, quoted as Excel quotes); `string[][] TabText.Read(string text)`; `byte[] CellFragment.Write(Workbook, int sheet, CellRange range)`; `bool CellFragment.TryRead(ReadOnlySpan<byte> data, out CellFragment fragment)`; `EditOutcome Paste(int sheet, CellRef at, CellFragment fragment, PasteWhat what)`; `EditOutcome PasteText(int sheet, CellRef at, string text, CultureInfo culture)`.

The fragment is a versioned format of its own with a source id: values, formulas, number formats and styles, merges, validation. Within one workbook styles keep their ids; into another they are added.

- [ ] Tests: `TextRoundTripsTabsQuotesAndLineBreaks`; `AFragmentPastesIntoAnotherWorkbookWithItsFormats`; `ACutOffOrOversizedFragmentIsRefused` (every prefix length of a small fragment, and a header claiming 2^31 cells, allocate under 16 MiB); `PastedTextFollowsTheEntryRule`.
- [ ] Implement; commit `feat(sheets): copy and paste cells as text and as Sheets' own format`.

### Task 8: Save a new workbook and a CSV as XLSX

**Files:** Create `Xlsx/NewWorkbook.cs`; modify `Writing/SavePlan.cs`, `XlsxFile.cs`, `Raffica.Sheets.Csv/SheetFiller.cs` only if a type needs a number format; tests `Xlsx/NewWorkbookTests.cs`, `Model/WorkbookComparerTests.cs`.

**Interfaces:** `public static XlsxFile XlsxFile.New(string sheetName)`; `public static XlsxFile XlsxFile.From(Workbook workbook)` (a CSV's); both save through `SaveAsync`, which now can create the package and a first styles part. The new workbook has the styles of a blank workbook, A4 or Letter by region (`bool letter` on `New`), and the compatibility version Excel writes today (probe, record).

- [ ] Before any writer change: a comparer test `ASheetLoadedInNeitherWorkbookIsNotTakenForEqual`, and the fix.
- [ ] Tests: `ANewWorkbookSavesAndReadsBackTheSame`; `ACsvSavedAsXlsxKeepsEveryValueAndType` (the typed columns of `CsvFixture`, dates show the written text); `ATruncatedWorkbookIsStillRefused`; `AStyleAddedToAFileWithoutStylesIsSaved`.
- [ ] Open the outputs with `tools/excel-open-check.ps1`; record.
- [ ] Commit `feat(sheets): save a new workbook and a CSV as XLSX`.

### Task 9: Save moved cells

**Files:** Create `Writing/{NotesPatch,DrawingPatch,ChartPatch,SheetPatch}.cs`; modify `SavePlan.cs`, `TablePatch.cs`, `SaveGuard.cs`, `bench/sheets-corpus/EditCommand.cs`; tests `Xlsx/ShiftedSaveTests.cs`.

**Interfaces:** Consumes `Shift`. The editor records on the workbook `internal IReadOnlyList<Shift> Shifts` since the last save (undo removes them); the writer replays them on the parts the model does not hold: comments and their VML anchors, threaded comments, drawing anchors, chart `c:f`, and the positions inside the sheet's kept elements that Task 5 does not hold in the model. A renamed table header rewrites the table part and the structured references to it (formulas with structured references are refused by the engine; their text must still be right).

- [ ] Add corpus files with notes, a picture, a chart and a filter (generated, per the corpus rules).
- [ ] Tests: `NotesPicturesAndChartsMoveWithTheirRows`; `AnUnchangedPartStaysByteIdentical`; `RenamingAHeaderRenamesTheTableColumn`; `SaveAfterUndoOfAShiftIsTheUnshiftedFile`.
- [ ] `sheets-corpus edit --insert-rows|--delete-rows ...`, then `excel-open-check.ps1` on every output; record.
- [ ] Commit `feat(sheets): keep notes, pictures and charts with their cells in a save`.

### Task 10: Oracles and Excel's answers

**Files:** Tests `Editing/EditOracleTests.cs`, `Support/EditSteps.cs`; `tools/excel-edit-probe.ps1 -Compare`.

- [ ] `SeededOperationsUndoToTheOriginalAndRedoToTheEdited` over every corpus file (each operation kind runs at least once, counted and asserted); after each step incremental equals full (`CalculationOracle`).
- [ ] Script: the same operations on generated workbooks by Excel and by Sheets; compare values, formula texts and merges; 0 unexplained differences. Record in `Docs/sheets-excel-check.md`, "Editing (5.3b)".
- [ ] Commit `test(sheets): check edits against undo, a full calculation and Excel`.

### Task 11: Documents and checks

- [ ] Decision "Raffica Sheets: the editing library (M5.3b)" (calls, refusals, known limits), a CLAUDE.md section "Sheets editing (M5.3b)", roadmap ticks with evidence.
- [ ] `dotnet build`, the full test run, `dotnet format --verify-no-changes`, `dotnet run tools/roadmap.cs -- check`, corpus `check` and `run`; push, PR to `dev`, merge when CI is green.
