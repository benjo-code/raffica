# Sheets: The App (Milestone 5.2b) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** CSV and XLSX files open in the Sheets app and can be read and navigated.

**Architecture:** `src/Raffica.Sheets` is a third app on the shared frame, built like Raffica Write. One worker per tab (`WorkbookSession`) owns the file and the workbook and publishes immutable `SheetScene`s; the UI thread builds a `GridFrame` from the newest scene and the render thread paints it. Code that both existing apps already duplicate (hand-over, window placement, measurement) moves into `Raffica.Hosting` first, so that no third copy appears.

**Tech Stack:** .NET 10, Native AOT, Avalonia 12, SkiaSharp, xunit.v3 with Avalonia.Headless.XUnit.

**Spec:** `Docs/superpowers/specs/2026-12-23-raffica-sheets-design.md` (sections 4 to 6, rows 5.2 and 5.10 of section 7, open question 4). Contracts of the grid library: `Docs/DECISIONS.md`, "Raffica Sheets: the grid library (M5.2a)", and `CLAUDE.md`, "Sheets grid (M5.2a)". Model for the app: `src/Raffica.Write`, `tests/Raffica.Write.App.Tests`.

## Global Constraints

- App `src/Raffica.Sheets`, `AssemblyName` `RafficaSheets`; references Core, Shell, Hosting, Distribution, Fonts and the five Sheets libraries, never `Raffica.Pdf` or `Raffica.Write*`. The Sheets libraries keep their references and get no Avalonia type.
- Opens `.xlsx`, `.xlsm` (macros kept, never run), `.csv`, `.tsv`, `.txt`. Encrypted files, `.xls`, `.xlsb`, OpenDocument and UTF-16 are refused with a reason that names the cause.
- A CSV opens at once, with no dialog. Detection never uses the system locale. A cell that starts with `=`, `+`, `-` or `@` is text, never a formula.
- Never recalculate, **never a wrong value**: what is not read is shown as loading.
- The UI thread never captures, reads a file or touches a `Workbook`, `Worksheet` or `StyleTable` that the worker may write. The render pass reads the frame only and touches no visual. Pool-thread callbacks use a dispatcher captured at construction.
- Nothing of a feature exists before its first use; every such rule has a startup test.
- No network or process type in any `Raffica.Sheets*` project (`NoSheetsProjectCreatesNetworkOrProcessTypes`; the app opens links and folders through Hosting).
- Every command: ribbon button, own Lucide icon, English and German ("Sie"), a reason in every disabled state, a line in the macOS menu. Every control has an automation name.
- Exception messages, logs and tool output never hold cell text, formulas or sheet names.
- No suppressed warnings, no loosened test or limit. LF line endings. Spike code never becomes product code.
- Build `dotnet build Raffica.slnx -c Release`; format `dotnet format Raffica.slnx --verify-no-changes`; one class with `--filter-class "*Name"` (check the count). A Native AOT publish log is searched for `IL[23][0-9]{3}`.

**Out of scope:** app budgets, `measure.yml` and `measure.cs` for the app (5.2.3); editing, save, dirty state, New workbook, clipboard, recovery (5.3); sort, filter, rule editing, cell inspector and the right side index (5.4); column widths by dragging (5.6); charts (5.7); print (5.8); fuzzing, crash guard, live pass (5.9); installer, updates, default app, file types, `SuiteApp.Sheets` (5.10).

**Calls of this plan** (recorded in `Docs/DECISIONS.md`, Task 16):
1. The hand-over queue, applying a window placement, the close signal, the hidden live region and the common part of `Measurement` move into Hosting. The small catalog types (tab, group, command, shortcut) are written again for Sheets, as Write did for itself.
2. There is no "New" before 5.3: Start has no tile, "+" opens a file, quick access is hidden (`TitleBar.ShowQuickAccess = false`).
3. The active sheet, selection, scroll and zoom belong to the tab, never to the model: a viewer changes no file.
4. The sheet is white paper with light headers in every theme, as Write's page is. Numbers and dates are shown in the format of the system's region (`CultureInfo.CurrentCulture`), as in Excel; the UI language does not change them.
5. A workbook opens at its saved scroll position and active cell (`topLeftCell`, `activeCell`).
6. Reading goes in steps: 200, 2,000, 20,000 and 200,000 rows, then the rest; one capture after each step. The active sheet comes first, then the others in order.
7. The content decides what a file is, then the extension: a ZIP or OLE head takes the workbook path, also when it is named `.csv`.
8. Changing the separator or the decimal mark reads the file again and drops column types set by hand; the scroll position stays.
9. A column can be set to number, date or boolean though not every value fits: what does not print back exactly stays text and is counted. The header row is never converted.
10. Every CSV workbook has both date formats from the start, so a later column change adds no style while the UI reads the style table.
11. A link opens with Ctrl+click (⌘ on macOS) or the command "Open link", then `LinkCard`; a link inside the workbook goes there at once. A plain click only selects.
12. The formula bar and the name box are real text fields. The formula bar is read-only until 5.3. F5 puts the focus into the name box, which takes a cell, a range, a sheet with a cell, or a name.
13. Zoom is 10 to 400 percent. Frames below 25 percent are known to be slow; 5.2.3 measures and decides.

## Review Focus

1. **The file is changed, truncated or disconnected while its rest is read:** what is shown stays, the unread rows stay "loading", one card says that the file could not be read to its end. Task 8.
2. **A tab is closed, a sheet switched or a separator changed while a read runs:** no late result reaches a closed tab or another sheet, and closing does not wait for the read. Tasks 8, 10, 13.
3. **Small and odd CSV files** (empty, header only, one column, more than 1,048,576 rows): each opens, and the fix bar's sentence is right. Task 13.
4. **A workbook whose active sheet is hidden, a chart sheet or out of range:** the first visible sheet with cells is shown; with none, a note instead of an empty window. Tasks 3, 14.
5. **A window smaller than the frozen panes, then enlarged:** the scroll position from before comes back. Task 9.

## File Structure

