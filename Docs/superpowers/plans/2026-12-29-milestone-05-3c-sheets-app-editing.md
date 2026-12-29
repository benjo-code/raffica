# Sheets: Editing in the App (Milestone 5.3c, id 5.3.3) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A workbook can be edited, calculated and saved in Raffica Sheets, with undo and recovery.

**Architecture:** The worker of `WorkbookSession` keeps owning the workbook and now also its `WorkbookEditor` and `Calculator`. An edit is a job of that worker; it publishes a new `SheetScene`, and the cells in view are calculated first. The UI thread never waits: what was typed shows as a pending entry until the scene with it arrives. The user's save is a job too, so edits queue behind it. A recovery copy is written from a frozen workbook on another thread, so it holds nothing up. The recovery store, its scheduler and the save cards move from Write to `Raffica.Hosting`.

**Tech Stack:** .NET 10, Native AOT, Avalonia 12, SkiaSharp, xunit.v3 (headless), PowerShell with Excel COM.

**Spec:** `Docs/superpowers/specs/2026-12-23-raffica-sheets-design.md`, sections 5, 6 and row 5.3 of section 7. Decisions "Raffica Sheets: the editing library (M5.3b)", "... the formula engine library (M5.3a)", "... the app (M5.2b)", "Raffica Write: new documents and recovery (M4.3c)".

## Global Constraints

- **An edit with few dependents: at most 16 ms of processor time in the app** (Linux laptop on mains), also as the first edit after opening. A key never waits for a recalculation or a save.
- **Never a wrong value shown or saved as current.** An unfinished or impossible result is marked in the cell and in the status bar.
- The model belongs to the worker. The UI thread asks through the session, never a `Workbook`, `Worksheet`, editor or calculator. `Changed` is raised under the gate: a handler posts and returns.
- Every change of a workbook goes through its one `WorkbookEditor`. `Calculator.Failures` and `WorkbookEditor.Failures` are 0 in every test and tool that edits.
- Nothing of editing, clipboard, saving or recovery exists before first use, and the start budgets of `s_sheetsBudgets` hold.
- Excel's single keys, Cmd for Ctrl on macOS, checked against `ReservedShortcuts`. AltGr types text. No Excel Alt sequences.
- Each command: ribbon button, own Lucide icon, English and German ("Sie") strings, a reason for each disabled state, a `SheetsMacMenu` line. Each card: `CardFooter`, listed in `CardFooterTests`. Each control: an automation name.
- No exception message, log line or tool output holds cell text, formula text or a sheet name of a user file. Clipboard bytes are untrusted.
- Recovery: a copy every 30 s while dirty and on deactivation; Restore, Discard, Later; never over the user's file; never for a text file that was not changed.
- Excel is the rule: probe before writing one, record in `Docs/sheets-excel-check.md`. Scripts run only when no Excel is open, and never close the user's.
- No suppressed warnings, no loosened test or limit, LF line endings, no `IL[23][0-9]{3}` in a publish log.
- Build `dotnet build Raffica.slnx -c Release`; format `dotnet format Raffica.slnx --verify-no-changes`; one class `dotnet test tests/<project> -c Release --filter-class "*Name"` (check the count).

**Out of scope:** adding, renaming, deleting, reordering sheets (5.3.4); sort, filter, making rules or validations, find, Save as CSV, cell inspector (5.4); compatibility pane, name manager, more functions, coloured references and function completion while typing (5.5); cell formatting, column widths, HTML from Excel (5.6); crash guard, fuzzer, IME gate (5.9); German function names; iterative calculation.

**Calls of this plan** (for review; recorded in Task 14):
1. **The user's save runs on the worker, edits queue behind it** (as the spec says). A save of `formulas-1m.xlsx` after one changed cell takes 26 to 28 s (laptop, Windows PC); entries typed meanwhile show as typed and are applied afterwards.
2. **A recovery copy does not use that way.** With such a save every 30 s nobody could work. It is written from a frozen workbook (copy-on-write) with fast compression and a lighter check, and the next one starts no sooner than ten times the duration of the last.
3. **A save finishes the calculation first, for at most 5 s,** then writes `Current` or `NotCurrent`. In manual mode too, unless the file says `calcOnSave="0"`.
4. **Save as makes the new file the open one.** The type stays: `.xlsm` is offered only for a file that is one, else `.xlsx`.
5. **Save on an edited text file is Save as XLSX** with its name suggested. The text file is never written. After the first edit separator, decimal mark and column types are off, with the reason.
6. **A truncated workbook cannot be edited** (reason: it cannot be saved), so no work is lost.
7. **A cell waits visibly:** after 200 ms its old value turns to the quiet text colour. A stale value or a circle gets a corner mark. A formula whose stored value is still right gets none.
8. **References by pointing:** while a formula is typed, a click or drag on cells (also of another sheet) puts the reference in. The spec does not name it; a formula bar without it is hard to use.
9. **No key for inserting and deleting cells:** Excel's Ctrl and plus is zoom in Sheets since 5.2b.
10. **Cut moves at the paste,** as in Excel. Pasted into another workbook or program it is a copy and the source stays.
11. **An intermediate pull request after Task 6** brings the edit path to `dev`, because `measure.yml` measures only `main` and `dev`. The laptop's answer on the 16 ms then comes before the rest is built on it (on the Windows PC the engine alone takes up to 12.8 ms).

