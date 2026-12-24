# Sheets: The Grid Library (Milestone 5.2a) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A UI-free library can draw any sheet of the model as Excel users expect it (number formats, styles, merges, overflow, frozen panes, colour rules, selection), fast enough to scroll a million rows.

**Architecture:** The reading thread captures an immutable `GridSheet` from the model. `FrameBuilder` turns a `GridSheet`, a viewport and a selection into an immutable `GridFrame` with shaped text; `GridPainter` draws a frame on any `SKCanvas` and reads nothing else. Number formats are rendered by the new `Raffica.Sheets.Engine`; the fonts move from Write's layout library into the shared `Raffica.Fonts`.

**Tech Stack:** .NET 10, Native AOT, SkiaSharp, HarfBuzzSharp, xunit.v3, PowerShell with Excel COM.

**Spec:** `Docs/superpowers/specs/2026-12-23-raffica-sheets-design.md` (sections 4, 5, 6 and row 5.2 of section 7). Evidence: `spikes/sheets/grid/` (read it, never reference or copy it unchanged); decision "Raffica Sheets: the grid (M5)".

## Global Constraints

- No Avalonia type in `Raffica.Fonts`, `Raffica.Sheets.Engine` or `Raffica.Sheets.Grid`. References: Fonts: none of Raffica; Engine: `Sheets.Model` only; Grid: `Sheets.Model`, `Sheets.Engine`, `Fonts`. All three `IsAotCompatible`.
- Spike code never becomes product code.
- Sheets libraries create no network or process type (`ProjectGuardTests.NoSheetsProjectCreatesNetworkOrProcessTypes`).
- Format limits: 1,048,576 rows, 16,384 columns, 32,767 characters a cell, 8,192 characters a formula.
- Never recalculate: cached values are shown. **Never a wrong value or colour:** what is not read yet is "loading"; a rule that cannot be calculated is not applied and is counted.
- A hostile but readable file must not throw out of `FrameBuilder.Build` or `GridPainter.Paint`, and the cost of a frame depends on what is visible, not on the size of the file.
- Scroll limit: frame cost p95 ≤ 16 ms, p99 ≤ 25 ms (binding: Linux laptop on mains).
- Exception messages, logs and tool output never hold cell text, formula text or a sheet name from a user file.
- No committed file holds personal data. Code, comments, docs in English. No suppressed warnings, no loosened test or limit. LF line endings (convert what the Write tool made).
- Build `dotnet build Raffica.slnx -c Release`; format `dotnet format Raffica.slnx --verify-no-changes`; one class with `--filter-class "*Name"` and check the count.

**Out of scope:** the app, the Avalonia view, scrollbars, wheel and thumb input, sheet tabs, navigator, CSV fix bar, screen-reader announcement (5.2b); app budgets and `measure.yml` app target (5.2c); editing and the formula engine (5.3); creating or editing rules (5.4); the full number-format oracle (5.6); charts and drawings (5.7; no placeholder here, the model does not hold them).