```
src/Raffica.Sheets.Model/      + SheetKind.cs, SheetVisibility.cs (moved from Xlsx); SheetView gains the saved position
src/Raffica.Sheets.Csv/        + ColumnTypes.cs (set a column's type afterwards); CsvOptions gains Separator, DecimalMark
src/Raffica.Sheets.Grid/Input/ + GridPointer.cs
src/Raffica.Hosting/           + HandoverQueue.cs, CloseSignal.cs, LiveAnnouncer.cs, MeasurementRun.cs
src/Raffica.Sheets/
    Program.cs, App.axaml(.cs), AppInfo.cs, SheetsOptions.cs, SheetsStrings.cs, Strings.{en,de}.resx, Measurement.cs
    SheetsWindow.axaml(.cs), .Start.cs, .About.cs, .Sides.cs, .Status.cs, .Commands.cs
    Settings/     SheetsSettings.cs, SheetsSettingsController.cs
    Commands/     SheetsCommandIds.cs, SheetsCommandCatalog.cs, SheetsCommandRules.cs, SheetsRibbon.cs
    Documents/    FileSniffer.cs, OpenError.cs, OpenFlow.cs, SheetsWorkspace.cs, SheetsTab.cs, SheetPage.axaml(.cs)
    Reading/      WorkbookSession.cs, ReadSteps.cs, SheetScene.cs, WorkbookOutline.cs
    Grid/         GridView.cs, .Draw.cs, .Scroll.cs, .Keys.cs, .Pointer.cs, .Announce.cs, GridDrawOperation.cs, CellAnnouncer.cs, ZoomSteps.cs
    Bars/         FormulaBar.cs, NameBoxTarget.cs, FixBar.cs, FixBarText.cs, SheetTabStrip.cs, SheetNotes.cs
    Panes/        NavigatorPane.cs, NavigatorRows.cs
    Dialogs/      OpenErrorCard.cs, OpenFailuresCard.cs
    Platform/MacOS/SheetsMacMenu.cs
tests/Raffica.Sheets.App.Tests/   the same folders, WindowFixture.cs, SheetFiles.cs (makes small CSV and XLSX files)
```

---

### Task 1: Pointer selection and selected spans

**Files:** Create `src/Raffica.Sheets.Grid/Input/GridPointer.cs`. Modify `Input/GridNavigator.cs` (its helpers `Extend`, `Select`, `SelectLines` become internal), `Layout/GridFrame.cs`, `Layout/FrameBuilder.cs`, `Drawing/GridPainter.cs`. Test: `tests/Raffica.Sheets.Tests/Grid/{PointerTests,FrameBuilderTests,GridPainterTests}.cs`.

**Interfaces (Produces):**
```csharp
public static class GridPointer
{
    // A press on a cell, a header or the corner; edges count as their header. None returns the selection.
    public static GridSelection Press(GridSheet sheet, GridSelection selection, GridHit hit, bool shift, bool control);
    // The pointer moved with the button down: from the anchor to what is under it now. Rows stay rows, columns stay columns.
    public static GridSelection Drag(GridSheet sheet, GridSelection selection, GridHitKind pressed, CellRef over);
}
public readonly record struct LineSpan(int First, int Last, bool IsWhole);   // IsWhole: the whole row or column is selected
// GridFrame gains: IReadOnlyList<LineSpan> SelectedRows, SelectedColumns (ascending, joined, not cut to the view)
```

- [ ] **Step 1:** Failing tests: `APressSelectsTheCellAndAPressOnAMergeItsWholeBlock`; `ADragOverAPartOfAMergeTakesAllOfIt` (merge B2:C3, press A1, drag to B2 gives A1:C3); `ShiftExtendsFromTheAnchor`; `ControlAddsARange` (press A1, Ctrl+press C3, Ctrl+drag to D4: Primary C3:D4, Others A1); `AHeaderSelectsWholeColumnsAndADragSeveral`; `TheCornerSelectsTheSheet`; `ADragBackToTheAnchorIsOneCellAgain`. Frame: `TheSpansNameASelectionOutsideTheView` (A1:B200000 selected, view at row 100000: rows 0 to 199999, columns 0 to 1); `OverlappingRangesGiveOneSpan`. Painter: `HeadersOfASelectionScrolledOutOfViewStayMarked`.
- [ ] **Step 2:** Run the three classes: the new tests fail to build.
- [ ] **Step 3:** Implement; the painter takes header highlights from the spans, no longer from `SelectionRects`.
- [ ] **Step 4:** All tests of `Raffica.Sheets.Tests` pass (`dotnet test tests/Raffica.Sheets.Tests -c Release`).
- [ ] **Step 5:** Commit `feat(sheets): pointer selection and selected spans`.

### Task 2: The saved position and panes frozen while scrolled

**Files:** Modify `src/Raffica.Sheets.Model/SheetParts.cs`, `src/Raffica.Sheets.Xlsx/Reading/ViewReader.cs`, `Writing/ViewPatch.cs`, `src/Raffica.Sheets.Grid/Layout/{GridSheet,GridGeometry,ViewPanes,FrameBuilder}.cs`, `Input/{GridNavigator,GridScroll}.cs`, `bench/sheets-bench/Render.cs`. Test: `Xlsx/{ReaderElementTests,WriterTests,RoundTripTests}.cs`, `Grid/{GridSheetTests,FrameBuilderTests,ScrollTests,NavigationTests}.cs`.

**Interfaces (Produces):**
```csharp
// SheetView, init properties read from Xml; ViewPatch.Apply returns them as the written Xml has them, so setting one alone changes nothing
public CellRef FrozenFrom { get; init; }      // sheetView@topLeftCell of a frozen view, else default
public CellRef? ScrollStart { get; init; }    // pane@topLeftCell, or sheetView@topLeftCell of a view that is not frozen
public CellRef? ActiveCell { get; init; }     // selection@activeCell of the active pane
// GridSheet: FrozenRows and FrozenColumns are replaced by
public CellRef FrozenFrom { get; }            // the first frozen row and column
public CellRef FrozenTo { get; }              // the first row and column that scroll: FrozenFrom + the split
public CellRef? ScrollStart { get; }  public CellRef? ActiveCell { get; }
```
Rows and columns before `FrozenFrom` are not drawn and cannot be scrolled to, as in Excel; keys may select there and then nothing scrolls. `FrozenSize = Offset(FrozenTo) - Offset(FrozenFrom)`. The grid reaches at least 50 rows and 20 columns behind `ScrollStart`, also while the sheet is still read. A cell reference that cannot be parsed, or that lies outside the sheet, counts as missing.

- [ ] **Step 1:** Failing tests: `PanesFrozenWhileScrolledShowTheRowsOfTheFile` (`topLeftCell="A5"`, `ySplit="3"`, `pane topLeftCell="A20"`: frozen rows 5 to 7, first scrolling row 20, and row 8 is the first that can be scrolled to); `AViewThatIsNotFrozenStartsAtItsTopLeftCell`; `ABrokenTopLeftCellIsIgnored` (`"A0"`, `"XFE1"`, `""`); `ControlHomeGoesToTheFirstCellThatScrolls`; `RevealOfACellBeforeTheFrozenRowsScrollsNothing`; `ChangingTheFrozenRowsResetsTheSavedStart` (writes, reads back, `WorkbookComparer` finds no difference: a stale `FrozenFrom` would make `SaveGuard` refuse the file).
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement.
- [ ] **Step 4:** `dotnet test tests/Raffica.Sheets.Tests -c Release` passes, `CorpusFrameTests` included; `dotnet run --project bench/sheets-corpus -c Release -- run` exits 0.
- [ ] **Step 5:** Commit `feat(sheets): saved scroll position and scrolled frozen panes`.

