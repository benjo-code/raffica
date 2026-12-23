# Sheets: Model and XLSX Round Trip (Milestone 5.1) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A workbook can be opened, changed in the model and saved, with every part Sheets does not understand kept; a CSV can be read into the same model.

**Architecture:** Three UI-free libraries: `Raffica.Sheets.Model` (copy-on-write column-block cell store, workbook, styles, formulas, unknown content), `Raffica.Sheets.Xlsx` (scan and limits, span reader over `System.IO.Packaging`, writer that rewrites only changed parts at zip level, save guard) and `Raffica.Sheets.Csv`. A corpus tool proves the round trip, scripts ask Excel, a headless bench judges the first screen.

**Tech Stack:** .NET 10, Native AOT, `XmlReader`/`XmlWriter`, `System.IO.Compression`, `System.IO.Packaging` (through `DocumentFormat.OpenXml` 3.5.1), xunit.v3, PowerShell with Excel COM.

**Spec:** `Docs/superpowers/specs/2026-12-23-raffica-sheets-design.md` (sections 4, 5, 6 and row 5.1 of section 7). Evidence and origin of algorithms: `spikes/sheets/` (read it, never reference or copy it unchanged).

## Global Constraints

- The libraries reference no Avalonia type. Model references nothing; Csv references Model only; Xlsx references Model, Core and the SDK package only.
- Spike code never becomes product code: what is kept is rewritten with tests.
- Format limits: 1,048,576 rows, 16,384 columns, 32,767 characters a cell, 8,192 characters a formula, 64 levels of nesting. Over a limit: a typed refusal, never a cut copy (the one exception: CSV rows, see Task 8).
- Never recalculate; the cached `<v>` values are the values. Never write `appName="xl"`.
- Every part a save does not rewrite is byte-identical (decompressed), in the same zip order, and so are relationships and content types Sheets did not understand. The only part a save removes is `xl/calcChain.xml`.
- No network, no process, no file read named by a document; external relationships are never fetched.
- Exception messages, logs and tool output hold a kind, a part name, a sheet and a cell address, never cell text, formula text or a sheet name from a user file (use the sheet index).
- No committed file holds personal data (user name, machine path); test data is synthetic or from a public source under an allowed licence.
- Code, comments and docs in English. No suppressed warnings. LF line endings (the Write tool makes CRLF on Windows: convert before commit).
- Build `dotnet build Raffica.slnx -c Release`; format `dotnet format Raffica.slnx --verify-no-changes`; test one class with `--filter-class "*Name"` and check the count (a filter that matches nothing is silent).

**Out of scope (later milestones):** creating a package without a source file and adding, removing or renaming sheets (5.3, "Save as XLSX, new workbook"), insert and delete of rows and columns (5.3), any formula evaluation, the CSV fix bar and re-typing (5.2), Save as CSV (5.4), the fuzzer (5.9), any UI.

**Calls of this plan** (record them in `Docs/DECISIONS.md`, Task 11):
1. The CSV reader is its own project `Raffica.Sheets.Csv`.
2. New texts are saved as inline strings, so the shared-string part is never rewritten.
3. Without an engine, every save after a changed value or formula sets `fullCalcOnLoad="1"` (`CachedValuesAreCurrent` is the switch 5.3 sets).
4. A rewritten `workbook.xml` has no `fileVersion` element.
5. A sheet that is not fully read cannot be changed.
6. `-5` in an all-number CSV column is a number (it prints back exactly); it is never a formula.
7. Package limits (Task 4): a sheet part may inflate to 2 GiB, the 1,000,000-row test sheet alone is 596 MB.

## Review Focus

1. **An input cell changed in a file Excel saved, with dependent formulas:** Excel must show the recalculated result, not the stale cache (Excel trusts its own cache). Test in Task 6, script in Task 10.
2. **A rewritten sheet whose kept XML uses prefixes declared on the root** (`x14ac:`, `mc:Ignorable`, `xr:`): the output must stay well-formed and `mc:Ignorable` must name only declared prefixes, or Excel asks to repair. Task 6.
3. **Overwriting the master of a shared formula, or a cell inside an array formula:** followers keep their own formula; a part of an array is refused. Task 3.
4. **Cell text with CR, control characters or a literal `_x000D_`** (multi-line CSV comments): OOXML `_xHHHH_` escaping both ways, so the text comes back character for character. Tasks 5 and 6.
5. **Saving while sheets are unread, or after another program changed the file:** unread sheets stay byte-identical; the changed original is refused. Tasks 6 and 7.

## File Structure

```
src/Raffica.Sheets.Model/   Cells/ (CellRef, CellRange, CellValue, StringPool, CellStore, CellSnapshot)
                            Workbook.cs, Worksheet.cs, SheetParts.cs, StyleTable.cs, TrackedList.cs, UnknownContent.cs
                            Formulas/ (CellFormula, FormulaTable, FormulaShift), WorkbookComparer.cs
src/Raffica.Sheets.Xlsx/    XlsxFile.cs (+ .Save.cs), XlsxLimits.cs, XlsxExceptions.cs, PackageScan.cs, PackageIndex.cs,
                            LimitedReader.cs, SchemaOrder.cs, Names.cs, XmlText.cs
                            Reading/ (WorkbookReader, StylesReader, SharedStrings, SheetReader(+.Cells,.Elements), TableReader)
                            Writing/ (PackageWriter, SheetWriter, WorkbookWriter, StylesWriter, TableWriter, SaveGuard)
src/Raffica.Sheets.Csv/     CsvFile.cs, CsvSniffer.cs, CsvRecords.cs, ColumnTyper.cs, CsvExceptions.cs
tests/Raffica.Sheets.Tests/ one folder per area; Support/XlsxBuilder.cs, TempFolder.cs
bench/sheets-corpus/        the corpus tool and generator (AssemblyName sheets-corpus)
bench/sheets-bench/         the headless bench (AssemblyName sheets-bench)
testdata/sheets-corpus/     corpus.json, README.md, licenses/, <id>/<id>.xlsx|.xlsm|.csv
tools/                      excel-common.ps1, excel-open-check.ps1, excel-make-specimens.ps1
```