**Calls of this plan** (record in `Docs/DECISIONS.md`, Task 14):
1. The Avalonia grid view belongs to 5.2b; 5.2a ends at `SKCanvas`.
2. Fonts move to `Raffica.Fonts`; Grid references it (not in the spec's library split).
3. The theme is read into the model (`Workbook.Theme`), read-only.
4. Colour rules of the type `expression`, and `cellIs` rules whose operand is not a constant, are not applied and are counted (owner, 2026-12-24).
5. The number-format renderer handles the built-in formats and common custom codes; an unsupported code shows the General form (owner, 2026-12-24).

## Review Focus

1. **Hidden rows or columns (size 0), and frozen panes larger than the window:** nothing is drawn for hidden ones, they do not block overflow, scrolling and navigation skip them, nothing divides by zero. Tasks 6, 8, 12.
2. **A merge over the whole sheet, or 100,000 merges:** a frame still costs what is visible. Task 8.
3. **A cell of 32,767 characters, with line breaks, emoji with variation selectors, or Hebrew:** shaped only as far as it can show, no tofu box for an installed glyph, no exception. Tasks 7, 8.
4. **A strange format code** (five sections, 8,000 characters, unclosed quote, `[$€-407]`, a negative date): General or `####`, never an exception. Tasks 2, 3.
5. **The first screen of a large file:** rows beyond the loaded ones show as loading, and duplicate or top-10 rules colour nothing until the sheet is complete. Tasks 8, 9.

## File Structure

```
src/Raffica.Fonts/                FontCatalog, FontFace, ISystemFonts, SkiaSystemFonts, Carlito and Caladea (moved)
src/Raffica.Sheets.Model/         + WorkbookTheme.cs
src/Raffica.Sheets.Xlsx/          + Reading/ThemeReader.cs
src/Raffica.Sheets.Engine/Formats/  NumberFormat.cs (parse), NumberRenderer.cs, DateRenderer.cs, GeneralFormat.cs, BuiltInFormats.cs
src/Raffica.Sheets.Grid/
    Styles/    CellLook.cs, CellStyles.cs, ColorResolver.cs
    Layout/    GridSheet.cs, AxisIndex.cs, GridGeometry.cs, FrameBuilder.cs, GridFrame.cs
    Text/      TextShaper.cs, ShapedText.cs
    Rules/     ConditionalRules.cs, RuleStatistics.cs, Operand.cs
    Drawing/   GridPainter.cs, GridPalette.cs, IconShapes.cs
    Input/     GridSelection.cs, GridNavigator.cs, GridScroll.cs, GridHit.cs, SelectionStats.cs
tests/Raffica.Sheets.Tests/       Formats/, Grid/
testdata/sheets-formats/          cases.tsv, excel.tsv, README.md
tools/excel-format-probe.ps1
bench/sheets-bench/               + Scroll.cs, Render.cs
```

---

### Task 1: Move the fonts into `Raffica.Fonts`

**Files:**
- Create: `src/Raffica.Fonts/Raffica.Fonts.csproj` (SkiaSharp, HarfBuzzSharp, `AllowUnsafeBlocks`)
- Move (`git mv`): `src/Raffica.Write.Layout/Fonts/*` → `src/Raffica.Fonts/`
- Modify: `Raffica.slnx`; `Raffica.Write.Layout.csproj` (ProjectReference, drop the font `EmbeddedResource` items); every user of `FontCatalog`, `FontFace`, `ISystemFonts` in `src/`, `tests/`, `bench/` (a `<Using Include="Raffica.Fonts" />` per project that needs it); `tests/Raffica.Write.Tests/ProjectGuardTests.cs`
- Test: `tests/Raffica.Write.Tests/Layout/FontCatalogTests.cs` (stays), `ProjectGuardTests.cs`

**Interfaces (Produces, namespace `Raffica.Fonts`):** `FontCatalog`, `FontFace`, `ISystemFonts` with their present members; resources named `Raffica.Fonts.<family>-<style>.ttf`; new:
```csharp
// ISystemFonts
FontFace? MatchCharacter(int codepoint, bool bold, bool italic) => null;
// FontCatalog: a face that has the codepoint, else null; cached per (codepoint, bold, italic); never throws
public FontFace? ResolveFallback(int codepoint, bool bold, bool italic);
```
`SkiaSystemFonts.MatchCharacter` uses `SKFontManager.Default.MatchCharacter`.

- [ ] **Step 1:** Add `FontCatalogTests.AFallbackFaceComesFromTheSystemAndIsCached`: with a fake `ISystemFonts`, two calls for U+1F600 ask the source once and give the same instance; a source that throws gives null. Add the guard `FontsReferenceNoRafficaAssembly` (assembly and csproj), and let `LayoutReferencesOnlyModelAmongRafficaAssemblies` allow `Raffica.Fonts`.
- [ ] **Step 2:** Run the Write tests; the new ones fail to compile.
- [ ] **Step 3:** `git mv`, rename namespace and `ResourcePrefix`, add the references. Search the repo for the old paths `Raffica.Write.Layout/Fonts` and `Raffica.Write.Layout.Fonts.` (tools, workflows, `third-party`, SOURCES files) and update each.
- [ ] **Step 4:** `dotnet build Raffica.slnx -c Release`; then `dotnet test tests/Raffica.Write.Tests -c Release` and `dotnet test tests/Raffica.Write.App.Tests -c Release`: all pass, with the same test counts plus the new ones. `dotnet run tools/licenses.cs selftest` passes.
- [ ] **Step 5:** Commit `refactor: move the shared fonts into Raffica.Fonts`.

### Task 2: Number formats: numbers and the General form

**Files:**
- Create: `src/Raffica.Sheets.Engine/` (csproj; `Formats/NumberFormat.cs`, `NumberRenderer.cs`, `GeneralFormat.cs`, `BuiltInFormats.cs`), `tools/excel-format-probe.ps1`, `testdata/sheets-formats/{cases.tsv,excel.tsv,README.md}`
- Modify: `Raffica.slnx`; `tests/Raffica.Sheets.Tests/ProjectGuardTests.cs` (Engine in `s_libraries` with an exact reference test; `OnlyTestsAndBenchReferenceTheSheetsLibraries` allows Engine and Grid as referencing projects in `src`), the tests' csproj
- Test: `tests/Raffica.Sheets.Tests/Formats/NumberFormatTests.cs`, `ExcelAgreementTests.cs`

**Interfaces (Produces, namespace `Raffica.Sheets.Engine.Formats`):**
```csharp
public readonly record struct FormatContext(bool Date1904, CultureInfo Culture, int GeneralWidth = 11);
public readonly record struct FormattedValue(string Text, uint? Color, int FillAt, char FillChar, bool IsOverflow);
    // FillAt: index in Text where FillChar is repeated to fill the column, -1 for none. IsOverflow: only "####" can show it.
public sealed class NumberFormat
{
    public static NumberFormat General { get; }
    public static NumberFormat Parse(string code);      // never throws; an unsupported code behaves as General
    public bool IsSupported { get; }
    public bool IsDate { get; }
    public FormattedValue Format(in CellValue value, in FormatContext context);
}
public static class BuiltInFormats { public static string? CodeOf(int id, CultureInfo culture); }
```

Rules: codes are read in their file form (`.` decimal, `,` thousands); the output uses the culture's separators. Up to four sections; `[Red]`-style colours and `[Color n]` (1 to 56); conditions `[>=100]`; `0 # ?`, thousands and scaling commas, `%`, `E+`, fractions, literals, `"..."`, `\x`, `_x` (one space), `*x` (fill). Booleans are `TRUE`/`FALSE`, errors their Excel text. `BuiltInFormats`: ids 0 to 4, 9 to 22, 37 to 40, 45 to 49 per ECMA-376; 14 and 22 use the culture's short date; 5 to 8 and 41 to 44 for en-US and de-DE, else null.

- [ ] **Step 1: Write the failing tests** (context en-US unless named):
```csharp
[Theory]
[InlineData("General", 1234.5, "1234.5")]
[InlineData("General", 123456789012.0, "1.23457E+11")]
[InlineData("General", 0.1, "0.1")]
[InlineData("#,##0.00", -1234.5, "-1,234.50")]
[InlineData("0%", 0.125, "13%")]
[InlineData("#,##0;[Red](#,##0)", -5, "(5)")]     // and Color is red
[InlineData("# ??/??", 0.3, "  3/10")]
[InlineData("0.00E+00", 12345, "1.23E+04")]
public void FormatsAsExcel(string code, double value, string expected);
// de-DE: "#,##0.00" of 1234.5 gives "1.234,50"
public void AnUnsupportedOrBrokenCodeShowsTheGeneralForm(); // "0;0;0;0;0", "\"open", new string('0', 8000): IsSupported false, no throw
public void GeneralShrinksToTheWidthGiven();               // 3.14159265 with GeneralWidth 4 gives "3.14"; 123456 with 4 gives IsOverflow
```
- [ ] **Step 2:** Run `--filter-class "*NumberFormatTests"`: fails to build.
- [ ] **Step 3:** Implement. Parse once into section tokens; `Format` allocates only the result string. Round half away from zero on the decimal form of the value (15 significant digits), not on the binary double.
- [ ] **Step 4:** Write the probe script: for each line `value<TAB>code<TAB>date1904` of `cases.tsv` it sets `Range.NumberFormat` and `Value2` in a column of width 60 and writes the line plus `Range.Text` to `excel.tsv`, with `UseSystemSeparators=false`, decimal `.`, thousands `,`, restoring the settings afterwards; it uses `excel-common.ps1` and prints counts only. Write about 150 synthetic cases: every built-in id above, every construct of the rules, halves, negatives, zero, very large and very small.
- [ ] **Step 5:** `pwsh tools/excel-format-probe.ps1` (needs Excel on the Windows PC; if unavailable, stop and tell the user). Add `ExcelAgreementTests.EveryProbedCaseEqualsExcel`: reads `excel.tsv`, formats each case, collects all differences and asserts the list is empty. Fix the renderer until it is; a case Sheets does not support is removed only by listing it with its reason in `testdata/sheets-formats/README.md`.
- [ ] **Step 6:** Tests and format pass; commit `feat(sheets): number formats for numbers`.

### Task 3: Number formats: dates, times and text

**Files:** Create `Formats/DateRenderer.cs`; modify `NumberFormat.cs`, `cases.tsv`, `excel.tsv`. Test: `Formats/DateFormatTests.cs`.

**Interfaces:** the `NumberFormat` of Task 2 (`IsDate` true for date and time codes).

Rules: `y yy yyyy m mm mmm mmmm mmmmm d dd ddd dddd h hh s ss .0 AM/PM A/P [h] [m] [s]`; `m` after `h` or before `s` is minutes; `[$-409]` picks the language of names, `[$€-407]` is the literal `€`; `@` and a fourth section format texts. 1900 system with the fictitious 29 February 1900 (serial 60); 1904 system; a negative serial or one past 31.12.9999 gives `IsOverflow`.

- [ ] **Step 1:** Failing tests:
```csharp
[InlineData("yyyy-mm-dd", 45000, "2023-03-15")]
[InlineData("d-mmm-yy", 60, "29-Feb-00")]
[InlineData("[h]:mm", 1.5, "36:00")]
[InlineData("h:mm AM/PM", 0.75, "6:00 PM")]
public void FormatsDates(string code, double value, string expected);
public void Date1904ShiftsBy1462Days();            // serial 0 under "yyyy-mm-dd" is "1904-01-01"
public void ANegativeDateCannotBeShown();          // IsOverflow
public void TextUsesItsSection();                  // "0;0;0;\"<\"@\">\"" of "a" is "<a>"
```
- [ ] **Step 2:** Run, see them fail.
- [ ] **Step 3:** Implement; own serial-to-date arithmetic (not `DateTime.FromOADate`, which has no serial 60).
- [ ] **Step 4:** Add date cases to `cases.tsv` (name formats with `[$-409]`), rerun the probe, `ExcelAgreementTests` passes.
- [ ] **Step 5:** Commit `feat(sheets): date, time and text formats`.

### Task 4: Read the theme

**Files:** Create `src/Raffica.Sheets.Model/WorkbookTheme.cs`, `src/Raffica.Sheets.Xlsx/Reading/ThemeReader.cs`; modify `Workbook.cs`, `WorkbookComparer.cs`, `Names.cs`, `PackageIndex.cs`, `XlsxFile.cs`. Test: `tests/Raffica.Sheets.Tests/Xlsx/ThemeTests.cs`.

**Interfaces (Produces):**
```csharp
// Colors: 12 ARGB values in theme-index order lt1, dk1, lt2, dk2, accent1..6, hlink, folHlink
public sealed record WorkbookTheme(IReadOnlyList<uint> Colors, string MajorFont, string MinorFont);
public WorkbookTheme? Theme { get; internal set; }   // Workbook; null without a theme part
```

- [ ] **Step 1:** Failing tests with `XlsxBuilder.Part` (relationship type `.../relationships/theme` from the workbook): `TheThemeColoursComeInIndexOrder` (clrScheme lists dk1 first; `Colors[0]` is lt1, `Colors[1]` dk1; `sysClr` uses `lastClr`), `AFileWithoutThemeHasNone`, `ABrokenThemeIsNoReasonToRefuse` (Theme null, the file opens), `TheThemePartIsCopiedByASave` (bytes equal).
- [ ] **Step 2:** Run, see them fail.
- [ ] **Step 3:** Implement through `PackageIndex.CreateReader` (limited reader); `WorkbookComparer` compares `Theme`.
- [ ] **Step 4:** Tests pass; `dotnet run --project bench/sheets-corpus -c Release -- run --root testdata/sheets-corpus` exits 0.
- [ ] **Step 5:** Commit `feat(sheets): read the workbook theme`.

### Task 5: Cell styles

**Files:** Create `src/Raffica.Sheets.Grid/` (csproj) and `Styles/{CellLook,CellStyles,ColorResolver}.cs`; modify `Raffica.slnx`, the guard tests (Grid in `s_libraries` with exact references), the tests' csproj (also `SkiaSharp.NativeAssets.Linux.NoDependencies`, `HarfBuzzSharp.NativeAssets.Linux`). Test: `Grid/CellStylesTests.cs`.

**Interfaces (Produces, namespace `Raffica.Sheets.Grid`):**
```csharp
public enum HAlign { General, Left, Center, Right, Fill, Justify, CenterAcross }
public enum VAlign { Top, Center, Bottom }
public enum BorderStyle { None, Hair, Thin, Medium, Thick, Double, Dotted, Dashed, DashDot, DashDotDot, MediumDashed, MediumDashDot, MediumDashDotDot, SlantDashDot }
public readonly record struct Edge(BorderStyle Style, uint Color);
public readonly record struct CellBorders(Edge Left, Edge Top, Edge Right, Edge Bottom);
public sealed record FontSpec(string Family, double SizePt, bool Bold, bool Italic, bool Underline, bool Strike, uint Color);
public sealed record CellLook(FontSpec Font, uint? Fill, CellBorders Borders, HAlign Horizontal, VAlign Vertical, bool Wrap, int Indent, bool Shrink, NumberFormat Format);
public sealed class CellStyles
{
    public CellStyles(StyleTable styles, WorkbookTheme? theme, CultureInfo culture);
    public CultureInfo Culture { get; }
    public CellLook Default { get; }
    public CellLook Look(int styleIndex);                   // cached; out of range gives Default
    public CellLook WithDifferential(CellLook look, int dxfId);
}
```
Colours: `rgb`; `theme` with `tint` (HSL lightness: negative `L*(1+t)`, else `L*(1-t)+t`); `indexed` with the file's `colors/indexedColors` (in `styles.Unknown.Elements`) over the default 64-colour palette; `auto` is black text and no fill. Pattern fills other than `solid` use the foreground colour blended with the background by the pattern's density; a gradient uses its first stop. Without a styles part: Calibri 11, black.

- [ ] **Step 1:** Failing tests: `AFontWithAThemeColourAndTintResolves` (accent1 `FF4472C4`, tint -0.25 gives `FF2F5597` ±1 a channel), `AnIndexedColourUsesTheFilesPalette`, `ASolidFillUsesTheForegroundColour`, `ADifferentialOverridesOnlyWhatItSays` (dxf with fill only keeps the font), `ACustomNumberFormatIdIsParsed`, `BrokenStyleXmlGivesTheDefault`.
- [ ] **Step 2:** Run, see them fail.
- [ ] **Step 3:** Implement with `XmlReader` (`DtdProcessing.Prohibit`) over each entry's XML, once per index.
- [ ] **Step 4:** Tests pass. **Step 5:** Commit `feat(sheets): cell styles for the grid`.

### Task 6: The captured sheet and the geometry

**Files:** Create `Layout/{GridSheet,AxisIndex,GridGeometry}.cs`. Test: `Grid/{GridSheetTests,AxisIndexTests,GridGeometryTests}.cs`.

**Interfaces (Produces):**
```csharp
public sealed class GridSheet   // immutable; safe on any thread
{
    // Call on the thread that owns the file, between reads. loadedRows: rows with a smaller index were read; int.MaxValue when the sheet is loaded.
    public static GridSheet Capture(Workbook workbook, Worksheet sheet, int loadedRows);
    public CellSnapshot Cells { get; }  public int LoadedRows { get; }  public bool IsComplete { get; }
    public IReadOnlyDictionary<int, RowInfo> Rows { get; }  public IReadOnlyList<ColumnInfo> Columns { get; }
    public IReadOnlyList<CellRange> Merges { get; }  public IReadOnlyList<ConditionalFormat> ConditionalFormats { get; }
    public int FrozenRows { get; }  public int FrozenColumns { get; }  public int ZoomPercent { get; }  public bool ShowGridLines { get; }
    public bool Date1904 { get; }
    public double? DefaultRowHeightPt { get; }  public double? DefaultColumnWidth { get; }  public int BaseColumnWidth { get; }  // from sheetFormatPr
    public int UsedRows { get; }  public int UsedColumns { get; }
    public CellRange? MergeAt(CellRef cell);        // indexed by row band, not a linear scan
}
public sealed class AxisIndex   // sparse prefix sums
{
    public AxisIndex(int count, double defaultSize, IReadOnlyList<(int Index, double Size)> exceptions);  // ascending
    public int Count { get; }  public double Total { get; }
    public double Offset(int index);  public double Size(int index);  public int IndexAt(double offset);   // never a size-0 item; -1 when Count is 0
}
public sealed class GridGeometry
{
    public static GridGeometry Of(GridSheet sheet, double zoom, double maxDigitWidth);
    public AxisIndex Rows { get; }  public AxisIndex Columns { get; }
    public double RowHeaderWidth(int lastVisibleRow);  public double ColumnHeaderHeight { get; }  public double Zoom { get; }
}
```
Sizes in DIP at zoom 1: column `Truncate((256*w + Truncate(128/mdw))/256*mdw)`; default column without `defaultColWidth` is `base*mdw+5` rounded up to a multiple of 8 (64 for mdw 7); row `pt*96/72`, default 15 pt; hidden is 0. The axes count the used range plus 50 rows and 20 columns, clamped to the format limits.

- [ ] **Step 1:** Failing tests: `ColumnWidthsAreExcelsPixels` (stored width 9.140625 gives 64 and 21.42578125 gives 150 at mdw 7), `HiddenRowsAndColumnsHaveNoSize`, `IndexAtNeverAnswersAHiddenItem`, `AMillionRowsNeedNoArray` (allocation of a 1,048,576-item axis with 2 exceptions under 1 KiB), `ACaptureDoesNotChangeWhenTheReaderGoesOn` (`XlsxFile.ReadRows` to 101, capture, `ReadSheet`, the capture still has its rows and `LoadedRows` 101), `ManyMergesAreFoundQuickly` (100,000 merges, 10,000 `MergeAt` calls under 200 ms), `AMergeOfTheWholeSheetIsFound`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement. **Step 4:** Pass.
- [ ] **Step 5:** Commit `feat(sheets): captured sheet and grid geometry`.

### Task 7: Text shaping

**Files:** Create `Text/{TextShaper,ShapedText}.cs`. Test: `Grid/TextShaperTests.cs`.

**Interfaces (Produces):**
```csharp
public sealed class ShapedText { public IReadOnlyList<(SKTextBlob Blob, float X)> Runs { get; }  public float Width { get; }  public float Ascent { get; }  public float Descent { get; }  public bool IsCut { get; } }
public sealed class TextShaper   // one thread
{
    public TextShaper(FontCatalog fonts);
    public ShapedText Shape(ReadOnlySpan<char> text, FontSpec font, float sizePx, float maxWidth);  // stops after the cluster that passes maxWidth
    public float MaxDigitWidth(FontSpec font, float sizePx);
}
```
HarfBuzz per run of one face; a cluster whose glyph is missing is shaped with `FontCatalog.ResolveFallback` of its first code point. Cache keyed by (text, font, size, maxWidth bucket), two generations of 8,192. **Evicted blobs are not disposed** (a frame on the render thread may hold them; the finalizer frees them).

- [ ] **Step 1:** Failing tests: `TheMaxDigitWidthOfCalibri11Is7` (14.667 px), `ALongTextIsShapedOnlyAsFarAsItShows` (32,767 characters, maxWidth 100: `IsCut`, `Width` below 130, 100 such calls under 500 ms), `AMissingGlyphUsesTheFallbackFace` (fake system fonts record the asked code point), `AnEmojiWithVariationSelectorIsOneCluster` (the selector never asks for a fallback alone), `HebrewDoesNotThrow`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement. **Step 4:** Pass.
- [ ] **Step 5:** Commit `feat(sheets): text shaping for the grid`.

### Task 8: Build a frame

**Files:** Create `Layout/{FrameBuilder,GridFrame}.cs`, `Input/GridSelection.cs`. Test: `Grid/FrameBuilderTests.cs`.

**Interfaces (Produces):**
```csharp
public sealed record GridSelection(CellRef Active, CellRef Anchor, IReadOnlyList<CellRange> Others) { public CellRange Primary { get; } public static GridSelection At(CellRef cell); }
public readonly record struct GridViewport(float Width, float Height, double ScrollX, double ScrollY);   // scroll: DIP of the unfrozen part
public enum RegionKind { Body, FrozenRows, FrozenColumns, Corner, ColumnHeaders, RowHeaders, HeaderCorner }
public sealed record CellBox(CellRef Cell, CellRange Merge, SKRect Bounds, SKRect TextClip, string Text, ShapedText? Shaped, CellLook Look, SKPoint TextOrigin, CellDecoration? Decoration, bool IsLoading);
public sealed record GridRegion(RegionKind Kind, SKRect Clip, IReadOnlyList<CellBox> Cells, IReadOnlyList<float> ColumnLines, IReadOnlyList<float> RowLines);
public sealed record GridFrame(IReadOnlyList<GridRegion> Regions, IReadOnlyList<SKRect> SelectionRects, SKRect ActiveRect, float Width, float Height);
public sealed record CellDecoration(double? BarFrom, double? BarTo, uint Color, IconKind? Icon);   // Color of the bar or the icon; filled from Task 10
public enum IconKind { ArrowUp, ArrowRight, ArrowDown, ArrowUpRight, ArrowDownRight, CircleGreen, CircleYellow, CircleRed, CircleBlack, Check, Exclamation, Cross, Flag, Triangle, TriangleDown, Dash, Star, Rating }
public sealed class FrameBuilder
{
    public FrameBuilder(GridSheet sheet, CellStyles styles, GridGeometry geometry, TextShaper shaper, ConditionalRules? rules);
    public GridFrame Build(in GridViewport viewport, GridSelection selection);
}
```
Task 9 writes `ConditionalRules`; until then this task declares it as an empty class and passes `null`. All rectangles are relative to the viewport.

Rules: a cell's style is its own, else its row's, else its column's. Alignment General: numbers right, text left, booleans and errors centred. A number that does not fit: General is shortened (`FormatContext.GeneralWidth` from the column width), else `####` across the cell. Text overflows into empty neighbours (left aligned to the right, right aligned to the left, centred both ways) unless wrapped or merged; a filled cell or a merge stops it, hidden columns do not; at most 256 columns are searched. Without wrap, line breaks show nothing; with wrap, lines break at spaces inside the cell. A merge is one box drawn once, also when its first cell is scrolled out. Rows at and past `LoadedRows` are `IsLoading` with empty text.

- [ ] **Step 1:** Failing tests (build a `Workbook` in code): `NumbersStandRightAndTextLeft`, `TextRunsOverEmptyCellsAndStopsAtAFilledOne` (assert `TextClip.Right`), `ATextStartingLeftOfTheViewStillShows`, `ANumberTooWideShowsHashes`, `AMergeIsOneBoxEvenWhenItsStartIsScrolledOut`, `FrozenRowsAndColumnsStayWhileScrolling`, `FrozenPanesWiderThanTheViewDoNotThrow`, `HiddenColumnsGiveNoBoxes`, `RowsNotLoadedAreLoading`, `AMergeOfTheWholeSheetBuildsOneBox` (under 50 ms), `TheCostDoesNotGrowWithTheSheet` (a 100,000-row and a 100-row sheet allocate within 20 % of each other for the same viewport).
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement; read values with `CellSnapshot.Read` per region, not cell by cell.
- [ ] **Step 4:** Pass. **Step 5:** Commit `feat(sheets): grid frames`.

### Task 9: Colour rules that highlight

**Files:** Create `Rules/{ConditionalRules,RuleStatistics,Operand}.cs`; modify `FrameBuilder.cs`. Test: `Grid/ConditionalRulesTests.cs`.

**Interfaces (Produces):**
```csharp
public sealed class ConditionalRules
{
    public ConditionalRules(GridSheet sheet, CellStyles styles, DateOnly today);
    public int SkippedRules { get; }      // rules that are not applied; the app words this number
    public void Prepare(CancellationToken token);   // statistics of the ranges; pool thread; published atomically
    public CellLook Apply(CellLook look, CellRef cell, in CellValue value, out CellDecoration? decoration);
}
```
Types: `cellIs` (all operators, constant operands: number, quoted text, TRUE/FALSE), `containsText`, `notContainsText`, `beginsWith`, `endsWith`, `containsBlanks`, `notContainsBlanks`, `containsErrors`, `notContainsErrors`, `timePeriod` (by `today` and the workbook's date system), `duplicateValues`, `uniqueValues`, `top10` (rank, percent, bottom), `aboveAverage` (below, equal, stdDev). Lower priority number wins per property; `stopIfTrue` ends the list. Text compares ignore case. The last four types colour nothing until `Prepare` ran on a complete sheet. `expression`, a non-constant operand and an unknown type count in `SkippedRules`.

- [ ] **Step 1:** Failing tests: one `[Theory]` row per type and operator with a value that matches and one that does not, plus `PriorityDecidesAndStopIfTrueEnds`, `AFormulaRuleIsSkippedAndCounted`, `ACellReferenceOperandIsSkipped` (`$A$1`), `DuplicatesColourNothingBeforeTheSheetIsComplete`, `PrepareOfAMillionCellsIsUnderTwoSeconds`, `ARuleOverTheWholeSheetScansOnlyStoredCells`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement; `FrameBuilder` calls `Apply` for visible cells only.
- [ ] **Step 4:** Pass. **Step 5:** Commit `feat(sheets): highlight colour rules`.

### Task 10: Colour scales, data bars and icon sets

**Files:** Modify `Rules/*`, `GridFrame.cs`. Test: `Grid/ScaleRuleTests.cs`.

**Interfaces:** fills `CellDecoration` (Task 8) through `ConditionalRules.Apply` (Task 9).

Parsed from `ConditionalRule.ChildXml`: `colorScale` (2 or 3 `cfvo` of type min, max, num, percent, percentile; linear RGB between the colours), `dataBar` (bar from the minimum, negative values to the left of an axis; `showValue=0` empties the text), `iconSet` (3, 4 and 5 icons, `reverse`, `showValue`, `gte`). The x14 extension is not read. An icon set name that is unknown, or a `cfvo` of type `formula` that is no constant, counts as skipped.

- [ ] **Step 1:** Failing tests: `AThreeColourScaleInterpolates` (values 0, 50, 100 with red, yellow, green give the three colours; 25 gives the midpoint), `ADataBarSpansMinToMax` (`BarFrom` 0, `BarTo` 0.5 for the middle value), `NegativeValuesGoLeftOfTheAxis`, `IconThresholdsRespectGte`, `AFormulaThresholdSkipsTheRule`, `BrokenChildXmlSkipsTheRule`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement. **Step 4:** Pass.
- [ ] **Step 5:** Commit `feat(sheets): colour scales, data bars and icon sets`.

### Task 11: Paint a frame

**Files:** Create `Drawing/{GridPainter,GridPalette,IconShapes}.cs`. Test: `Grid/GridPainterTests.cs`.

**Interfaces (Produces):**
```csharp
public sealed record GridPalette(SKColor Background, SKColor GridLine, SKColor HeaderBackground, SKColor HeaderText, SKColor HeaderSelected, SKColor Selection, SKColor SelectionFill, SKColor FrozenLine, SKColor Loading) { public static GridPalette Light { get; } }
public sealed class GridPainter { public GridPainter(GridPalette palette);  public void Paint(SKCanvas canvas, GridFrame frame, float scale); }
```
Order per region: background, grid lines, fills and data bars, merge covers, borders, text and icons; then selection, frozen dividers, headers. Every line is snapped to whole device pixels (`Math.Round(v*scale, AwayFromZero)`); grid lines are hidden under fills and where text overflows. `Paint` reads only the frame.

- [ ] **Step 1:** Failing pixel tests on an `SKBitmap`: `AFillColoursTheCellAndHidesItsGridLines`, `AGridLineIsOneDevicePixelAt125And150Percent`, `NoGridLinesWhenTheSheetHidesThem`, `TextStaysInsideItsClip`, `BordersDrawTheirColour`, `TheActiveCellHasItsFrame`, `ADataBarFillsItsShare`, `TheHeaderShowsTheSelectedColumn`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement. **Step 4:** Pass.
- [ ] **Step 5:** Commit `feat(sheets): grid painter`.

### Task 12: Navigation, hit testing, scrolling and statistics

**Files:** Create `Input/{GridNavigator,GridScroll,GridHit,SelectionStats}.cs`. Test: `Grid/{NavigationTests,ScrollTests,SelectionStatsTests}.cs`.

**Interfaces (Produces):**
```csharp
public enum NavigationKey { Left, Right, Up, Down, Home, End, PageUp, PageDown, Enter, Tab, SelectColumn, SelectRow, SelectAll }
public static class GridNavigator { public static GridSelection Move(GridSheet sheet, GridSelection selection, NavigationKey key, bool shift, bool control, int pageRows); }
public enum GridHitKind { None, Cell, ColumnHeader, RowHeader, Corner, ColumnEdge, RowEdge }
public readonly record struct GridHit(GridHitKind Kind, CellRef Cell) { public static GridHit At(GridFrame frame, SKPoint point); }
public static class GridScroll
{
    public static (double X, double Y) Clamp(GridGeometry g, GridSheet s, in GridViewport v);
    public static (double X, double Y) Reveal(GridGeometry g, GridSheet s, in GridViewport v, CellRef cell);
    public static (double X, double Y) ZoomAround(GridGeometry from, GridGeometry to, GridSheet s, in GridViewport v, SKPoint point);
}
public sealed record SelectionStats(long Count, long Numbers, double Sum, double? Average, double? Min, double? Max) { public static SelectionStats Of(GridSheet sheet, GridSelection selection, CancellationToken token); }
```
Keys behave as Excel's: `control` with an arrow jumps to the data edge; `Control+Home` is A1 (or the first unfrozen cell), `Control+End` the last used cell; `Shift` extends from the anchor; a selection grows to take in whole merges; hidden rows and columns are skipped. Stats count each cell once across ranges and read only stored cells.

- [ ] **Step 1:** Failing tests: `ControlDownStopsAtTheEndOfTheData`, `ArrowsSkipHiddenRows`, `ArrowsStepOverAMerge`, `ShiftExtendsAndKeepsTheAnchor`, `ControlEndGoesToTheLastUsedCell`, `RevealScrollsNothingForAVisibleCell`, `RevealPutsTheLastCellAtTheBottomRight`, `ZoomKeepsTheCellUnderThePointer`, `ClampNeverGoesNegativeWithHugeFrozenPanes`, `AHitOnAHeaderNamesItsColumn`, `StatsOfOverlappingRangesCountOnce`, `StatsOfAWholeColumnOfAMillionRowsAreUnderHalfASecond`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement. **Step 4:** Pass.
- [ ] **Step 5:** Commit `feat(sheets): grid navigation and statistics`.

### Task 13: Frame cost bench and picture tool

**Files:** Create `bench/sheets-bench/{Scroll,Render}.cs`; modify `Program.cs`, `Measurement.cs`, `SheetsBench.csproj` (Grid, the two Linux native asset packages). Test: `tests/Raffica.Sheets.Tests/Bench/SheetsBenchTests.cs`.

**Interfaces:** commands `sheets-bench scroll --file <xlsx|csv>` (one sample) and `sheets-bench render --file <xlsx|csv> --out <png> [--sheet <n>] [--at <A1>] [--scale <s>]`. `run` gains, for both large files, `scroll-p95` (limit 16 ms) and `scroll-p99` (limit 25 ms).

A sample: capture, `ConditionalRules.Prepare`, then 500 wheel steps of 48 DIP and 500 jumps across the sheet (the thumb drag), each frame built and painted into a raster surface of 1920 × 1080 at scale 1.25; the figure is the percentile of build plus paint.

- [ ] **Step 1:** Extend the bench tests: the two figures carry their limits; `render` writes a PNG of the asked size for a small corpus file and exits 0; output holds no cell text.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement.
- [ ] **Step 4:** Native AOT publish (`-r win-x64`, no `IL[23][0-9]{3}` in the log), `sheets-corpus generate --large --out <dir>`, `sheets-bench run --data <dir> --machine windows-i5-9500t --commit <sha> --out <csv> --check`: exit 0. A missed limit is fixed in the library (profile first), never in the limit.
- [ ] **Step 5:** Commit `feat(sheets): frame cost bench and render tool`.

### Task 14: The corpus, the documents and the pull request

**Files:** Create `tests/Raffica.Sheets.Tests/Grid/CorpusFrameTests.cs`; modify `Docs/DECISIONS.md`, `CLAUDE.md` (a section "Sheets grid (M5.2a)"), `Docs/sheets-excel-check.md`, `Docs/roadmap.json`, `Docs/ROADMAP.md`.

- [ ] **Step 1:** `EveryCorpusSheetBuildsAndPaints`: for every corpus file and sheet, capture, prepare rules, build and paint frames at A1, at the last used cell and at zoom 50 % and 200 %; no exception. It asserts it painted at least 40 files.
- [ ] **Step 2:** Run it, fix what it finds.
- [ ] **Step 3:** Render `excel-formats`, `generated-styles`, `generated-rules`, `generated-conditions` with `sheets-bench render`, open the same files in Excel on the Windows PC, compare by eye; write one row per file with what differs into `Docs/sheets-excel-check.md` ("The grid's look (5.2a)"). Fix differences that are bugs; list the rest.
- [ ] **Step 4:** Decision "Raffica Sheets: the grid library (M5.2a)" (the five calls, the measured frame costs, known limits: no text rotation, no diagonal borders, no x14 rule extensions, no formula rules, no built-in table styles, rich text shown in the cell's font). Project memory in `CLAUDE.md`.
- [ ] **Step 5:** `dotnet build Raffica.slnx -c Release`, the full test run of `CLAUDE.md`, `dotnet format Raffica.slnx --verify-no-changes`, `dotnet run tools/roadmap.cs -- check`; tick tasks and criteria with evidence; status `done` once the pull request to `dev` is green.
- [ ] **Step 6:** After the merge, on the laptop (mains): `gh workflow run measure.yml --ref dev -f platform=linux -f target=sheets -f note="<machine>"`; record the frame figures as the evidence of the frame criterion (open gate until then).