### Task 3: Kind and visibility of a sheet

**Files:** Create `src/Raffica.Sheets.Model/{SheetKind,SheetVisibility}.cs`. Modify `Worksheet.cs`, `WorkbookComparer.cs`, `src/Raffica.Sheets.Xlsx/{PackageIndex,XlsxFile}.cs`. Test: `Xlsx/SheetListTests.cs`.

**Interfaces (Produces):**
```csharp
public enum SheetKind { Cells, Chart, Other }                    // Other: dialog and macro sheets
public enum SheetVisibility { Visible, Hidden, VeryHidden }      // moved from Xlsx
// Worksheet: public SheetKind Kind { get; internal set; }  public SheetVisibility Visibility { get; internal set; }
// Workbook: public int FirstSheetToShow();   // ActiveSheet when visible and Cells, else the first such sheet, else -1; never throws
```
The setters raise no revision. A sheet added in code is `Cells` and `Visible`.

- [ ] **Step 1:** Failing tests: `TheFileSaysWhichSheetsAreHidden`, `AChartSheetIsNoSheetOfCells` (the packages are made in the test), `TheFirstSheetToShowSkipsHiddenAndChartSheets`, `AnActiveTabOutOfRangeGivesTheFirstVisibleSheet`, `AWorkbookWithoutASheetOfCellsGivesMinusOne`, `ReadingLeavesTheWorkbookClean`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement. **Step 4:** Pass, with all of `Raffica.Sheets.Tests`.
- [ ] **Step 5:** Commit `feat(sheets): kind and visibility of a sheet`.

### Task 4: CSV: chosen separator, decimal mark and column types

**Files:** Create `src/Raffica.Sheets.Csv/ColumnTypes.cs`. Modify `CsvImport.cs`, `CsvFile.cs`, `CsvSniffer.cs`, `SheetFiller.cs`, `ColumnTyper.cs`. Test: `Csv/{SnifferTests,ColumnTypesTests}.cs`.

**Interfaces (Produces):**
```csharp
public sealed record CsvOptions(int FirstRows = 100, int ChunkBytes = 0, int MaxRows = CellRef.MaxRows)
{
    public char? Separator { get; init; }      // one of ; , tab |   null: detected
    public char? DecimalMark { get; init; }    // . or ,             null: detected
}
public sealed record CsvRetype(CsvImport Import, int Converted, int LeftAsText);
public static class ColumnTypes
{
    // Changes the import's workbook and leaves it clean; the returned import holds the new column list. Text, Number, Date or Bool.
    // Cancelled: throws OperationCanceledException and nothing has changed.
    public static CsvRetype Set(CsvImport import, int column, ColumnType type, CancellationToken token = default);
}
```
Both options given and equal: `ArgumentException`. With only the separator given, the decimal mark is detected for it. `Set` goes through the written text of each cell: a text cell is its text, any other `ColumnTyper.Show` of the present column type; a value is converted only when it parses in the new type and shows as the same text. For Date the style (ISO or German) that fits more cells wins, ISO on a draw. All new blocks are made first and put into the store in one go; earlier snapshots do not change. Row 0 is never touched. A column partly left as text keeps the asked type in `Columns`. `SheetFiller` adds both date formats to every workbook (call 10).

- [ ] **Step 1:** Failing tests, `ColumnTypesTests`: 
```csharp
NumberToTextGivesTheWrittenText          // "1.50" stays text at import; a column 1.5, 2, -3 set to Text gives "1.5", "2", "-3"; and with decimal comma "1,5"
TextToNumberLeavesWhatDoesNotPrintBack   // 1, x, 0443, 2.5 -> Converted 2, LeftAsText 2; the texts "x" and "0443" unchanged
TypeAndBackIsLossless                    // every column of generated-csv-german and generated-csv-rules, through all four types in turn and back to Text: the texts equal the file's fields
DatesTakeTheStyleThatFitsMoreCells       // 14.03.2026, 15.03.2026, 2026-03-16 -> German, LeftAsText 1
TheHeaderIsNeverConverted                // header "2026" over numbers stays text
ACancelledChangeLeavesTheColumnAsItWas
ASnapshotFromBeforeStaysAsItWas
TheWorkbookStaysClean                    // IsDirty false after Set
AMillionRowsChangeTypeInUnderThreeSeconds  // in the wall-clock collection, best of three
```
`SnifferTests`: `AGivenSeparatorIsUsed`, `TheDecimalMarkFollowsAGivenSeparator` (`1,5;2` read with separator `,` gives mark `.`), `EqualSeparatorAndDecimalMarkAreRefused`. `ImportTests`: `EveryImportHasBothDateFormats`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement.
- [ ] **Step 4:** Pass, with all of `Raffica.Sheets.Tests`; `bench/sheets-corpus -- check` and `run` exit 0.
- [ ] **Step 5:** Commit `feat(sheets): choose separator, decimal mark and column types of a CSV`.

### Task 5: Shared window code moves into Hosting

**Files:** Create `src/Raffica.Hosting/{HandoverQueue,CloseSignal,LiveAnnouncer}.cs`. Modify `WindowPlacementTracker.cs`, `AppFiles.cs`, `Raffica.Hosting.csproj` (`InternalsVisibleTo` `RafficaSheets`, `Raffica.Sheets.App.Tests`; the same two lines in `Raffica.Core.csproj` and `Raffica.Distribution.csproj`, the test project alone in `Raffica.Shell.csproj`), `src/Raffica.Pdf/PdfWindow.axaml.cs`, `src/Raffica.Write/WriteWindow.axaml.cs`, `src/Raffica.Write/Viewing/PageView.Announce.cs`. Test: `tests/Raffica.Hosting.Tests/{HandoverQueueTests,LiveAnnouncerTests,AppFilesTests}.cs`.