---

### Task 1: Projects, guard tests and the cell store

**Files:**
- Create: the three `src/Raffica.Sheets.*` projects (`IsAotCompatible`), `tests/Raffica.Sheets.Tests` (csproj as `Raffica.Write.Tests`), `Cells/*.cs`
- Modify: `Raffica.slnx`
- Test: `tests/Raffica.Sheets.Tests/ProjectGuardTests.cs`, `Model/CellStoreTests.cs`

**Interfaces (Produces, namespace `Raffica.Sheets.Model`):**
```csharp
readonly record struct CellRef(int Row, int Col)        // zero-based; static bool TryParse(ReadOnlySpan<char> a1, out CellRef r); string ToString() -> "B3"; const int MaxRows = 1_048_576, MaxColumns = 16_384
readonly record struct CellRange(CellRef First, CellRef Last) // TryParse("A1:C4" or "A1"), Contains(CellRef), ToString()
enum CellKind : byte { Empty, Number, Text, Bool, Error }
enum CellError : byte { None, Null, Div0, Value, Ref, Name, Num, NA, Spill, Calc }
readonly record struct CellValue(CellKind Kind, double Number, string? Text, CellError Error)  // static Num, Str, Bool, Err; default = Empty
readonly record struct PooledText(string Text, string? RichXml, int SharedIndex)   // SharedIndex -1 = not from the file's table
sealed class StringPool { int Count; PooledText this[int id]; int Intern(string text); int AddShared(int sharedIndex, string text, string? richXml); }
sealed class CellStore(StringPool strings) {
  int RowCount, ColumnCount; long Revision, FormulaRevision;
  CellValue Get(int row, int col); void Set(int row, int col, in CellValue value); void SetTextId(int row, int col, int id); int TextId(int row, int col);
  int Style(int row, int col); void SetStyle(int row, int col, int style);
  int Formula(int row, int col); void SetFormula(int row, int col, int id);       // -1 = none
  void Read(int row, int col, int rows, int cols, Span<CellValue> into);          // row-major
  IEnumerable<CellRef> CellsInRowOrder();                                          // every cell with a value, style or formula
  CellSnapshot Snapshot();                                                          // Get, Style, Formula, Read; immutable
}
```
Blocks are 1,024 rows with arrays allocated only for the kinds they hold; columns and blocks carry a generation, `Snapshot()` copies the column array only and the next write to a shared column or block clones it first. `StringPool` is append-only in chunks (never reallocated), one writer, any number of readers. `InternalsVisibleTo` Model → Xlsx, Csv, tests (the readers write blocks directly). The mutators of `CellStore` (`Set`, `SetTextId`, `SetStyle`, `SetFormula`) are `internal`: outside the libraries a cell changes only through `Worksheet` (Task 2).

- [ ] **Step 1: Guard tests** (model: `tests/Raffica.Write.Tests/ProjectGuardTests.cs`): `ModelReferencesNoRafficaAssembly`, `CsvReferencesOnlyModel`, `XlsxReferencesOnlyModelAndCore`, `NoSheetsLibraryReferencesAvalonia`, `OnlyTestsAndBenchReferenceTheSheetsLibraries` (csproj scan), `AllSheetsLibrariesAreAotCompatible` (`IsTrimmable` metadata), `NoSheetsProjectCreatesNetworkOrProcessTypes` (source scan over `src/Raffica.Sheets*`, the Write regex, empty allow list) with a planted-type control. Reference assertions on Xlsx and Csv allow an absent Model reference until code uses it.
- [ ] **Step 2: Store tests**
```csharp
[Fact] void ValuesOfEveryKindReadBack()                 // Set/Get for number, text, bool, error; Set(default) empties
[Fact] void TheLastCellOfTheSheetIsStored()             // (1_048_575, 16_383); (1_048_576, 0) throws ArgumentOutOfRangeException
[Fact] void ASnapshotDoesNotSeeLaterWrites()            // value, style and formula id, same block and a new column
[Fact] void ASnapshotReadWhileAnotherThreadWritesStaysConsistent() // 10,000 writes, reader always sees the old values
[Fact] void FormulaRevisionMovesOnlyWithFormulas()      // Set value: Revision++, FormulaRevision same
[Fact] void CellsInRowOrderAreRowThenColumn()
[Theory] void A1RoundTrips(string a1)                   // A1, Z1, AA10, XFD1048576; rejects XFE1, A0, A1048577
```
- [ ] **Step 3:** Run `dotnet test tests/Raffica.Sheets.Tests -c Release`; expect build failure (types missing).
- [ ] **Step 4:** Implement. **Step 5:** tests pass, format clean.
- [ ] **Step 6: Commit** `feat(sheets): model projects, guard and copy-on-write cell store`

---

### Task 2: Workbook model, styles, unknown content and comparer

**Files:** Create `Workbook.cs`, `Worksheet.cs`, `SheetParts.cs`, `StyleTable.cs`, `TrackedList.cs`, `UnknownContent.cs`, `WorkbookComparer.cs`, `Formulas/CellFormula.cs`, `Formulas/FormulaTable.cs`; Test `Model/WorkbookModelTests.cs`, `Model/StyleTableTests.cs`, `Model/WorkbookComparerTests.cs`