## Review Focus

1. **Typing on during a long save, then the save fails:** every entry is applied in order, nothing is lost, the document stays dirty. Tasks 3 and 10.
2. **An edit while the file is still read:** it shows at once and is applied when its sheet is loaded; if the sheet turns out damaged, the user is told and the typed text stays in the edit box. Tasks 3 and 5.
3. **Undo back to the saved state, or past it:** the dirty dot goes, or comes back, and closing asks accordingly. Task 10.
4. **Copy, change the cells, then paste:** what was copied is pasted, not what stands there now. Task 8.
5. **A German keyboard and region:** `1,5` is a number, Ctrl+`;` gives the date, AltGr characters reach the box, `=SUM(1,2)` is a formula. Tasks 5 and 7.

## File Structure

```
src/Raffica.Hosting/Recovery/     AutosaveScheduler, IRecoveryClock, IRecoverySubject, RecoveryCoordinator, RecoveryEntry, RecoveryFlow, RecoveryLiveness, RecoverySnapshot, RecoveryStore
src/Raffica.Hosting/Saving/       CloseGuard, UntitledNames, SavePick
src/Raffica.Hosting/Cards/        RecoveryCard, UnsavedChangesCard, ChangedOriginalCard, SaveErrorCard (strings in the shell)
src/Raffica.Sheets.Model/         Workbook.Freeze.cs, Formulas/{FormulaTable,FormulaSnapshot}.cs
src/Raffica.Sheets.Xlsx/          XlsxFile.Save.cs (binding), XlsxFile.Copy.cs
src/Raffica.Sheets.Grid/Rules/    FormulaRules.cs, RuleAnswers.cs
src/Raffica.Sheets/Reading/       WorkbookSession.{Edits,Calculation,Saving,View}.cs, EditReply.cs, CalcStatus.cs, ViewFacts.cs
src/Raffica.Sheets/Editing/       CellEdit, EntryKeys, ReferencePointer, PendingEntries, EditCommands, RefusalText, CellClipboard, SheetsClipboard
src/Raffica.Sheets/Grid/          GridView.{Edit,Handles,Ime}.cs, CellBox.cs
src/Raffica.Sheets/Documents/     SheetsSaveFlow.cs, SheetsTab.Dirty.cs
src/Raffica.Sheets/               SheetsWindow.{Edit,Save,Recovery,Calculate}.cs, Measurement.Edit.cs
tests/Raffica.Sheets.RecoveryHarness/
```

---

### Task 1: Move recovery and the save cards into Hosting

**Files:** Move `src/Raffica.Write/Recovery/*` (without `WriteTabRecoverySubject`), `Dialogs/{RecoveryCard,UnsavedChangesCard,ChangedOriginalCard,SaveErrorCard}.cs`, `Documents/{CloseGuard,UntitledNames}.cs` to `src/Raffica.Hosting`; their strings to `ShellStrings`; modify their users in Write and `AppFiles.cs`; the store, scheduler, liveness and sweep tests to `tests/Raffica.Hosting.Tests/Recovery`.

**Interfaces (Produces):**
```csharp
internal interface IRecoverySubject
{
    string Id { get; }  string Title { get; }  string? OriginalPath { get; }
    bool IsDirty { get; }  long Revision { get; }
    object File { get; }                                     // one writer per file: the key of the in-flight mark
    SnapshotSkip? CannotSnapshotNow { get; }
    Task<SnapshotWrite> WriteAsync(string path, CancellationToken token);
}
internal readonly record struct SnapshotWrite(long Revision, TimeSpan Held, SnapshotSkip? Skipped = null);
internal sealed class RecoveryStore(string folder, string extension);                 // ".docx", ".xlsx"
internal interface IRecoveryUi<TTab> where TTab : class;  internal sealed class RecoveryFlow<TTab>;
internal interface IClosableDocument { bool IsDirty { get; }  long Revision { get; } }
internal sealed class CloseGuard<TTab> where TTab : class, IClosableDocument;
public sealed record AppFiles(..., string RecoveryFolder, string RecoveryExtension);   // Write "recovery", Sheets "sheets-recovery"
```
Write keeps the lease, the check inside it and `DocxFile.SaveSnapshotAsync` behind `WriteTabRecoverySubject.WriteAsync`. Its folder, file names and sidecar format do not change: a copy of 0.3.0 must still be offered.