**Interfaces (Produces, all `internal`, namespace `Raffica.Hosting`):**
```csharp
interface IHandoverTarget
{
    bool IsBusy { get; }                                   // a card is open or the close questions run
    bool IsClosing { get; }
    void BringToFront();
    Task OpenAsync(IReadOnlyList<string> paths);
    void ReportMissing(IReadOnlyList<string> names);       // names already cut for display
}
sealed class HandoverQueue(IHandoverTarget target, DialogHost host)
{
    void Receive(IReadOnlyList<string> paths);             // any thread but the UI thread: checks the paths there
    void Drain();                                          // UI thread: opens what waited
    IReadOnlyList<string> TakeUndelivered();
    IReadOnlyList<string> Pending { get; }
}
// WindowPlacementTracker: static void Apply(Window window, WindowPlacement? stored);
sealed class CloseSignal   // the nested class of both windows, moved unchanged
sealed class LiveAnnouncer(Action<Control> attach)         // attach puts the one-pixel region into the owner, once, at the first text
{
    TimeSpan FirstDelay { get; set; }                      // 120 ms
    void Say(string text);  void Release();
    int Count { get; }  int Speaks { get; }  string? Last { get; }  string? RegionText { get; }  bool Exists { get; }
}
// AppFiles.Sheets = new("Sheets", "sheets-settings.json", "sheets-recent.json")
```
The behavior of both apps stays as it is; this is a move. Their existing tests of hand-over, placement and announcements stay and are the proof; internal test seams of the windows delegate.

- [ ] **Step 1:** Failing tests in Hosting: `FilesThatArriveBehindACardOpenWhenItCloses`, `AMissingFileIsReportedAndTheOthersOpen`, `AClosingWindowKeepsWhatItNeverOpened`, `TheFirstTextIsSpokenAfterTheDelayAndTheNewestWins`, `TheSameTextTwiceIsTwoChanges`, `NothingExistsBeforeTheFirstText`, `SheetsHasItsOwnFilesAndInstance` (`raffica-sheets-<user>`; no file name shared with PDF or Write).
- [ ] **Step 2:** Run, see them fail. **Step 3:** Move the code and let both windows and `PageView` use it.
- [ ] **Step 4:** Pass: `tests/Raffica.Hosting.Tests`, `tests/Raffica.Pdf.Tests`, `tests/Raffica.Write.App.Tests`, with the test counts of before plus the new ones.
- [ ] **Step 5:** Commit `refactor: move hand-over, placement and the live region into Hosting`.

### Task 6: The common part of the measurement run moves into Hosting

**Files:** Create `src/Raffica.Hosting/MeasurementRun.cs`. Modify `src/Raffica.Pdf/Measurement.cs`, `src/Raffica.Write/Measurement.cs`. Test: `tests/Raffica.Hosting.Tests/MeasurementRunTests.cs`; the measurement tests of both apps stay.

**Interfaces (Produces):**
```csharp
internal enum MeasurementKind { Startup, Second, Scroll, Memory }
internal interface IMeasuredWindow
{
    event Action? FirstPageDrawn;                 // raised for every opened file; the second one ends the --measure-second run
    Task OpenAsync(string path);
    bool ScrollByWheel(double notches);           // false at the end: the run turns round
}
internal class MeasurementRun(Window window, IMeasuredWindow measured, TextWriter output, Action<int> finish, TimeSpan? timeout = null, int scrollSteps = 600, TextWriter? error = null, Action<int>? exitProcess = null)
{
    public const int Success = 0, Failed = 1, TimedOut = 3;
    public void Start(MeasurementKind kind, string? secondFile);
    protected void Finish(int code);  protected Task AfterTwoFramesAsync();  protected void Write(string line);
}
```
The output lines stay byte-identical (`bench/shell-probe/measure.cs` parses them). The watchdog is 30 s and formats its message invariantly, which also fixes the PDF app's "0,1 s" under de-DE. Write's typing and other runs derive from this class.

- [ ] **Step 1:** Failing tests: `TheStartupLineIsWhatTheMeasureToolReads`, `TheWatchdogEndsTheRunWithThree`, `TheWatchdogMessageIsInvariant` (under de-DE), `ScrollReportsOneLineAfterItsSteps`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Move.
- [ ] **Step 4:** `--filter-class "*Measurement*"` passes in Hosting, Pdf and Write App; `dotnet run bench/shell-probe/measure.cs -- selftest` passes.
- [ ] **Step 5:** Commit `refactor: share the measurement run of the apps`.

### Task 7: The app: project, window, Start, settings, About, CI

**Files:** Create `src/Raffica.Sheets/` (all files of the File Structure outside `Reading/`, `Grid/`, `Bars/`, `Panes/`, `Documents/` and `Measurement.cs`), `src/Raffica.Sheets/Assets/raffica-sheets.ico`, `tests/Raffica.Sheets.App.Tests/`. Modify `Raffica.slnx`, `src/Raffica.Distribution/About/AboutCard.cs` (takes `string productName` in place of `SuiteApp`; callers and tests follow), `tests/Raffica.Sheets.Tests/ProjectGuardTests.cs`, `tools/licenses.cs` (project and exe lists, selftest), `tools/icons-small.cs` (Sheets in `packaged`, the path of the app), `.github/workflows/ci.yml`, `.github/scripts/macos-paths.sh` with its test. Test: `SheetsProjectTests`, `SheetsOptionsTests`, `SheetsWindowTests`, `StartTests`, `SheetsSettingsTests`, `SheetsCommandTests`, `CommandIconTests`, `CardFooterTests`, `AutomationNameTests`, `StartupTests`.

**Interfaces (Produces):**
```csharp
internal sealed partial class SheetsWindow : Window, IHostedWindow, IHandoverTarget
    // ctor (SheetsOptions options, SheetsSettingsStore settings, RecentService recent, bool deferRibbon = false)
    // void RunCommand(string id, object? payload = null);  bool IsStartShown;  void RefreshCommandStates();
internal sealed record SheetsSettings(bool ShowNavigator = false);     // plus what the shell settings hold
internal sealed record SheetsOptions   // --lang --theme --high-contrast --settings-file --print-string, files, -psn_
```
Commands of this milestone (ids, key, icon; ribbon tabs Home `H`, Data `D`, View `V`; File is `S`):

| Id | Key | Icon | Tab, group |
| --- | --- | --- | --- |
| `file.open`, `file.closeTab` | Ctrl+O, Ctrl+W | FolderOpen, X | Home, File |
| `app.settings`, `app.about` | Ctrl+comma, none | Settings, Info | Home, File |
| `go.to`, `go.previousSheet`, `go.nextSheet` | F5, Ctrl+PageUp, Ctrl+PageDown | CornerDownRight, ArrowLeftToLine, ArrowRightToLine | Home, Go to |
| `select.all`, `link.open` | Ctrl+A, none | TextSelect, ExternalLink | Home, Go to |
| `csv.separator`, `csv.decimalMark`, `csv.columnType` (pickers), `csv.bar` (switch) | none | Columns3, Hash, Type, PanelTop | Data, Text file |
| `zoom.in`, `zoom.out`, `zoom.reset` | Ctrl+plus, Ctrl+minus, Ctrl+0 | ZoomIn, ZoomOut, Percent | View, Zoom |
| `view.navigator` (switch) | none | ListTree | View, Panes |