**Interfaces (Produces):**
```csharp
sealed class Workbook { StringPool Strings; StyleTable Styles; IReadOnlyList<Worksheet> Sheets; TrackedList<DefinedName> Names;
  int ActiveSheet; bool Date1904; CalcSettings Calc; UnknownContent Unknown; bool IsTruncated; long Revision;
  Worksheet AddSheet(string name);   // used by the readers
}
sealed class Worksheet { int Index; string Name; bool IsLoaded; long Revision; CellStore Cells; FormulaTable Formulas;
  SortedDictionary-like RowInfos, TrackedList<ColumnInfo> Columns, TrackedList<CellRange> Merges, TrackedList<ConditionalFormat> ConditionalFormats,
  TrackedList<DataValidation> Validations, TrackedList<Hyperlink> Hyperlinks, TrackedList<SheetTable> Tables, SheetView View,
  IDictionary<CellRef, CellExtra> Extras, UnknownContent Unknown;
  void SetRow(int row, RowInfo? info); void SetStyle(CellRef at, int style);
}
sealed record DefinedName(string Name, int? SheetIndex, string Formula, bool Hidden, IReadOnlyList<RawAttribute> OtherAttributes)
sealed record CalcSettings(bool Manual, bool FullCalcOnLoad, IReadOnlyList<RawAttribute> OtherAttributes)
sealed record RowInfo(double? Height, bool CustomHeight, bool Hidden, int? Style, int OutlineLevel, bool Collapsed, IReadOnlyList<RawAttribute> OtherAttributes)
sealed record ColumnInfo(int Min, int Max, double? Width, bool CustomWidth, bool Hidden, int Style, IReadOnlyList<RawAttribute> OtherAttributes)
sealed record SheetView(int FrozenRows, int FrozenColumns, int ZoomPercent, bool ShowGridLines, bool RightToLeft, string? Xml)
sealed record ConditionalFormat(IReadOnlyList<CellRange> Ranges, IReadOnlyList<ConditionalRule> Rules)
sealed record ConditionalRule(string Type, int Priority, int? DxfId, bool StopIfTrue, string? Operator, IReadOnlyList<string> Formulas, IReadOnlyList<RawAttribute> OtherAttributes, string? ChildXml)  // colorScale, dataBar, iconSet, extLst
sealed record DataValidation(IReadOnlyList<CellRange> Ranges, string Type, string? Operator, string? Formula1, string? Formula2, IReadOnlyList<RawAttribute> OtherAttributes)
sealed record Hyperlink(CellRange Range, string? Target, string? Location, string? Display, string? Tooltip)
sealed record SheetTable(int Id, string Name, CellRange Range, bool HasHeader, bool HasTotals, IReadOnlyList<string> Columns, string? StyleName, string Xml)
sealed record CellExtra(string? CellMetadata /*cm*/, string? ValueMetadata /*vm*/, bool Phonetic, string? RawType, string? RawValue, string? ChildXml)
readonly record struct RawAttribute(string Prefix, string LocalName, string Namespace, string Value)
sealed record UnknownElement(string LocalName, string Xml)
sealed class UnknownContent { TrackedList<UnknownElement> Elements; TrackedList<RawAttribute> RootAttributes; }   // root namespace declarations included
sealed class StyleTable {  // append-only: an index once given never changes
  IReadOnlyList<CellFormat> CellFormats; IReadOnlyList<StyleEntry> Fonts, Fills, Borders, Differentials; IReadOnlyDictionary<int,string> NumberFormats; long Revision;
  int AddNumberFormat(string code); int AddCellFormat(CellFormat format); int AddFont(string xml); int AddFill(string xml); int AddBorder(string xml); int AddDifferential(string xml);
}
sealed record CellFormat(int NumberFormatId, int FontId, int FillId, int BorderId, int ParentId, string Xml)
sealed record StyleEntry(string Xml)
enum FormulaKind { Normal, Shared, Array, DataTable }
sealed record CellFormula(FormulaKind Kind, string Text, CellRef Anchor, CellRange? Range, IReadOnlyList<RawAttribute> OtherAttributes)
sealed class FormulaTable { int Count; CellFormula this[int id]; int Add(CellFormula formula); }
static class WorkbookComparer { IReadOnlyList<string> Differences(Workbook expected, Workbook actual, int limit = 20); }  // "sheet 1 B3: value"
```
Every public change (`TrackedList`, `SetRow`, `SetStyle`, `Extras`, and `SetValue`/`SetFormula` of Task 3) raises the sheet's `Revision` and throws `InvalidOperationException` while `IsLoaded` is false. Readers fill a sheet through `internal` members that do neither, then set `IsLoaded` and call `internal void MarkClean()`. `Worksheet.IsDirty` and `FormulasChanged` compare with that mark; `Workbook.IsDirty` does the same for names, calc settings and the active sheet, and `StyleTable.IsDirty` for styles. `Workbook.AddSheet` gives a loaded sheet. `AddNumberFormat` returns the existing id for an equal code, custom ids start at 164.

- [ ] **Step 1: Tests**
```csharp
[Fact] void ChangingAnyPartOfASheetRaisesItsRevision()   // one assertion per collection, row, style, extra
[Fact] void ASheetThatIsNotLoadedRefusesEveryChange()
[Fact] void AnEqualNumberFormatCodeGivesTheSameId()
[Fact] void StyleIndicesNeverMove()
[Theory] void TheComparerNamesEveryKindOfDifference(Action<Workbook> change) // value, kind, style, formula text, row height, column width, merge, name, CF, validation, hyperlink, table, view, unknown element, active sheet, date1904
[Fact] void ComparerOutputHoldsNoCellTextOrSheetName()
```
- [ ] **Step 2:** fail. **Step 3:** implement. **Step 4:** pass.
- [ ] **Step 5: Commit** `feat(sheets): workbook model, styles and comparer`