- [ ] Before moving, add `ACopyOfAnEarlierVersionIsOffered` (a sidecar text and DOCX as 0.3.0 writes them, committed as test data) to `RecoveryStoreTests`; green on the old code.
- [ ] Add tests, red: `TwoStoresInOneConfigFolderNeverSeeEachOthersCopies` (list, delete and sweep with both extensions and folders), `HostingReferencesOnlyCoreAndShell` still holds after the move.
- [ ] Move. Every existing assertion stays as it is; only namespaces, constructors and the `CardFooterTests`/`CloseGuardTests` lists change.
- [ ] Run `Raffica.Write.App.Tests`, `Raffica.Write.Tests` and `Raffica.Hosting.Tests` whole: 0 failed, and no fewer tests than before the move (note both counts).
- [ ] Measure Write's start before and after (`measure.cs --target write`, cold and warm, 3 rounds in turn). Commit `refactor: move the recovery store and the save cards into Hosting`.

### Task 2: What a save and a copy need from the libraries

**Files:** Modify `XlsxFile.Save.cs`, `SavePlan.cs`, `SaveGuard.cs`, `PackageWriter.cs`; create `XlsxFile.Copy.cs`, `Model/Workbook.Freeze.cs`, `Formulas/FormulaSnapshot.cs`; `WorkbookEditor.cs` (state number); tests `Xlsx/{RebindTests,CopyTests}.cs`, `Model/FreezeTests.cs`, `Editing/HistoryTests.cs`.

**Interfaces (Produces):**
```csharp
public enum SaveBinding { WhenOpened, Target }             // Target: whatever is written becomes the opened file (Save as)
public sealed record XlsxSaveOptions(..., SaveBinding Binding = SaveBinding.WhenOpened);
internal FrozenWorkbook XlsxFile.Freeze();                 // on the thread of the workbook, cheap
internal static Task<long> XlsxFile.WriteCopyAsync(FrozenWorkbook frozen, string path, CancellationToken token);   // any thread, meanwhile the workbook may change
internal Workbook Workbook.Freeze();                       // shares cell blocks and formula chunks, copies the lists
public FormulaSnapshot FormulaTable.Snapshot();            // a chunk that a snapshot holds is copied by the first write to it
public string? FormulaSnapshot.TextAt(int id, CellRef at);
public long WorkbookEditor.State { get; }                  // another number after each edit, the former one after its undo
```
A copy binds nothing, marks nothing clean, touches no stamp, uses its own `MovingParts`, compresses with `Fastest`, and is checked for entries and well-formed parts but not read back as a workbook. `InternalsVisibleTo` for `RafficaSheets` where needed.

- [ ] Tests, red first: `SaveAsMakesTheNewFileTheOpenedOne` (a later `SaveAsync` to it asks for no overwrite, one to the first path does); `SaveAsKeepsPartsOfSheetsThatWereNotRead`; `ACopyOfANewWorkbookIsNotItsFile`; `ACopyWrittenWhileCellsChangeHoldsTheFrozenState` (edits, an insert and an undo run during the copy; the result equals the workbook at `Freeze` by `WorkbookComparer`, over the corpus); `ACancelledCopyLeavesTheOldOne`; `TheStateNumberReturnsWithUndo` and is new after `AllowUnrecorded`; `ASnapshotOfFormulasSurvivesUndoAndNewIds`.
- [ ] Record on `formulas-1m.xlsx` (JIT, single run): time of `Freeze`, of the copy, and the longest `Enter` meanwhile. `Freeze` above 10 ms is a finding to fix here.
- [ ] Commit `feat(sheets): save under another name and write copies from a frozen workbook`.

### Task 3: The session edits, calculates and publishes

**Files:** Create `Reading/WorkbookSession.{Edits,Calculation,View}.cs`, `EditReply.cs`, `CalcStatus.cs`, `ViewFacts.cs`; modify `WorkbookSession.cs`, `SheetScene.cs`, `Grid/Layout/GridSheet.cs`, `Grid/Rules/ConditionalRules.cs`, `Raffica.Sheets.csproj` and `SheetsProjectTests` (reference `Raffica.Sheets.Editing`); tests `Reading/{SessionEditTests,SessionCalculationTests}.cs`, `Grid/GridSheetTests.cs`.