⌘ replaces Ctrl on macOS except for the two sheet keys, which stay ⌃PageUp and ⌃PageDown. Command search is Alt+Q (⇧⌘K). A command whose feature comes in a later task is in the catalog from here on and disabled with the reason "No workbook is open"; later tasks add its action and rules. An icon missing in `Icons.axaml` is added from Lucide.

Not in the app: update check, default-app offer, registration switches, recovery. Settings dialog: `ShowAutosave: false`. Ink and spine: `AppInk.Sheets`, `SuiteWord.Sheets`. Window 1280 × 860, at least 800 × 480.

- [ ] **Step 1:** Projects, guards first: `TheAppReferencesOnlyTheSharedProjectsAndTheSheetsLibraries`; in `Raffica.Sheets.Tests` allow exactly `Raffica.Sheets` as a referencing project of `src`. `WindowFixture` as in Write (own temp folder, `--settings-file`).
- [ ] **Step 2:** Failing tests: `StartShowsOpenAndRecentFilesAndNoTile`, `PlusOpensTheFilePicker`, `QuickAccessIsHidden`, `F6RunsThroughIndexDocumentAndStatusBar`, `SettingsKeepTheirValues`, `AboutNamesRafficaSheetsAndItsVersion`, `EveryCommandHasItsOwnIconBothLanguagesAndAReason`, `NoShortcutIsReservedOnMacOs`, `EveryControlHasAnAutomationName`, `TheWindowNeverChecksForUpdates` (no `UpdateFlow`, no `HttpClient` made), `StartupCreatesNoAboutSettingsOrPaneWork`.
- [ ] **Step 3:** Run, see them fail. **Step 4:** Implement after `WriteWindow` and its partials. Pass.
- [ ] **Step 5:** Icon: 256 to 32 px from `Docs/design/icons/brand/sheets.png` as `Docs/design/icons/README.md` says, 16 and 24 px by `dotnet run tools/icons-small.cs -- generate` and `apply`; `--check` passes.
- [ ] **Step 6:** CI: the Write steps of `ci.yml` get a Sheets twin: AOT publish on Linux, Windows and macOS (both architectures) with the IL search, licence check of the publish folder, `--print-string` smoke in both languages, no `pdfium` file in the folder. `dotnet run tools/licenses.cs selftest` passes.
- [ ] **Step 7:** AOT publish on the Windows PC (`-r win-x64`; `Microsoft Visual Studio\Installer` on `PATH`): no IL warning, the exe shows Start. Commit `feat(sheets): the app on the shared frame`.

### Task 8: `WorkbookSession`: one worker per file

**Files:** Create `src/Raffica.Sheets/Reading/{WorkbookSession,ReadSteps,SheetScene,WorkbookOutline}.cs`. Test: `tests/Raffica.Sheets.App.Tests/Reading/{WorkbookSessionTests,ReadStepsTests}.cs`.

**Interfaces (Produces):**
```csharp
internal sealed record SheetScene(GridSheet Sheet, CellStyles Styles, ConditionalRules Rules, IReadOnlyList<Hyperlink> Links);
internal sealed record SheetEntry(int Index, string Name, SheetKind Kind, SheetVisibility Visibility, bool RightToLeft);
internal sealed record TableEntry(int Sheet, string Name, CellRange Range);
internal sealed record NameEntry(string Name, int? Sheet, string Formula, bool IsHidden);
internal sealed record WorkbookOutline(IReadOnlyList<SheetEntry> Sheets, IReadOnlyList<NameEntry> Names, IReadOnlyList<TableEntry> Tables,
    IReadOnlyList<int> SheetsWithDrawings, int ExternalLinks, bool IsComplete);
internal sealed record CsvDetails(CsvFormat Format, IReadOnlyList<CsvColumn> Columns, bool IsComplete, long RowsNotLoaded, bool FellBackToWindows1252, bool HasInvalidBytes, CsvOptions Options);

internal sealed class WorkbookSession : IDisposable
{
    // Pool thread. Ends with the first screen of the first sheet to show; throws what the libraries throw.
    public static Task<WorkbookSession> OpenAsync(string path, bool isCsv, CsvOptions? csv, CultureInfo culture, DateOnly today, CancellationToken token);
    public int FirstSheet { get; }                    // -1: no sheet of cells
    public SheetScene? Scene(int sheet);              // the newest one; any thread
    public WorkbookOutline Outline { get; }  public CsvDetails? Csv { get; }
    public Exception? Failure { get; }                // the background read ended early
    public event Action? Changed;                     // raised on the worker; the tab posts it to its dispatcher
    public void Activate(int sheet);                  // read this one first; returns at once
    public Task<string?> FormulaAsync(int sheet, CellRef cell);
    public Task<CsvRetype> SetColumnTypeAsync(int column, ColumnType type);
    public void Dispose();                            // returns at once; the worker closes the file when it stops
}
internal static class ReadSteps { public static int Next(int loadedRows); }   // 0→200→2,000→20,000→200,000→int.MaxValue
```
The worker is one long-running task with a job queue. A short job (formula, column type, activation) cancels the running read, runs, and the read goes on from where it stopped. After each step it captures, prepares the rules and publishes; after `Dispose` it raises nothing. One `CellStyles` per workbook, so equal looks stay the same instance. A CSV shows `ReadFirstScreen` (with `FirstRows` 200) and then the workbook of `ReadRest`; `SetColumnTypeAsync` waits for the rest.