---

### Task 3: Formulas, shared groups and editing a cell

**Files:** Create `Formulas/FormulaShift.cs`; Modify `Worksheet.cs`, `FormulaTable.cs`; Test `Model/FormulaShiftTests.cs`, `Model/CellEditingTests.cs`

**Interfaces (Produces):**
```csharp
static class FormulaShift { string Shift(string formula, int rows, int cols); }   // relative references only; a reference pushed off the sheet becomes #REF!
FormulaTable.TextAt(int id, CellRef at) -> string                                  // shared: shifted from the anchor
enum CellChange { Changed, PartOfArray }
Worksheet.SetValue(CellRef at, in CellValue value) -> CellChange                   // removes a formula and cm/vm extras
Worksheet.SetFormula(CellRef at, string text) -> CellChange                        // Normal formula, value becomes Empty
Worksheet.FormulaText(CellRef at) -> string?
Workbook.ChangedCells -> bool                                                      // a value or formula changed by these two since the last MarkClean()
Workbook.MarkClean()                                                               // readers and savers call it
```

- [ ] **Step 1: Tests** (shift cases from `spikes/sheets/engine/Engine.Common/FormulaShift.cs` behaviour)
```csharp
[Theory] void ShiftsRelativeParts(string f, int dr, int dc, string expected)
// ("A1+$B$2", 1, 1, "B2+$B$2"), ("$A1", 2, 3, "$A3"), ("SUM(A:B)", 0, 1, "SUM(B:C)"), ("SUM(1:2)", 3, 0, "SUM(4:5)"),
// ("'My Sheet'!A1:C3", 1, 0, "'My Sheet'!A2:C4"), ("\"A1\"&A1", 1, 0, "\"A1\"&A2"), ("LOG10(A1)", 1, 0, "LOG10(A2)"),
// ("Table1[Col]+A1", 1, 0, "Table1[Col]+A2"), ("A1", -1, 0, "#REF!"), ("Name1+A1", 1, 0, "Name1+A2"), ("_xlfn.XLOOKUP(A1,B:B,C:C)", 1, 0, "_xlfn.XLOOKUP(A2,B:B,C:C)")
[Fact] void OverwritingASharedMasterGivesEveryFollowerItsOwnText()
[Fact] void OverwritingAFollowerLeavesTheGroup()
[Fact] void ACellInsideAnArrayRangeIsRefusedAndNothingChanges()
[Fact] void SettingTheArrayAnchorRemovesTheArrayAndItsMetadata()
[Fact] void FormulaRevisionMovesWhenAFormulaIsAddedOrRemoved()
```
- [ ] **Step 2:** fail. **Step 3:** implement (`Shift` is a tokenizer: strings and quoted sheet names are skipped; a name followed by `(` or `[` is no reference). **Step 4:** pass.
- [ ] **Step 5: Commit** `feat(sheets): shared formulas and cell editing`

---

### Task 4: Package scan, limits and the limited XML reader

**Files:** Create in Xlsx: `XlsxLimits.cs`, `XlsxExceptions.cs`, `PackageScan.cs`, `LimitedReader.cs`, `PackageIndex.cs`, `Names.cs`; tests `Xlsx/PackageScanTests.cs`, `Support/XlsxBuilder.cs`
**Model:** `src/Raffica.Write.Docx/Limits/*` and `Xml/LimitedReader.cs` (adapt, do not share: spec section 4).

**Interfaces (Produces):**
```csharp
public sealed record XlsxLimits(int MaxEntries = 10_000, long MaxPartBytes = 2 GiB, long MaxTotalBytes = 4 GiB, int MaxRatio = 1000,
  long RatioFloorBytes = 1 MiB, int MaxXmlDepth = 256, int MaxSharedStrings = 8_000_000, long MaxCells = 50_000_000)  // static Default
public enum XlsxLimitKind { Entries, PartSize, TotalSize, Ratio, Names, Depth, SharedStrings, Cells, Row, Column, CellText, FormulaLength, FormulaDepth }
public sealed class XlsxLimitException(XlsxLimitKind kind, string partName) : Exception
public sealed class XlsxFormatException : Exception          // not a package, no workbook, Strict OOXML, encrypted (OLE signature D0 CF 11 E0), bad XML
internal static class PackageScan { void Check(ReadOnlySpan<byte> file, XlsxLimits limits); }
internal sealed class PackageIndex : IDisposable   // Workbook part, sheets (name, part, visibility) in order, active tab, shared strings, styles, calcChain
internal XmlReader CreateReader(Stream part, string partName, NameTable names, XlsxLimits limits)   // DTD prohibited, depth limit
```
`XlsxBuilder` (tests): builds a package from part strings with sensible defaults (`new XlsxBuilder().Sheet(sheetDataXml, before: "", after: "").Styles(xml).SharedStrings("a","b").Part(name, content, contentType, relFrom).Build() -> byte[]`).

- [ ] **Step 1: Tests:** `AZipBombIsRefusedByItsRatio`, `TooManyEntriesAreRefused`, `ADuplicateOrDotDotNameIsRefused`, `AnEncryptedWorkbookIsRefusedAsSuch`, `ABinaryFileIsNotAPackage`, `AStrictWorkbookIsRefused`, `ADeeplyNestedPartIsRefused`, `ADtdIsRefused`, `ALimitMessageHoldsOnlyKindAndPartName`, `AMissingSheetPartIsAFormatError`.
- [ ] **Step 2:** fail. **Step 3:** implement. **Step 4:** pass.
- [ ] **Step 5: Commit** `feat(sheets): XLSX package scan and limits`