**Interfaces (Produces):**
```csharp
Task<EditReply> EditAsync(int sheet, Func<WorkbookEditor, EditOutcome> edit, EditNeeds needs = EditNeeds.Sheet);   // Sheet, AllSheets
internal sealed record EditReply(EditOutcome Outcome, int Sheet, long State, NotSupported Reason);                    // why a typed formula has no result
internal sealed record EditStatus(long State, bool CanUndo, bool CanRedo, bool HasReadAll, CalcStatus Calculation);
internal sealed record CalcStatus(CalcPhase Phase, int NotCurrent, bool IsManual);                                 // Idle, Calculating, WaitsForUser
EditStatus Status { get; }                                  // immutable, any thread
void ShowView(int sheet, CellRange view);                   // what is on screen; the grid says it
Task CalculateNowAsync();                                   // F9
Task SetManualAsync(bool isManual);
static Task<WorkbookSession> NewAsync(string sheetName, bool letter, CultureInfo culture, DateOnly today);
SheetScene(..., FormulaSnapshot Formulas, ViewFacts Facts, long State);
internal sealed record ViewFacts(CellRange Area, IReadOnlyDictionary<CellRef, CellMark> Marks);                    // Waiting, Stale, Circular; the view and one page around it
```
Worker order: jobs; `Prepare`; the waiting cells of the view; the rest of the read; the rest of the calculation. `pause` is "a job waits". A sheet that is loaded later is told with `Reset`. After an edit the worker calculates for at most 8 ms, publishes, and goes on, publishing at most every 100 ms. The editor and calculator are made after the first frame, never for a viewer that is closed before.

`GridSheet.Capture` takes the capture before it and reuses the rows, columns, merges and geometry whose lists did not change. `ConditionalRules` takes the rules before it: those about ranges that no changed cell touches keep their statistics; the others keep them until the new ones are prepared behind the publish, and the calculation counts as running that long.

- [ ] Tests, red first: `AnEditIsPublishedWithItsState`; `TheCellsInViewAreCalculatedFirst` (a seam that stops after the first publish: the view is current, a cell far below waits); `AnEditDuringACalculationEndsAsAFullCalculation` (seeded edits over the corpus, compared with `MarkAll` and `Run`); `AnEditBeforeTheSheetIsReadIsMadeWhenItIs`; `AnEditOfADamagedSheetFailsAndTheNextJobRuns`; `OpeningCalculatesNothing` (a volatile formula keeps its value, `State` is unchanged); `AFormulaWithoutAValueIsCalculatedWhenShown`; `ManualModeWaitsForF9`; `ACaptureAfterOneCellReusesTheRows` (same instances); `AnEditOutsideTheRangesOfARuleKeepsItsStatistics`; `ATruncatedWorkbookRefusesEdits`.
- [ ] Commit `feat(sheets): edit and calculate on the worker of a workbook`.

### Task 4: Work carried from 5.3b

**Files:** Modify `Model/Formulas/FormulaTable.cs`, `Editing/{EditRefusal,EditResult,WorkbookEditor*,ExtensionRules}.cs`, `Editing/Structure/ShiftPlan.cs`, `Xlsx/{FixedParts,XlsxFile}.cs`, `Xlsx/Writing/MovingParts.cs`; tests `Model/FormulaTableTests.cs`, `Editing/{StructureTests,EntryTests}.cs`; corpus file `generated-excel-mac-view`.

**Interfaces (Produces):**
```csharp
public MoveObstacle EditOutcome.Obstacle { get; }           // None, PivotTable, NewerRules, Controls, Picture, Chart, Notes, Formula, Name, Rule, Table, Other
EditRefusal.FileNotReadable                                 // an I/O failure is no longer CannotMove
public EditOutcome WorkbookEditor.EnterNumber(int sheet, CellRef at, string typed, CultureInfo culture);   // "convert" after KeptAsText; Nothing when it is no number
internal long FormulaTable.Release(Func<int, bool> isInUse);   // frees whole chunks nobody refers to; ids of others never change
```
- [ ] Tests, red first: `AFileOfExcelForMacTakesRows` (an `extLst` with only `mx:PLV`, which has no places, no longer refuses; every other `ext` still does); `EveryRefusedShiftNamesItsObstacle` (no corpus file and no case of `StructureTests` gives `Other`); `AnUnreadableFileIsNoObstacle`; `ConvertGivesTheNumberThatWasTyped` (`1,50` in de-DE is 1.5, `0443` is 443, `3.4.10` is `Nothing`); `TenRowInsertsKeepTheHeap` (`formulas-50k.xlsx`: at most 200 MiB above the heap after the first insert, today about 83 MiB more each time); undo and redo stay right (`EditOracleTests`).
- [ ] The editor calls `Release` when a dropped step or a shift left more than 100,000 ids unused.
- [ ] Commit `fix(sheets): free the formulas of old shifts and say what stands in the way of a move`.

### Task 5: Typing into cells

**Files:** Create `Editing/{CellEdit,EntryKeys,ReferencePointer,PendingEntries}.cs`, `Grid/{GridView.Edit,GridView.Ime,CellBox}.cs`, `SheetsWindow.Edit.cs`; modify `Bars/FormulaBar.cs`, `Bars/CellContent.cs`, `Grid/GridView.{Keys,Pointer,Draw}.cs`, `CellAnnouncer.cs`; tests `Editing/{CellEditTests,EntryKeysTests,ReferencePointerTests,TypingTests}.cs`, `Bars/FormulaBarTests.cs`.