- [ ] **Step 1:** Failing tests: `TheFirstScreenIsThereBeforeTheRestIsRead` (the rest held back by a seam: `OpenAsync` completes, `Scene` has 200 rows and is not complete), `AMillionRowCsvShowsItsFirstScreenBeforeTheRest` (made in the test's temp folder), `TheSheetAskedForIsReadFirst`, `AFormulaIsAnsweredWhileALargeSheetIsRead`, `EveryStepKeepsTheSameLookInstances`, `AFileThatEndsEarlyKeepsWhatIsShownAndSaysSo` (`Failure` set, scene still there, rows behind it not loaded), `NothingIsRaisedAfterDispose`, `DisposeDoesNotWaitForTheRead`, `TheFileCanBeDeletedAfterDispose`, `TheOutlineListsHiddenSheetsNamesTablesDrawingsAndExternalLinks` (`generated-sheets`, `generated-objects`, `poi-link-external-workbook-a`), `AColumnTypeSetBeforeTheEndAppliesToAllRows`, `ReadingLeavesNoDirtyWorkbook`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement. **Step 4:** Pass; the class passes 20 runs in a row.
- [ ] **Step 5:** Commit `feat(sheets): read a workbook on its own worker`.

### Task 9: The grid view: drawing, scrolling, zoom

**Files:** Create `src/Raffica.Sheets/Grid/{GridView,GridView.Draw,GridView.Scroll,GridDrawOperation,ZoomSteps}.cs`. Test: `Grid/{GridViewTests,GridDrawOperationTests}.cs`.

**Interfaces (Produces):**
```csharp
internal sealed record GridPosition(GridSelection Selection, double ScrollX, double ScrollY, int Zoom);
internal sealed partial class GridView : Control
{
    public SheetScene? Scene { get; }
    public void Show(SheetScene scene, GridPosition? position);   // null: what the file saved (ScrollStart, ActiveCell, ZoomPercent)
    public void Update(SheetScene scene);                         // a newer capture of the same sheet: selection, scroll and zoom stay
    public GridPosition Position { get; }
    public void ScrollBy(double dx, double dy);  public void ZoomTo(int percent, Point? around = null);  public void GoTo(CellRange range);
    public event Action? PositionChanged, SelectionChanged, FirstFrameDrawn;
    internal GridFrame? LastFrame { get; }  internal int FrameBuilds { get; }
}
internal static class ZoomSteps { static int Next(int percent); static int Previous(int percent); }  // 10 25 50 75 90 100 125 150 200 300 400
```
Rules: `FrameBuilder` is made per scene and zoom and used on the UI thread; a frame is built at most once per render pass and only when scene, size, scroll, zoom or selection changed. `GridDrawOperation` takes the canvas to whole device pixels (translation rounded, scale taken out of the matrix) and hands the scale to `GridPainter.Paint`. An exception while painting leaves the sheet's background and is counted, never thrown into the renderer. Two Avalonia `ScrollBar`s beside the grid. Wheel: 60 DIP a notch, fractions for a touchpad, Shift for sideways, Ctrl (⌘) zooms around the pointer. The wanted scroll position is kept apart from the clamped one while the view is smaller than the frozen panes.

- [ ] **Step 1:** Failing tests: `AWheelNotchScrollsThreeRows`, `ShiftWheelScrollsSideways`, `ControlWheelKeepsTheCellUnderThePointer`, `TheThumbReachesTheLastRowOfAMillion`, `ANewCaptureKeepsScrollSelectionAndZoom`, `AFileOpensAtItsSavedPosition`, `AWindowSmallerThanTheFrozenPanesLosesNoScrollPosition`, `AFrameIsBuiltOnlyWhenSomethingChanged`, `RowsNotReadAreShownAsLoading`, `AnOperationAtScale125And150PutsLinesOnWholePixels` (an `SKBitmap` canvas with a scale and a fractional translation: every grid line is exactly one device pixel), `APaintThatThrowsLeavesTheBackground`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement. **Step 4:** Pass.
- [ ] **Step 5:** Commit `feat(sheets): the grid view`.

### Task 10: Opening files and tabs

**Files:** Create `src/Raffica.Sheets/Documents/{FileSniffer,OpenError,OpenFlow,SheetsWorkspace,SheetsTab,SheetPage.axaml(.cs)}`, `Dialogs/{OpenErrorCard,OpenFailuresCard}.cs`. Modify `SheetsWindow*`. Test: `Documents/{FileSnifferTests,OpenFlowTests,TabTests}.cs`, `Dialogs/CardFooterTests.cs`.

**Interfaces (Produces):**
```csharp
internal enum FileContent { Workbook, Text, OldWorkbook, EncryptedWorkbook, BinaryWorkbook, OpenDocument }
internal static class FileSniffer { public static FileContent Of(Stream file, string extension); }
internal enum OpenError { NotFound, AccessDenied, OldWorkbook, Encrypted, BinaryWorkbook, OpenDocument, Utf16, Utf32, NotText, NotAWorkbook, TooLarge, Other }
internal sealed class SheetsTab : IDisposable      // Path, Session (replaceable), ActiveSheet, SheetPage View; positions per sheet
{
    public void ShowSheet(int sheet);  public Task ReopenCsvAsync(CsvOptions options);
    public event Action? Changed;                  // UI thread: scene, sheet, outline or CSV details
}
```
`SheetPage` is the content of a tab from its first showing (never put into a new parent later): formula bar, notes, fix bar, grid with scroll bars, sheet tabs; the parts of later tasks have their places here.

`FileSniffer`: `PK` is a package: a first entry `mimetype` with an OpenDocument type, an entry `xl/workbook.bin`, else `Workbook`. `D0 CF 11 E0`: read the directory sector named at offset 0x30 of the header; an entry `EncryptedPackage` means encrypted, else `OldWorkbook`. Anything else is `Text`, but with an `.xlsx` or `.xlsm` name the error is `NotAWorkbook`. `XlsxFormatException` is `NotAWorkbook` (its wording names Strict Open XML as one cause), `XlsxLimitException` and the size problems of `CsvFormatException` are `TooLarge`.

- [ ] **Step 1:** Failing tests: `EveryRefusedKindHasItsOwnReason` (small files made in the test: OLE with and without `EncryptedPackage`, `workbook.bin`, `mimetype`, UTF-16 and UTF-32 with and without mark, binary bytes, a cut ZIP); `AWorkbookNamedCsvOpensAsAWorkbook`; `AFileOpenAlreadyIsShownNotOpenedTwice`; `SeveralFailuresGiveOneCard`; `OnlyAMissingFileLeavesTheRecentList`; `ClosingATabWhileItReadsRaisesNothingLater`; `AReadThatFailsLaterShowsOneCardAndKeepsTheRows`; `ADroppedFileOpens`; `AFileFromASecondStartOpensHere`; `StartGivesWayToAnArrivingDocument`; `ErrorTextsHoldTheFileNameAndNoContent`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement after Write's `OpenFlow` and `WriteWorkspace`. **Step 4:** Pass.
- [ ] **Step 5:** Commit `feat(sheets): open CSV and XLSX files in tabs`.

### Task 11: Keys, pointer and links

**Files:** Create `src/Raffica.Sheets/Grid/{GridView.Keys,GridView.Pointer}.cs`. Modify `SheetsWindow.Commands.cs`. Test: `Grid/{GridKeysTests,GridPointerInputTests}.cs`, `Commands/LinkTests.cs`.

**Interfaces:** Consumes `GridNavigator.Move`, `GridPointer`, `GridHit.At(LastFrame, point)`, `GridScroll.Reveal`. Produces `event Action<Hyperlink>? LinkRequested` on `GridView`; `Hyperlink? LinkAt(CellRef cell)`.

Keys: arrows, Home, End, PageUp, PageDown, Enter, Tab with Shift; Ctrl with arrows, Home, End; Ctrl+Space, Shift+Space, Ctrl+A. On macOS ⌘ with arrows, Home, End and A; column select stays ⌃Space (⌘Space is reserved). Ctrl+Tab stays the document switch, F6 leaves the grid. AltGr is text, never a command. After a key or drag the active cell is revealed, except after selecting whole rows, columns or the sheet. A drag past the edge scrolls every 50 ms until release, Esc, lost capture or deactivation.

- [ ] **Step 1:** Failing tests: `ControlDownGoesToTheEndOfTheDataAndScrollsThere`, `SelectingAColumnDoesNotScroll`, `PageDownMovesByTheRowsInView`, `ADragOverTheEdgeScrollsAndExtends`, `ADragEndsWhenTheCaptureIsLost`, `AltGrDoesNotRunACommand`, `EveryKeyOfTheMacKeepsAwayFromTheReservedList`, `APlainClickOnALinkOnlySelects`, `AControlClickAsksWithTheAddress` (`LinkCard` shown, nothing opened before "Open"), `ALinkInsideTheWorkbookGoesThere`, `ALinkThatIsNoWebOrMailAddressIsRefusedWithAReason` (`file:`, `javascript:`).
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement. **Step 4:** Pass.
- [ ] **Step 5:** Commit `feat(sheets): navigate with keys and pointer`.

### Task 12: Formula bar, name box, status bar, announcement

**Files:** Create `src/Raffica.Sheets/Bars/{FormulaBar,NameBoxTarget}.cs`, `Grid/{GridView.Announce,CellAnnouncer}.cs`, `SheetsWindow.Status.cs`. Test: `Bars/{FormulaBarTests,NameBoxTargetTests}.cs`, `Grid/CellAnnouncerTests.cs`, `StatusTests.cs`.

**Interfaces (Produces):**
```csharp
internal readonly record struct GoToTarget(int Sheet, CellRange Range);
internal static class NameBoxTarget { public static GoToTarget? Parse(string text, WorkbookOutline outline, int activeSheet); }
    // "b12", "A1:C5", "Sheet2!A1", "'It''s'!$A$1", a defined name or a table; a name counts only when its formula is one plain range. Ignores case.
internal static class CellAnnouncer { public static string Describe(GridSheet sheet, CellStyles styles, GridSelection before, GridSelection after, bool hasFormula); }
```
The formula bar shows the formula with `=`, else the full value as Excel's does (a number unrounded, a date as a date); while a formula is fetched the bar is empty and its help text says that it is loading. It has one line; line breaks are shown as spaces. The announcement: address, shown value ("empty", "loading"), "formula" when there is one, the number format's kind when it is a date or percentage; for a range its corners and size; at most 500 characters, never half a surrogate pair. Status bar: count, sum, average, minimum and maximum; hidden for a single cell; with an error in the selection the count alone, as in Excel; calculated on the pool 100 ms after the last change, an older run cancelled. The zoom item uses `ZoomSteps`.

- [ ] **Step 1:** Failing tests: `NameBoxTargetTests` for each form above plus `"XFE1"`, `"A0"`, `"Missing!A1"`, a name with a formula (null each); `F5FocusesTheNameBoxAndEnterGoesThere`, `EscapeGivesTheFocusBackToTheGrid`, `ATargetOnAHiddenSheetIsRefusedWithAReason`, `TheFormulaBarShowsTheFormulaOfTheActiveCell`, `ALateFormulaOfAnotherCellIsDropped`, `TheStatusBarShowsWhatExcelShows` (the three cases of `Docs/sheets-excel-check.md`, "The status bar": 7 / 10.5 / 63), `OneErrorLeavesTheCountAlone`, `AColumnOfAMillionRowsDoesNotBlockTheUiThread`, `AMoveIsAnnouncedOnce`, `ScrollingAnnouncesNothing`, `StartupCreatesNoAnnouncer`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement. **Step 4:** Pass.
- [ ] **Step 5:** Commit `feat(sheets): formula bar, name box and selection statistics`.

### Task 13: The fix bar and notes

**Files:** Create `src/Raffica.Sheets/Bars/{FixBar,FixBarText,SheetNotes}.cs`. Modify `Documents/{SheetPage,SheetsTab}`, `Commands/SheetsCommandRules.cs`. Test: `Bars/{FixBarTests,FixBarTextTests,SheetNotesTests}.cs`.

**Interfaces (Produces):**
```csharp
internal static class FixBarText { public static string Of(CsvDetails csv); }
internal sealed class FixBar : UserControl { public void Show(CsvDetails csv, int activeColumn); public event Action<char>? SeparatorChosen, DecimalMarkChosen; public event Action<ColumnType>? TypeChosen; public event Action? Closed; }
internal static class SheetNotes { public static IReadOnlyList<string> Of(SheetEntry sheet, SheetScene scene); }
```
The sentence, in English: "UTF-8, separated by semicolons, decimal comma. 4 of 9 columns have a type, 5 are text." Then, where they apply: "12 rows were not loaded: a sheet holds 1,048,576." · "Some bytes are not UTF-8 and are shown as �." · "Read as Windows-1252, because the file is not UTF-8." While the rest is read: "Still reading." in place of the column counts. An empty column counts as neither. Beside it three selects: separator, decimal mark (the one equal to the separator is off, with its reason), and the type of the active cell's column, named by its letter. After a type change: "Column C: 998 values converted, 2 left as text." The bar shows for every CSV, can be closed, and comes back with `csv.bar`; no focus is taken when it appears.

`SheetNotes` (a bar that can be closed, for XLSX): colour rules not applied (count from `ConditionalRules.SkippedRules`), and right-to-left sheets shown left to right.

- [ ] **Step 1:** Failing tests: `TheSentenceSaysWhatWasDetected` (English and German, singular and plural), `AnEmptyFileAHeaderAloneAndOneColumnHaveAProperSentence`, `RowsBehindTheLastOneOfASheetAreCounted` (`MaxRows` lowered through a seam), `AnotherSeparatorReadsTheFileAgainAndKeepsTheRow`, `AnotherSeparatorDuringTheReadLeavesNoRowOfTheOldOne`, `AFileThatIsGoneKeepsWhatIsShown` (re-read fails: card, old state, select back to the old value), `ATypeChangeShowsHowManyStayedText`, `TheTypeFollowsTheActiveColumn`, `TheChoicesAreOffWithAReasonForAWorkbookFile`, `TheBarOfOneTabIsNotTheBarOfAnother`, `ASkippedRuleIsSaidOnce`, `TheOpenedCsvStaysClean`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement. **Step 4:** Pass.
- [ ] **Step 5:** Commit `feat(sheets): the fix bar of a text file`.

### Task 14: Sheet tabs and the navigator

**Files:** Create `src/Raffica.Sheets/Bars/SheetTabStrip.cs`, `Panes/{NavigatorPane,NavigatorRows}.cs`, `SheetsWindow.Sides.cs`. Test: `Bars/SheetTabStripTests.cs`, `Panes/{NavigatorRowsTests,NavigatorPaneTests}.cs`.

**Interfaces (Produces):**
```csharp
internal sealed class SheetTabStrip : UserControl { public void Show(IReadOnlyList<SheetEntry> sheets, int active); public event Action<int>? SheetChosen; }
internal enum NavigatorGroup { Sheets, Names, Tables, Drawings, Hidden, ExternalLinks }
internal sealed record NavigatorRow(NavigatorGroup Group, string Text, string? Detail, GoToTarget? Target);
internal static class NavigatorRows { public static IReadOnlyList<NavigatorRow> Of(WorkbookOutline outline); }
```
Tabs: visible sheets in file order, one Tab stop, Left, Right, Home and End between them, scroll buttons when they do not fit, automation `TabList`; Ctrl+PageUp and Ctrl+PageDown switch and stop at the ends. A chart sheet has a tab; choosing it shows "Charts are not shown yet." in the sheet's place. Navigator (left side index, `Pane` with `IPaneSheet`): groups with rows only; a row with a target goes there; hidden sheets and hidden names stand under Hidden without a target; the model has no chart names, so Drawings lists the sheets that hold some, and External links is a count with the words "never fetched". Until the outline is complete a last line says that reading goes on. More than 1,000 names show the first 1,000 and a count.

- [ ] **Step 1:** Failing tests: `HiddenSheetsHaveNoTab`, `EachSheetKeepsItsPosition`, `TheSheetKeysStopAtTheEnds`, `AChartSheetSaysThatItIsNotShown`, `AWorkbookWithoutASheetOfCellsShowsANote`, `ThreeHundredSheetsStayReachable`, `ARowOfANameSelectsItsRange`, `HiddenSheetsAreListedAndCannotBeOpened`, `ExternalLinksAreCountedAndNeverFetched`, `RowsAreNotRebuiltWhileThePaneIsClosed`, `TheNavigatorIsNotMadeBeforeItIsShown`, `TheTabsHaveShortNamesInBothLanguages`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement. **Step 4:** Pass.
- [ ] **Step 5:** Commit `feat(sheets): sheet tabs and the navigator`.

### Task 15: macOS menu, measurement switches, start work

**Files:** Create `src/Raffica.Sheets/Platform/MacOS/SheetsMacMenu.cs`, `Measurement.cs`. Modify `App.axaml.cs`, `SheetsOptions.cs`, `SheetsWindow.axaml.cs` (`IMeasuredWindow`). Test: `Platform/SheetsMacMenuTests.cs`, `MeasurementTests.cs`, `StartupTests.cs`.

**Interfaces:** Consumes `MeasurementRun` (Task 6). Switches `--measure-startup`, `--measure-second <file>`, `--measure-scroll`, `--measure-memory`; each needs `--settings-file` and a file. The first page is the first painted frame with cells. No limits here: 5.2.3 sets them.

- [ ] **Step 1:** Failing tests: `EveryCommandIsInTheMenuOnce`, `TheMenuShowsTheShortcutOfTheCatalog`, `TheMenuBelongsToTheWindow`; `EachSwitchPrintsItsLine` (create the run in `WindowFixture.BeforeShow`), `AMeasurementNeedsASettingsFile`; `StartupCreatesNoNavigatorStatisticsLinkOrPickerWork`, `TheRibbonBandWaitsForTheFirstFrame` (`deferRibbon`, one second at the latest).
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement. **Step 4:** Pass.
- [ ] **Step 5:** Commit `feat(sheets): menu bar and measurement runs`.

### Task 16: The look, the documents and the pull request

**Files:** Create `Docs/sheets-app-look.md`. Modify `Docs/DECISIONS.md`, `CLAUDE.md` (a section "Sheets app (M5.2b)"), `Docs/roadmap.json`, `Docs/ROADMAP.md`. No `CHANGELOG.md` entry: the app ships with 5.10.

- [ ] **Step 1:** Native AOT publish on the Windows PC, no IL warning. `sheets-corpus generate --large --out <dir>`; open the 1,000,000-row CSV in the app: the fix bar and the first rows stand while the rest is read. Evidence: a picture of the app window and ten `--measure-startup` runs on that file (median recorded, not judged).
- [ ] **Step 2:** Look with real input (mouse, keys, UI Automation) at the nine rows of `spikes/sheets/grid/CHECKLIST.md` plus Start, fix bar, navigator, name box, a link, German: on the Windows PC at its present scaling; on hosted Ubuntu under X11 at 100, 125 and 150 percent (`AVALONIA_GLOBAL_SCALE_FACTOR`, proven by the pixel size of the window); on `macos-15` and `macos-15-intel` at the scaling of the runner. The hosted runs use a throwaway branch with a push trigger, never merged. Only the app window is captured.
- [ ] **Step 3:** 125 and 150 percent on Windows need the display setting of the owner's PC. Do not change it without the owner's yes; ask once, with the offer to set it back afterwards. Without a yes it stays an open owner gate. macOS has no 125 or 150 percent; say so in the record.
- [ ] **Step 4:** Write what was seen, per system and scaling, into `Docs/sheets-app-look.md` (who looked, date, commit; differences and what was fixed). Fix what is a bug, with a test.
- [ ] **Step 5:** Decision "Raffica Sheets: the app (M5.2b)": the calls, what the look found, known limits. `CLAUDE.md`: where things are, the rules (worker, scenes, never the model on the UI thread), pitfalls. Scope changes, if any, in the roadmap.
- [ ] **Step 6:** `dotnet build Raffica.slnx -c Release`; the full test run of `CLAUDE.md` with `RAFFICA_REQUIRE_OCR=1`; `dotnet format Raffica.slnx --verify-no-changes`; `dotnet run tools/roadmap.cs -- check`. Tick tasks and criteria with their evidence; a criterion that waits for the owner stays open and is named.
- [ ] **Step 7:** Commit `docs(sheets): the Sheets app (milestone 5.2b)`; pull request to `dev`; the CI must be green on all systems. Look at the time of the build jobs (limit 60 minutes): if the new publish steps bring one near it, give Sheets a job of its own.