---

### Task 5: The span reader

**Files:** Create `XlsxFile.cs`, `XmlText.cs`, `Reading/*`; Test `Xlsx/ReaderCellTests.cs`, `Xlsx/ReaderElementTests.cs`, `Xlsx/ReaderLimitTests.cs`
**Origin:** `spikes/sheets/reading/Xlsx/SpanXlsxReader.cs` and `XlsxBook.cs` (atomized names compared by reference, `XmlReader.Value` not `ReadValueChunk`: the spike's optimisation round; lazy shared strings).

**Interfaces (Produces):**
```csharp
public sealed class XlsxFile : IDisposable {
  static XlsxFile Open(string path, XlsxLimits? limits = null);   // reads the whole file into memory (shared read), stamps it first
  static XlsxFile Open(ReadOnlyMemory<byte> file, XlsxLimits? limits = null);
  Workbook Workbook { get; } string? Path { get; } bool IsComplete { get; }
  void ReadRows(Worksheet sheet, int stopRow);                    // resumable; rows with index < stopRow
  void ReadSheet(Worksheet sheet, CancellationToken token = default);
  void ReadAll(CancellationToken token = default);                // every sheet, rest of shared strings
}
internal static class XmlText { string Unescape(string s); string Escape(string s); }   // OOXML _xHHHH_
```
`Open` reads workbook, names, calc settings and styles; no sheet cell. A sheet becomes `IsLoaded` only when its part is read to the end, including the elements after `sheetData` (merges, CF, validation, hyperlinks, table parts, unknown elements). Elements before `sheetData` (view, columns) are there after the first `ReadRows`. A finished read leaves the sheet clean. Every non-canonical cell type or value (`t="d"`, an unknown error text, a number that does not parse) goes into `CellExtra.RawType`/`RawValue`. A shared follower whose master is missing keeps its value only. A shared-string index past the table is `XlsxFormatException`. Rows and cells without `r` count on from the previous one.

- [ ] **Step 1: Tests** (all with `XlsxBuilder`)
```csharp
// cells
EveryCellTypeIsRead()            // n, s, str, inlineStr, b, e, d; <v/> with t="str" is ""
RichSharedStringsKeepTheirRunsAndPhoneticTextIsNotPartOfTheText()
EscapedCharactersAreDecoded()    // "_x000D_" -> "\r", "_x005F_x000D_" -> literal "_x000D_"
SharedArrayAndDynamicFormulasAreRead()   // cm="1", t="array" ref, FormulaText of a follower is shifted
RowsAndCellsWithoutReferencesCountOn()
TheFirstRowsAreReadAloneAndTheRestLater()  // ReadRows(sheet, 101): IsLoaded false, only the strings needed are in the pool
// elements
ViewColumnsRowsMergesAreRead(), ConditionalFormatsAndValidationsAreRead(), HyperlinksResolveTheirRelationship(),
TablesAreReadFromTheirParts(), DefinedNamesCalcSettingsAndDate1904AreRead(), UnknownElementsAndRootNamespacesAreKept(),
AnEmptySheetDataAndAPrefixedMainNamespaceAreRead()
// limits
ARowOrColumnPastTheSheetIsRefused(), ACellTextOver32767IsRefused(), AFormulaOver8192OrNestedOver64IsRefused(),
TooManyCellsAreRefused(), ADimensionThatClaimsAHugeSheetAllocatesNothing(), ASharedStringCountThatLiesAllocatesNothing()
```
- [ ] **Step 2:** fail. **Step 3:** implement. **Step 4:** pass.
- [ ] **Step 5: Commit** `feat(sheets): XLSX span reader`

---

### Task 6: The writer

**Files:** Create `SchemaOrder.cs`, `XlsxFile.Save.cs`, `Writing/*` (without `SaveGuard`); Test `Xlsx/WriterTests.cs`, `Xlsx/RoundTripTests.cs`, `Xlsx/CalcChainTests.cs`

**Interfaces (Produces):**
```csharp
public sealed record XlsxSaveOptions(bool OverwriteChangedOriginal = false, bool CachedValuesAreCurrent = false, bool RewriteAll = false)
public sealed record XlsxSaveReport(IReadOnlyList<string> Rewritten, IReadOnlyList<string> Removed, bool FullCalcOnLoad)
public Task<XlsxSaveReport> XlsxFile.SaveAsync(string path, XlsxSaveOptions? options = null, CancellationToken token = default)
internal static class SchemaOrder { static readonly string[] Worksheet, Workbook, StyleSheet; }  // child order of ECMA-376
internal static class PackageWriter { void Write(ReadOnlyMemory<byte> source, Stream target, IReadOnlyDictionary<string, Action<Stream>> replace, IReadOnlySet<string> remove); }
```
Rules:
- A sheet part is rewritten only when the sheet `IsDirty` (or `RewriteAll`): root with its kept namespace declarations and attributes, then every child in `SchemaOrder.Worksheet`, known ones from the model, unknown ones in their slot; `dimension` is computed. Rows are written in order with `r`; values numbers as `R`, text from the shared table as `t="s"`, other text as `t="inlineStr"`, a formula's text result as `t="str"`; shared groups as master `ref`+`si` and followers `si`.
- `workbook.xml` is rewritten only when names, calc settings or the active sheet changed, a flag must be set, or `RewriteAll`; without `fileVersion`.
- `styles.xml` is rewritten only when `StyleTable.IsDirty` (or `RewriteAll`): old entries from their kept XML, new ones appended, `count` updated.
- A table part is rewritten only when its `SheetTable` changed. Hyperlinks to new external targets add a relationship; no relationship is ever rewritten or dropped.
- `FullCalcOnLoad` = the file already had it, or (`Workbook.ChangedCells` and not `CachedValuesAreCurrent`).
- `xl/calcChain.xml`, its relationship and its content-type override are removed when any sheet has `FormulasChanged`.
- `RewriteAll` calls `ReadAll` first; a changed sheet is always loaded (Task 2).
- `SaveAsync` writes to a temporary file and moves it (Task 7 adds the checks); after a successful save over the opened file the source bytes, stamp and clean marks are the new ones.

- [ ] **Step 1: Tests**
```csharp
ASaveWithoutAChangeRewritesNothingAndEveryEntryIsByteIdentical()
ChangingOneCellRewritesOnlyItsSheetAndTheWorkbook()          // workbook.xml because of fullCalcOnLoad
RewriteAllGivesAnEqualModel()                                // a builder file with every feature; WorkbookComparer: no differences
EveryModelChangeSurvivesSaveAndReopen(Action<Workbook>)      // value, formula, style appended, row height, column width, merge, name, CF, validation, hyperlink, active sheet
TextWithCrControlCharactersAndLiteralEscapesComesBack()      // "a\r\nb", "\u0001", "_x000D_", leading and trailing spaces, "<&>"
KeptXmlWithRootPrefixesStaysWellFormed()                     // x14ac:dyDescent on rows, mc:Ignorable="x14ac xr", extLst; strict XmlDocument load
UnknownPartsRelationshipsAndCmSurvive()                      // drawing, comments, namedSheetView relationship, metadata.xml
ChildrenAreWrittenInSchemaOrder()                            // a code-added merge and CF on a sheet that had neither
ARemovedFormulaDropsCalcChainItsRelationshipAndContentType()
AChangedValueKeepsCalcChainAndSetsFullCalcOnLoad()
CachedValuesAreCurrentLeavesTheFlagUnset()
ARewrittenWorkbookHasNoFileVersion()
UnreadSheetsStayByteIdentical()                              // three sheets, change the first, read none of the others
```
- [ ] **Step 2:** fail. **Step 3:** implement (stream sheet parts, never build a part as one string). **Step 4:** pass.
- [ ] **Step 5: Commit** `feat(sheets): XLSX writer that rewrites only changed parts`

---

### Task 7: Save guard and atomic replace

**Files:** Create `Writing/SaveGuard.cs`; Modify `XlsxFile.Save.cs`, `XlsxExceptions.cs`; Test `Xlsx/SaveGuardTests.cs`
**Model:** `src/Raffica.Write.Docx/DocxFile.cs` (save), `PartComparer.cs`; reuse `Raffica.Core.Saving.AtomicFile`, `FileStamp`, `SaveFailureException`.

**Interfaces (Produces):**
```csharp
public enum XlsxSaveProblem { PartsChanged, ModelNotReadable }
public sealed class XlsxSaveException(XlsxSaveProblem problem, string partName) : Exception
// internal test seams on XlsxFile: Action<string>? BeforeReplace; Func<string, Stream, Stream>? WrapPartWrite; Action<string>? AfterPackageWritten
```
Before the replace the guard checks the temporary file: every entry not in `Rewritten` or `Removed` equals the source byte for byte and keeps its order; every internal relationship target exists and every part has a content type; every rewritten part reads back and `WorkbookComparer` finds no difference for it. A save over the opened file (links resolved) with another `FileStamp` or a gone file is `SaveFailureException(OriginalChanged)` before anything is written, unless `OverwriteChangedOriginal`. A read-only target is refused; a failed or cancelled save leaves the target as it was and no temporary file.

- [ ] **Step 1: Tests:** `ACorruptedUntouchedPartStopsTheSave` (seam), `ADroppedRelationshipStopsTheSave`, `ASheetThatReadsBackDifferentlyStopsTheSave`, `AChangedOriginalIsRefusedAndOverwrittenOnlyWhenAsked`, `ASaveToAnotherPathKeepsTheStampOfTheOriginal`, `AFailedSaveLeavesTargetAndFolderUntouched`, `ACancelledSaveLeavesNoTemporaryFile`, `AReadOnlyTargetIsRefused`, `ASaveThroughALinkWritesTheTarget` (skip with reason where links cannot be made), `ASecondSaveStartsFromTheFirst`.
- [ ] **Step 2:** fail. **Step 3:** implement. **Step 4:** pass.
- [ ] **Step 5: Commit** `feat(sheets): XLSX save guard and atomic replace`

---

### Task 8: The CSV reader

**Files:** Create `Raffica.Sheets.Csv/*`; Test `Csv/SnifferTests.cs`, `Csv/RecordTests.cs`, `Csv/TyperTests.cs`, `Csv/ImportTests.cs`
**Origin:** `spikes/sheets/reading/Csv/*` (all four files; same rules, rewritten to fill the model).

**Interfaces (Produces, namespace `Raffica.Sheets.Csv`):**
```csharp
public enum ColumnType : byte { Empty, Text, Number, Date, Bool }
public enum DateStyle : byte { None, Iso, German }
public sealed record CsvFormat(Encoding Encoding, char Separator, char Quote, char DecimalMark, CsvEncodingKind Kind, int BomLength, bool Provisional)
public sealed record CsvOptions(int FirstRows = 100, int ChunkBytes = 0, int MaxRows = CellRef.MaxRows)
public sealed record CsvColumn(ColumnType Type, DateStyle Style)
public sealed record CsvImport(Workbook Workbook, CsvFormat Format, IReadOnlyList<CsvColumn> Columns, bool Complete, long RowsNotLoaded, bool FellBackToWindows1252)
public enum CsvProblem { Binary, Utf16, Utf32, TooManyColumns, CellTooLong, RecordTooLong }
public sealed class CsvFormatException(CsvProblem problem) : Exception
public sealed class CsvFile : IDisposable { static CsvFile Open(string path, CsvOptions? options = null); CsvImport ReadFirstScreen(); CsvImport ReadRest(CancellationToken token = default); }
```
One sheet named after nothing in the file (`Sheet1`), marked loaded and clean. A typed number column has General format; a date column has a column style `yyyy-mm-dd` or `dd.mm.yyyy`; the header row is never typed; a cell starting with `=`, `+`, `-`, `@` never becomes a formula. A record over 16 MiB is `RecordTooLong` (the buffer never grows past it). More than `MaxRows` records: the first `MaxRows` load, `RowsNotLoaded` counts the rest, `Workbook.IsTruncated` is true.

- [ ] **Step 1: Tests:** sniffer cases of spike check 1 (`README.md` of `spikes/sheets/reading`, "The checks"); typer:
```csharp
[Theory] void StaysText(string v)   // "0443","1.10","1-2","3.4.10","+5","1e3","1234567890123456","12,5 " (space),"1E400","31.02.2026","1900-02-01","true"
[Theory] void Types(string v, ColumnType t)  // "-5" Number, "0" Number, "2026-03-14" Date, "21.12.2026" Date, "TRUE" Bool
EveryCellPrintsBackAsWritten()      // generated file: quotes, multi-line, umlauts, emoji; 4 KiB chunks and default give the same workbook
AStrayQuoteFallsBackToSequential(), AnAsciiHeadWithLater1252BytesIsReread()
NoCellBecomesAFormula(), RowsPastTheLimitAreCountedAndTheWorkbookMarkedTruncated()   // MaxRows = 10
ARecordThatNeverEndsIsRefused(), ACellOver32767IsRefused(), MoreThan16384ColumnsAreRefused(), AnEmptyFileAndAHeaderOnlyFileOpen()
```
- [ ] **Step 2:** fail. **Step 3:** implement. **Step 4:** pass.
- [ ] **Step 5: Commit** `feat(sheets): CSV reader with the one conversion rule`

---

### Task 9: The corpus, its generator and its tool

**Files:** Create `bench/sheets-corpus/*` (model: `bench/write-corpus` `Program.cs`, `CorpusManifest.cs`, `CorpusCheck.cs`, `CorpusRun.cs`, `CorpusTable.cs`), `testdata/sheets-corpus/*`, `Docs/sheets-corpus.md` (generated); Modify `Raffica.slnx`, `.gitattributes` (`*.xlsx binary`, `*.xlsm binary`, `testdata/sheets-corpus/**/*.csv -text`); Test `Corpus/CorpusToolTests.cs`, `Corpus/CorpusRoundTripTests.cs`

**Interfaces:** verbs, all with `--root`, exit 0 ok, 1 findings, 2 usage:
```
check | run [--out csv] | add <file> --id --source --license --license-file | compare <a.xlsx> <b.xlsx> | table --out md
generate --out <dir> [--large]                    # deterministic (seed 4242, FNV-1a, fixed time stamps)
edit --in <xlsx> --out <xlsx> --set <sheetIndex>!<A1>=<number> | --clear-formula <sheetIndex>!<A1> [--keep-calc-chain]   # for the Excel scripts; --keep-calc-chain is the negative control (internal seam)
```
`run` columns: `id,opens,saves,unloadedIdentical,rewriteEqual,ms`. `saves`: a plain save; `unloadedIdentical`: after `RewriteAll` every part not rewritten is byte-identical; `rewriteEqual`: the rewritten file reads back with no `WorkbookComparer` difference. `.csv` entries: opens and every cell prints back.

Required feature tags: `values, shared-strings, rich-text, inline-strings, formulas, shared-formulas, array-formulas, dynamic-arrays, styles, number-formats, merged-cells, frozen-panes, column-widths, conditional-formats, data-validation, defined-names, tables, hyperlinks, comments, pictures, charts, pivot-tables, date1904, macros, calc-chain, csv`.

Files: generated ones for every tag the generator can write; public `.xlsx` from Apache POI `test-data/spreadsheet` (Apache-2.0) and the Open XML SDK test assets (MIT), each pinned to a commit, licence read per file, anything with third-party-looking content or personal data left out (rule of `testdata/write-corpus/README.md`; each file ≤ 1 MB, corpus ≤ 15 MB). `--large` writes `firewall-1m.csv` and `formulas-1m.xlsx` in the spike's shapes (`spikes/sheets/testdata/README.md`) into `artifacts/`, never committed.

- [ ] **Step 1: Tests:** `TheGeneratorGivesTheSameBytesTwice`, `TheCommittedGeneratedFilesEqualTheGenerators`, `CheckReportsAHashMismatchAnUnlistedFileABadLicenceAndAnUncoveredFeature`, `AddRefusesAnExistingIdAndAnUnlistedLicence`, `EveryCorpusFileOpensSavesKeepsUntouchedPartsAndRewritesEqually` (theory over the manifest), `ToolOutputHoldsNoCellText`.
- [ ] **Step 2:** fail. **Step 3:** implement; add the files.
- [ ] **Step 4:** `dotnet run --project bench/sheets-corpus -c Release -- check --root testdata/sheets-corpus` and `-- run --root testdata/sheets-corpus` exit 0; every finding is fixed in the library with a test in its own task's test class, never by dropping the file.
- [ ] **Step 5: Commit** `feat(sheets): XLSX corpus, generator and corpus tool`

---

### Task 10: Ask Excel (Windows PC)

**Files:** Create `tools/excel-common.ps1`, `tools/excel-open-check.ps1` (origin: `spikes/sheets/excel/`, same house rules: own hidden instance, refuse a running Excel, never kill), `tools/excel-make-specimens.ps1`, `Docs/sheets-excel-check.md`; corpus entries `excel-*`

**Interfaces:**
```
pwsh tools/excel-open-check.ps1 <files...> [-Expect 'Sheet1!B2=6', ...]    # exit code = failures; values compared with Value2
pwsh tools/excel-make-specimens.ps1 -Out C:\Users\Public\raffica-specimens  # excel-formulas (calcChain, shared, array), excel-formats (CF, validation, table, names, merges, freeze), excel-arrays (XLOOKUP/FILTER spill)
```
The specimen script sets the author properties to `Raffica`, saves under `C:\Users\Public` (workbook.xml records the folder), and fails when any part contains `$env:USERNAME` or `$env:COMPUTERNAME`.

- [ ] **Step 1:** Write the scripts; run the specimen script; add the three files with `sheets-corpus add` (licence GPL-3.0-or-later); `check` and `run` pass.
- [ ] **Step 2:** For every corpus `.xlsx`/`.xlsm`, save once plain and once with `RewriteAll` into a temp folder (`sheets-corpus run --keep <dir>`: add this option) and run `excel-open-check.ps1` on all of them. Expected: `failed: 0`. A repair is a bug: fix with a test, rerun.
- [ ] **Step 3:** calcChain: `edit --clear-formula` on `excel-formulas`, open check passes; with `--keep-calc-chain` the open check **fails** (the control). Stale cache: `edit --set` an input, open check with `-Expect` of the dependent's recalculated value passes.
- [ ] **Step 4:** Record commands, Excel build, counts and results in `Docs/sheets-excel-check.md`.
- [ ] **Step 5: Commit** `test(sheets): Excel checks of saved files`

---

### Task 11: Bench, CI, measure target and records

**Files:** Create `bench/sheets-bench/*`; Modify `Raffica.slnx`, `.github/workflows/ci.yml`, `.github/workflows/measure.yml`, `Docs/DECISIONS.md`, `CLAUDE.md`, `Docs/roadmap.json` + `Docs/ROADMAP.md`

**Interfaces:**
```
sheets-bench first-screen --file <xlsx|csv>          # one sample: opens, reads rows < 101, prints one line
sheets-bench run --data <dir> --runs 10 --warmup 2 --machine <label> --commit <sha> --out <csv> [--check]
```
`run` refuses a JIT build (`JitInfo.GetCompiledMethodCount() > 0`, see the reading spike README) with exit 2. Rows: `first-screen` of both large files (process start to the child's line, judged ≤ 100 ms), `span-over-raw` of the whole `formulas-1m.xlsx` (judged ≤ 2.0; the raw pass is a bare `Read()` loop in the bench), `viewport` of 5,000 values (judged ≤ 2 ms), and whole-file read and save times with working set (recorded). `--check` exits 1 on a judged miss.

- [ ] **Step 1:** Implement the bench; on Windows publish AOT and run it on `generate --large` output; expected exit 0, record the figures.
- [ ] **Step 2:** `ci.yml`: publish `sheets-corpus` and `sheets-bench` with Native AOT on Linux, Windows and both macOS architectures, fail on `IL[23][0-9]{3}` in the log (copy the Write corpus tool steps), run `check` and `run` of the published corpus tool. CI judges no time.
- [ ] **Step 3:** `measure.yml`: add target `sheets` (publish the two tools, `generate --large`, `sheets-bench run --check`, upload the CSV), following the target `write`'s steps.
- [ ] **Step 4:** Full proof: `dotnet build Raffica.slnx -c Release`, `dotnet test Raffica.slnx -c Release --no-build --max-parallel-test-modules 1` (with the OCR setup of `CLAUDE.md`), `dotnet format Raffica.slnx --verify-no-changes`, `dotnet run tools/roadmap.cs -- check`. Record the counts.
- [ ] **Step 5:** `Docs/DECISIONS.md` entry "Raffica Sheets: model and XLSX layer (M5.1)" (the seven calls, limits, known limits); `CLAUDE.md` section "Sheets library (M5.1)" (where, save rule, pitfalls); tick roadmap tasks and the criteria proven so far with evidence. No CHANGELOG entry (nothing a user can see).
- [ ] **Step 6: Commit** `ci(sheets): bench, AOT proof and measure target; records`
- [ ] **Step 7:** PR to `dev`; after CI is green and merged, `gh workflow run measure.yml --ref dev -f platform=linux -f target=sheets -f note="linux-hp-probook"` (mains power; `measure.yml` builds only `dev`/`main`). Read `machine.txt` before judging, then tick the first-screen criterion in a follow-up docs PR and set 5.1 `done`; an offline laptop leaves it as an open owner gate.

---

## Coverage

| Roadmap item | Task |
|---|---|
| UI-free model | 1, 2, 3 |
| Span reader, writer, save guard, scan and limits | 4, 5, 6, 7 |
| CSV reader | 8 |
| Corpus, tool, project guard | 1, 9 |
| Every corpus file opens and saves, unloaded parts identical | 9 |
| A model change saved and read again gives the same model | 6 |
| Excel opens every saved corpus file | 10 |
| `calcChain.xml` dropped, Excel opens after a removed formula | 6, 10 |
| First-screen limits, headless bench, Linux laptop | 11 |
| AOT publish without IL warnings | 11 |