**Interfaces (Produces):**
```csharp
internal enum EntryMode { Enter, Edit, Point }              // typed over; F2 or a click into the text; a reference is being chosen
internal sealed class CellEdit                              // one text for the box in the cell and the formula bar
{
    int Sheet { get; }  CellRef Cell { get; }  string Text { get; set; }  int Caret { get; set; }  EntryMode Mode { get; }
    event Action? Changed;
}
internal static class EntryKeys { static EntryAction For(Key key, KeyModifiers modifiers, string? symbol, EntryMode mode, bool macOs); }
internal static string ReferencePointer.Cycle(string formula, ref int caret);   // F4: A1, $A$1, A$1, $A1
internal static string ReferencePointer.Put(string formula, ref int caret, string reference);
SheetsWindow: Task<bool> CommitEntryAsync(EntryEnd end);    // Down, Up, Right, Left, Stay, Fill; false: refused, the box stays open
```
- **Opening:** a typed character replaces the content, F2 or a double click edits it (from `SheetScene.Formulas`, so no question to the worker; `FormulaAsync` goes). A real `TextBox`, made on first use, grows to the right and down.
- **Ending:** Enter, Tab and Shift as in Excel (Enter after Tabs returns to the first column), Esc cancels, arrows end only in `Enter` mode, Alt+Enter is a line break, Ctrl+Enter fills the selection, a click on another cell or sheet ends it unless a reference is wanted. A refusal keeps box and text and says why.
- **At once:** `PendingEntries` draws the typed text over the cell until the scene with the reply's `State` is shown. Entries go to the worker in order.
- **Afterwards:** `KeptAsText` shows a small note with "Convert" (`EnterNumber`), which goes with the next key. A typed function that Sheets lacks shows `#NAME?` and says "This function is not in Sheets yet" (`EditReply.Reason`). An unchanged formula is not entered again. The grid's input method client only says where the cell is; a composition ends in a typed character.

- [ ] Tests, red first: `EveryKeyEndsAnEntryAsInExcel` (a table: key, mode, expected cell and selection); `AltGrTypesIntoTheCell`; `TheFormulaBarAndTheCellShowOneText`; `TypingWhileTheWorkerIsHeldShowsEveryEntry` (seam: worker blocked; 20 entries with Enter are drawn, then applied in order); `ARefusedEntryKeepsItsText`; `F4CyclesTheReferenceAtTheCaret`; `AClickPutsAReferenceWhereOneIsWanted` (after `=`, `(`, `,`, an operator; not after a complete operand; quoted sheet names); `AGermanNumberIsANumberAndAFormulaKeepsItsCommas` (de-DE: `1,5`, `=SUM(1,2)`); `AnEntryOnADamagedSheetComesBack` (box open again with its text, reason said); `AnUnknownFunctionIsNamed`; `AnUnchangedFormulaIsNoEdit`; `StartupCreatesNoEditorWork`; the announcer says the new value once.
- [ ] Commit `feat(sheets): type into cells and the formula bar`.

### Task 6: Undo, the dirty dot, and the first measurement

**Files:** `SheetsCommandIds`, `SheetsCommandCatalog`, `SheetsCommandRules`, `SheetsRibbon`, `SheetsWindow.{Edit,axaml}.cs`, `SheetsTab.Dirty.cs`, `Measurement.Edit.cs`, `bench/shell-probe/measure.cs`, `.github/workflows/measure.yml`; tests `Editing/UndoTests.cs`, `MeasurementTests.cs`.

**Interfaces (Produces):** `edit.undo` (Ctrl+Z), `edit.redo` (Ctrl+Y, ⇧⌘Z), quick access Save, Undo, Redo with key tips `1` to `3` (Save is off until Task 10); `SheetsShortcut(..., bool Shift = false)` and `CatalogCommand.MacShortcut`; `SheetsTab.IsDirty` (`State` is not the saved one), `DirtyChanged`; switch `--measure-edit`.

The line of the run: `grid-edit case=<first|few> ms=<total> key-ms= worker-ms= build-ms= paint-ms=`, plus `gap-ms` from the key to the painted frame (recorded only). `total` is the processor time of the key handler, of the edit on the worker up to its publish, of the frame's build and of its painting. `first` is the first entry after the file was read and prepared; one that comes earlier is recorded as `early`. Files: `formulas-1m.xlsx` and `formulas-50k.xlsx`; the worse one is judged. Each edit is undone outside the timing.

- [ ] Tests: `UndoGoesToWhatItChanged` (sheet and selection); `UndoneToTheSavedStateIsClean`; `AnOpenEntryKeepsCtrlZ`; `TheEditRunUndoesWhatItTyped`; the selftest of `measure.cs` knows the cases (limit `SheetsEditBudget` 12.8 x 1.25 = 16 on Linux, recorded elsewhere).
- [ ] Measure a Native AOT publish on the Windows PC (10 runs). Above 16 ms: find the part and fix it before going on.
- [ ] Commit `feat(sheets): undo edits and measure what one costs`; pull request to `dev`, merge when CI is green (call 11); then `gh workflow run measure.yml --ref dev -f platform=linux -f target=sheets -f note="<machine>"`, valid only with "Mains power online" in `machine.txt`. This also gives the open figure of 5.3.1. Go on with Task 7 on a new branch `feature/m05-3c-sheets-editing-app-2` from `dev`.

### Task 7: The edit commands and the pointer

**Files:** Create `Editing/{EditCommands,RefusalText}.cs`, `Grid/GridView.Handles.cs`, `Dialogs/CannotUndoCard.cs`; modify the catalog, `GridView.Pointer.cs`, `SheetsMacMenu.cs`; tests `Commands/EditCommandTests.cs`, `Grid/HandleTests.cs`, `Dialogs/CardFooterTests.cs`.

Ribbon Home, new groups: Edit (edit cell F2, clear contents Delete, fill down Ctrl+D, fill right Ctrl+R, today's date Ctrl+`;`, time Ctrl+`:`), Cells (insert and delete, each a list: rows, columns, cells down or right, up or left; hide and show rows, columns). Date and time are matched by the typed symbol, so they work on a German keyboard; the US key is the fallback.

Pointer: the fill handle at the corner of the selection, a drag of its edge moves it (with Ctrl, ⌥ on macOS, copies it), an outline while dragging, scrolling at the edges, one edit at the release, Esc cancels.

- An edit that needs all sheets is off until they are read, with that reason. One that takes longer than 500 ms shows "Working" in the status bar; the grid stays usable and later entries queue.
- `DoesNotFitHistory` asks "This cannot be undone" (`CannotUndoCard`: Continue, Cancel) and repeats the edit with `AllowUnrecorded`.
- `RefusalText.Of(EditOutcome)` words every `EditRefusal` and `MoveObstacle` in both languages, in `Status.Message`.
- While an entry is open, commands that change cells are off ("Finish the entry first"); New, Open, Save, a sheet change and closing end the entry first and stop if it is refused.

- [ ] Tests, red first: `EveryRefusalHasWordsInBothLanguages` (reflection over both enums); `DateAndTimeKeysWorkOnGermanAndUsKeyboards`; `AHugeDeleteAsksOnceAndThenRuns`; `TheFillHandleFillsAsTheEditorDoes`; `ADragIsOneEditAndEscIsNone`; `SeveralRangesAreRefusedWithAReason`; the guards for icons, reasons, menu lines and ribbon width stay green.
- [ ] Commit `feat(sheets): insert, delete, fill and move cells in the app`.

### Task 8: The clipboard

**Files:** Create `Editing/{CellClipboard,SheetsClipboard}.cs`; modify the catalog, `GridView.Draw.cs`; `Docs/sheets-excel-check.md`; tests `Editing/ClipboardTests.cs`.

**Interfaces (Produces):**
```csharp
internal sealed record CellClip(Guid Id, WorkbookSession From, int Sheet, CellRange Range, long State, bool IsCut);
internal interface ISheetsClipboard { Task<bool> WriteAsync(ClipContent content);  Task<ClipContent?> ReadAsync(); }   // neither throws
internal sealed record ClipContent(string? Text, byte[]? Cells, Guid? Id);   // formats application/x-raffica-sheets-cells and -source
Task<ClipContent> WorkbookSession.CopyOutAsync(int sheet, CellRange range);  // calculates the range first, then TabText and CellFragment
```
Commands: Cut, Copy, Paste (Ctrl+X, C, V) and Paste values, formulas, formats, transposed (a list). A paste takes the first that holds: the same open workbook with the clip's `Id` and an unchanged `State` (`Copy`, or `Move` for a cut); a readable fragment; text. A dashed outline shows the copied range until Esc or an edit. A paste waits for a copy still being written. `LeftOut`, a range too large for a fragment, and a cut that became a copy are said in the status bar.

- [ ] Before the code, on Windows with Excel and on hosted Ubuntu and macOS: which formats and line ends Excel, LibreOffice and a text editor offer and take. Record.
- [ ] Tests, red first: `CopyChangeThenPasteGivesWhatWasCopied`; `ACutMovesAndItsReferencesFollow`; `ACutIntoAnotherWorkbookLeavesTheSource`; `CopyWaitsForTheResults` (a waiting formula is never written as its old value); `AClaimedSourceWithOtherBytesIsNotTrusted`; `ADamagedFragmentPastesAsText`; `AFailingClipboardSaysSoAndChangesNothing`; `TextFromExcelKeepsRowsTabsAndLineBreaks`.
- [ ] Commit `feat(sheets): cut, copy and paste cells`.

### Task 9: The calculation state and formula rules

**Files:** Create `Grid/Rules/{FormulaRules,RuleAnswers}.cs`, `SheetsWindow.Calculate.cs`, `tools/excel-rule-probe.ps1`, `testdata/sheets-rules/formulas.jsonl`; modify `Engine/Calculation/Calculator.cs`, `ConditionalRules.cs`, `GridPainter.cs`, `WorkbookSession.View.cs`, `SheetsWindow.Status.cs`; tests `Grid/FormulaRuleTests.cs`, `StatusTests.cs`.

**Interfaces (Produces):**
```csharp
public CellValue? Calculator.EvaluateFrom(int sheet, CellRef at, string formula, CellRef anchor);   // null: it reads something that is not current, or is not supported
public static FormulaRules FormulaRules.Of(GridSheet sheet);                                         // expression rules, and cellIs or text rules whose operand is a formula
public sealed record RuleAnswers(CellRange Area, IReadOnlyList<RuleAnswer> Rules);                   // yes, no or not known for each cell; part of ViewFacts
```
- **Rules:** the worker answers them for the view and one page around it, after the calculation of the view, pausable, at most 500,000 answers a view. What is above that, or not supported, is counted in `SkippedRules`. "Not known" colours nothing and holds back the rules below a `stopIfTrue`.
- **State:** `Calculating` after 200 ms; `Calculate` in manual mode while cells wait (a click is F9); `N cells not up to date`, whose click goes to the next one. `calc.now` (F9) and `calc.manual` (a switch) in a new group Calculation of the Data tab. Marks as in call 7; the announcer adds "not up to date".

- [ ] Probe Excel first: relative, absolute and mixed references from the first cell of the ranges, several ranges, results that are numbers, texts, errors, arrays, references to other sheets and names, `cellIs` with a formula, empty cells.
- [ ] Tests, red first: `EveryProbedFormulaRuleEqualsExcel`; `ARuleFollowsAnEditOfTheCellItReads`; `ARuleThatReadsAWaitingCellColoursNothing`; `ScrollingBringsTheAnswersOfTheNewRows`; `AMillionRowsWithAFormulaRuleCostTheView` (counted answers, not time); `AStaleCellIsMarkedAndCounted`; `AfterAShiftUnsupportedFormulasAreShownAsNotUpToDate`.
- [ ] Commit `feat(sheets): show the state of the calculation and apply formula rules`.

### Task 10: Save, Save as, New, close

**Files:** Create `Documents/SheetsSaveFlow.cs`, `Reading/WorkbookSession.Saving.cs`, `SheetsWindow.Save.cs`; modify `OpenFlow.cs`, `SheetsTab*.cs`, `SheetsWorkspace.cs`, `SheetsWindow*.cs`, `StartView` use (tile "Blank workbook"), `Bars/FixBar.cs`; tests `Documents/{SaveFlowTests,NewWorkbookTests,CloseTests}.cs`.

**Interfaces (Produces):** `Task<SaveReply> WorkbookSession.SaveAsync(string path, bool isSaveAs, bool overwriteChanged)` with `SaveReply(SaveFailure? Failure, long State, int NotCurrent)`; `SheetsTab.Path` is `string?`, `SheetsTab.SuggestedName`; `SheetsSaveFlow.SaveAsync(tab)` and `SaveAsAsync(tab)`; `file.new` (Ctrl+N, "+", Start), `file.save` (Ctrl+S), `file.saveAs` (Ctrl+Shift+S); `CloseGuard<SheetsTab>` for a tab, the window and a quit.

- A save ends an open entry, runs behind the edits made before it, and marks exactly the `State` it wrote as saved: what was typed meanwhile leaves the tab dirty. Before it `FullCalcOnLoad` is cleared when the values are current. A text file gets its `XlsxFile.From` at the first save.
- The first save of a workbook with cells that are not current says once "N cells use functions Sheets cannot calculate and keep their last value".
- `OriginalChanged` asks (`ChangedOriginalCard`). Every other failure is worded in `SaveErrorCard`; `TargetIsNoWorkbook` offers another name. A target that another tab has open is refused. The recent list, the title and the chip follow a new path.
- A new workbook is untitled and clean, with one sheet (`Sheet1`, `Tabelle1`), A4 or Letter by region (`BlankPaper` moves to Core).

- [ ] Tests, red first: `EntriesDuringASaveAreAppliedAndLeaveTheTabDirty`; `AFailedSaveLosesNothing` (seam `BeforeReplace` throws; queued entries applied, undo works, dirty); `SaveAsRebindsTheTab`; `AnEditedCsvIsSavedAsAWorkbook` (the text file is byte for byte the same); `AMacroWorkbookKeepsItsExtension`; `ACurrentWorkbookIsSavedWithoutTheFlag` and with it when a cell is stale; `EveryWayOutAsksOnce` (chip, Ctrl+W, window, quit; Save, Don't save, Cancel); `EverySaveProblemHasWords`; `UndoAfterASaveIsDirtyAgain`.
- [ ] Commit `feat(sheets): save workbooks, make new ones and ask before closing`.

### Task 11: Autosave and recovery

**Files:** Create `SheetsWindow.Recovery.cs`, `Documents/SheetsRecoverySubject.cs`, `tests/Raffica.Sheets.RecoveryHarness/{Program.cs,*.csproj}`; modify `App.axaml.cs`, `OpenFlow.cs`, `WorkbookSession.Saving.cs`, `Raffica.slnx`, settings dialog options; tests `Recovery/{SheetsRecoveryTests,KilledProcessTests,StartupCreatesNoRecoveryWorkTests}.cs`.

**Interfaces:** Consumes Task 1 and `Freeze`, `WriteCopyAsync` of Task 2. Produces `Task<SnapshotWrite> WorkbookSession.WriteCopyAsync(string path, CancellationToken token)`: the worker only freezes, a pool thread writes. A save cancels a running copy and waits for its end. The scheduler gets a minimum pause per subject (ten times the last duration; Write keeps none).

The offer follows Write: once per process, after the first frame or on Start, never while measuring. A restored workbook is an untitled, dirty tab with the old name suggested; its copy stays until Save or Don't save. A workbook that was never changed, a clean one and a truncated one have no copy.

- [ ] Tests, red first: `RecoveryAfterAKilledProcessRestoresTheWorkbook` (the harness edits with the real session, scheduler and store: values, formulas, an inserted row; it is killed; the copy equals the last printed state by `WorkbookComparer`); `AKillDuringACopyLeavesAWholeOne`; `ACopyHoldsUpNoEdit` (the copy is held by a seam, an entry is published meanwhile); `AnOpenedCsvHasNoCopyUntilItIsEdited`; `ALargeWorkbookIsNotCopiedAllTheTime` (manual clock); `RestoreDiscardAndLater`; `WriteAndSheetsOfferOnlyTheirOwn`.
- [ ] Commit `feat(sheets): keep recovery copies and offer them after a crash`.

### Task 12: Speed and memory

**Files:** `Docs/measurements/sheets-app-<date>/`, `s_sheetsBudgets` and its selftest data, `Docs/DECISIONS.md`.

- [ ] Native AOT publishes, all cases of target `sheets` with `edit`, on the Windows PC by hand and, after the merge, by `measure.yml` on the Linux laptop (mains) and the Intel Mac. Compare start, second file, scroll, jump, memory and size with 2026-12-26: a limit that no longer holds is fixed or goes to the owner, never raised quietly.
- [ ] Record, not judged: an edit with many dependents, a row insert at the top of `formulas-50k.xlsx`, a save and a copy of `formulas-1m.xlsx`, and the longest time from a key to its frame during each.
- [ ] Commit `test(sheets): record what editing costs in the app`.

### Task 13: Excel and the real app

- [ ] A script drives the published app on the Windows PC with real keys and mouse: type values and formulas, fill, insert a row, copy to and from Excel, undo, save, Save as, an edited CSV saved as a workbook, a new workbook, kill and restore. Then `pwsh tools/excel-open-check.ps1` on every saved file: 0 failed; values compared with `sheets-corpus calculate --expect` where Excel recalculated. Record in `Docs/sheets-excel-check.md`, "Files the app saved (5.3c)".
- [ ] Read the pictures: English and German, light, dark, high contrast, 100 and 150 percent; Narrator with its speech recap on an entry, a refusal, the calculation state. Hosted Ubuntu and macOS: typing, clipboard, save, close question. Record in `Docs/sheets-app-look.md`.
- [ ] What only the owner can check (IME, a real Mac and laptop display) goes into one short list there.
- [ ] Commit `docs(sheets): record the checks of editing in the app`.

### Task 14: Documents and checks

- [ ] Decision "Raffica Sheets: editing in the app (M5.3c)" (calls, Excel's answers, figures, known limits), CLAUDE.md section "Sheets editing in the app (M5.3c)" and the moved paths in the Write sections, `CHANGELOG.md`, `Docs/roadmap.json` with evidence, `ROADMAP.md` generated. What stays open goes to the backlog.
- [ ] `dotnet build`, the full test run with `RAFFICA_REQUIRE_OCR=1`, `dotnet format --verify-no-changes`, `roadmap.cs -- check`, `measure.cs -- selftest`, corpus `check` and `run`, AOT publishes of all three apps without `IL` warnings and within their size limits; push, pull request to `dev`, merge when CI is green; then the runs of Task 12 on the owner's machines.
