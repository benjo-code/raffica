# Sheets: The Formula Engine (Milestone 5.3a) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A UI-free library calculates the formulas of a workbook as Excel does, only those an edit reaches, starting from the results stored in the file.

**Architecture:** A formula text becomes a position-independent tree shared by all cells that hold the same formula. `FormulaGraph` stores runs of cells (same tree, same column, consecutive rows) instead of cells, so a million filled-down formulas are one entry. `Calculator` marks what an edit reaches and evaluates it with an explicit stack; a formula that reads a cell not yet calculated waits for it and is evaluated again. Results go into the model through a new API that keeps formula, style and the edit revision.

**Tech Stack:** .NET 10, Native AOT, xunit.v3, PowerShell with Excel COM.

**Spec:** `Docs/superpowers/specs/2026-12-23-raffica-sheets-design.md` (sections 4, 5, 6 "Formulas and the engine" and "Opening and saving", row 5.3 of section 7). Evidence: `spikes/sheets/engine/` (read it, never reference or copy it unchanged); decision "Raffica Sheets: the formula engine (M5)".

## Global Constraints

- `Raffica.Sheets.Engine` references `Raffica.Sheets.Model` only, no package, no Avalonia type; `IsAotCompatible`; no `IL[23][0-9]{3}` in a publish log. It creates no network or process type.
- Spike code never becomes product code.
- **Excel is the rule:** a difference is a bug until `Docs/sheets-excel-check.md` records it with Excel's answer. Probe before writing a rule.
- Never recalculate on open. Never a wrong value: a formula Sheets cannot calculate keeps its stored value and is counted.
- Limits: 1,048,576 rows, 16,384 columns, 32,767 characters a text, 8,192 characters a formula, nesting as `CellLimits` counts it (65 functions, 256 parentheses). An array has at most 10,000,000 values, else `#NUM!`.
- **No recursion along a dependency chain**, nor along an operator chain inside one formula.
- An edit with few dependents ≤ 16 ms, also the first one after opening; a viewport read of 5,000 values ≤ 2 ms. Native AOT, median of 10 runs after 2 warm-ups, binding on the Linux laptop on mains. CI never fails on a time.
- One thread at a time uses a workbook and its `Calculator`; other threads read a `CellSnapshot`.
- `WEBSERVICE`, `STOCKHISTORY`, `RTD`, `CALL` and `REGISTER` are never evaluated.
- Exception messages, logs and tool output never hold cell text, formula text or a sheet name of a user file.
- Code, comments and docs in English. No suppressed warnings, no loosened test or limit. LF line endings (convert what the Write tool made).
- Build `dotnet build Raffica.slnx -c Release`; format `dotnet format Raffica.slnx --verify-no-changes`; one class with `dotnet test tests/Raffica.Sheets.Tests -c Release --filter-class "*Name"` and check the count.

**Out of scope:** typing, undo, clipboard, the reference shift, new workbooks (5.3b); anything in the app, formula colour rules on screen, background scheduling, recovery (5.3c); lookup index and prefix sums, structured references, writing a spill the user typed, the other functions up to 150 (5.5).

**Calls of this plan** (record in `Docs/DECISIONS.md`, Task 14):
1. 5.3 is split into 5.3a (engine), 5.3b (editing library and writer) and 5.3c (app, save, recovery), each with its own plan.
2. The graph stores runs, not cells.
3. A cycle is decided by what a formula really reads (Excel, probed 2026-12-27: `A1 =IF(TRUE,1,A1)` is 1 and no cycle). Every cell of a cycle is 0 and flagged, and what reads it calculates with that 0. Excel shows 0 or the last value, depending on what was calculated before, so its value cannot be copied.
4. A normal `<f>` formula uses implicit intersection; only an array formula and a dynamic array (cell metadata) calculate with whole arrays.
5. In a file with iterative calculation on, a cycle keeps its stored values and is flagged.
6. A save with a flagged cell sets `fullCalcOnLoad`.
7. The list has 65 functions: the 61 of the spike and what the census of the corpus adds (`SUBTOTAL`, `REPT`, `HEX2DEC`, `SEARCH`); `#` is an operator.

## Review Focus

1. **An edit arrives in the middle of a recalculation:** the next run ends with the same values as a full calculation. Task 9.
2. **A formula of 8,192 characters as one chain (`1+1+1+…`), and 256 open parentheses:** calculated or refused, no stack overflow. Tasks 3, 4.
3. **`SUM(A:A)` over a million rows, `A:A*2`, `SEQUENCE(1E9)`:** cost and memory follow the stored cells or end in `#NUM!`. Tasks 4, 6.
4. **An unknown function in the file, then an edit upstream:** text and value stay, the cell and its dependents are flagged, the rest calculates. Task 9.
5. **A German system:** `"1,5"+1` is 2.5 and `1.5&""` is `1,5`, while constants in formulas keep the dot. Tasks 2, 4.

## File Structure

```
src/Raffica.Sheets.Model/            Worksheet.cs (+ Worksheet.Results.cs), CellExtras.cs, Formulas/FormulaTable.cs
src/Raffica.Sheets.Xlsx/Writing/     SavePlan.cs
src/Raffica.Sheets.Engine/
    Values/       ExcelText.cs, ExcelNumbers.cs (moved from Grid), Coercion.cs, FormulaValue.cs, ValueArray.cs
    Formulas/     FormulaLexer.cs, FormulaParser.cs, FormulaTree.cs, Node.cs, TreeCache.cs, FormulaText.cs
    Functions/    FunctionTable.cs, Criteria.cs, {Logic,Text,Math,Date,Info,Lookup,Array}Functions.cs
    Calculation/  CalcOptions.cs, FormulaEvaluator.cs, FormulaGraph.cs, Calculator.cs, Calculator.Order.cs, Calculator.Spills.cs
tests/Raffica.Sheets.Tests/Engine/   one test class per task below, Support/CalcBook.cs
testdata/sheets-functions/           inputs.tsv, cases.tsv, excel.tsv, README.md
tools/                               excel-function-probe.ps1, excel-recalculate.ps1
bench/sheets-corpus/                 CalculateCommand.cs, FunctionsCommand.cs, CensusCommand.cs, Generate/FormulaBooks.cs
bench/sheets-bench/                  Calculate.cs
```

---

### Task 1: Results in the model and in a save

**Files:**
- Create: `src/Raffica.Sheets.Model/Worksheet.Results.cs` (`Worksheet` becomes partial)
- Modify: `CellExtras.cs` (`DropResult`: raw type, raw value and value metadata go, `CellMetadata` stays), `Formulas/FormulaTable.cs` (`internal void SetRange(int id, CellRange range)`), `Raffica.Sheets.Model.csproj` (`InternalsVisibleTo` Engine), `src/Raffica.Sheets.Xlsx/Writing/SavePlan.cs`
- Test: `Model/CellResultTests.cs`, `Xlsx/WriterTests.cs`

**Interfaces (Produces, on `Worksheet`):**
```csharp
public void SetResult(CellRef at, in CellValue value);      // a cell with a formula, or one in the range of an array formula; any other throws InvalidOperationException
public void SetArrayRange(CellRef anchor, CellRange range); // the array formula of the anchor fills this range; cells that fall out of it are emptied
public bool IsDynamicArray(CellRef anchor);
public bool ResultsChanged { get; }                          // since the sheet was read or saved
```
Neither setter raises `Worksheet.Revision`, `Cells.FormulaRevision` or `Workbook.ChangedCells`; an equal value changes nothing at all. `SavePlan` rewrites a sheet when `IsDirty || ResultsChanged`; `MarkClean` resets both.

- [ ] **Step 1: Write the failing tests:** `AResultKeepsFormulaStyleAndRevision` (value 7 set; `FormulaText` and `Style` as before, `IsDirty` false, `ResultsChanged` true), `AnEqualResultChangesNothing` (`Cells.Revision` unchanged), `AResultInACellWithoutFormulaIsRefused`, `ASmallerArrayRangeEmptiesTheRest` (`D2:D5` to `D2:D3`: `D4`, `D5` empty, `cm` still on `D2`), `ASaveWritesASheetWhoseResultsChanged` (edit on sheet 1, result on sheet 2, saved with `CachedValuesAreCurrent`: the file read again has the result and no `fullCalcOnLoad`), `ASheetWithoutNewResultsIsCopiedByteForByte`.
- [ ] **Step 2:** Run `--filter-class "*CellResultTests"`: fails to build.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** The whole Sheets test project passes.
- [ ] **Step 5:** Commit `feat(sheets): results of formulas in the model`.

### Task 2: Values as Excel compares and converts them

**Files:**
- Move (`git mv`): `Grid/Rules/RuleText.cs` → `Engine/Values/ExcelText.cs`, `Grid/Rules/RuleNumbers.cs` → `Engine/Values/ExcelNumbers.cs` (types renamed; Engine grants `InternalsVisibleTo` Grid)
- Create: `Engine/Values/{Coercion,FormulaValue,ValueArray}.cs`
- Test: `Engine/CoercionTests.cs`; the rule tests of the grid stay as they are

**Interfaces (Produces, namespace `Raffica.Sheets.Engine.Values`):**
```csharp
internal static class Coercion
{
    public static bool TryNumber(string text, CultureInfo culture, bool date1904, out double number);
    public static CellError ToNumber(in CellValue value, CultureInfo culture, bool date1904, out double number);   // None when it worked
    public static CellError ToBool(in CellValue value, out bool result);
    public static CellError ToText(in CellValue value, CultureInfo culture, out string text);
    public static int Compare(in CellValue a, in CellValue b, CultureInfo culture);   // numbers < texts < logicals; empty takes the other side's kind; no errors
}
```
`FormulaValue` is what an evaluation passes around: a scalar, a reference to a range, a `ValueArray` (rows, columns, values) or an omitted argument. A `ValueArray` of more than 10,000,000 values is not made.

- [ ] **Step 1: Write the failing tests** (values read from Excel on 2026-12-27; en-US unless named):
```csharp
[Theory]
[InlineData("1", 1)] [InlineData(" 1 ", 1)] [InlineData("1.5", 1.5)] [InlineData("1,234", 1234)] [InlineData("1e2", 100)]
[InlineData("5%", 0.05)] [InlineData("2026-01-02", 46024)] [InlineData("12:30", 0.520833333333333)]
public void ATextBecomesTheNumberExcelReads(string text, double expected);
// not a number: "" and "TRUE" (probed), "abc"
// de-DE: "1/2/2026" is 46054 (1 February, probed), "1,5" is 1.5
public void NumbersCompareWith15Digits();        // 0.1+0.2 equals 0.3
public void TextsCompareAsExcel();               // "a"<"B", "ä"<"b", not "z"<"ä", not "a-b"<"ab", "ß"="ss", "é"≠"e", "_"<"0", "a b"<"ab", "10"<"9"
public void ANumberBecomesTheTextExcelMakes();   // 1/3: "0.333333333333333"; 123456789012345678: "123456789012345000"; 1E+20: "1E+20"; 0.00001: "0.00001"
```
- [ ] **Step 2:** Run `--filter-class "*CoercionTests"`: fails to build.
- [ ] **Step 3:** Move, then implement. Dates in a text are read in the culture's order and as ISO 8601.
- [ ] **Step 4:** `CoercionTests` and every `*Rule*Tests` class pass.
- [ ] **Step 5:** Commit `refactor(sheets): move the comparison rules into the engine` and `feat(sheets): coercion of values`.

### Task 3: Formula text to tree

**Files:**
- Create: `Engine/Formulas/*`, `Engine/Functions/FunctionTable.cs` (name, prefix, argument counts and volatility of the 65 functions of Tasks 4 to 6, so that the parser knows them)
- Test: `Engine/FormulaParserTests.cs`, `Engine/FormulaTextTests.cs`

**Interfaces (Produces, namespace `Raffica.Sheets.Engine.Formulas`):**
```csharp
public enum FormulaProblem { None, Syntax, TooLong, TooDeep }
public enum NotSupported { None, UnknownFunction, ExternalReference, StructuredReference, SheetSpan, DataTable, Unreadable }

internal readonly record struct RefEnd(int Row, int Col, bool FixedRow, bool FixedColumn);   // an offset from the cell where not fixed
internal sealed record Reference(int Sheet, RefEnd First, RefEnd Last)                       // Sheet -1 is the cell's own
{
    public bool TryResolve(int sheet, CellRef at, out int target, out CellRange range);      // false when it leaves the sheet
}
internal sealed class FormulaTree
{
    public Node Root { get; }
    public IReadOnlyList<Reference> References { get; }    // every one in the text, those of the names it uses included
    public bool IsVolatile { get; }
    public NotSupported NotSupported { get; }
    public string? UnknownFunction { get; }
}
internal sealed class TreeCache(Workbook workbook)
{
    public FormulaTree Of(int sheet, CellRef at, string text);      // the same instance for the same formula filled down or across
    public FormulaTree OfFormula(int sheet, int formulaId);         // a shared formula is parsed once, at its anchor
}
public readonly record struct TypedFormula(string? Text, FormulaProblem Problem, int Position, string? UnknownFunction);
internal enum ArgumentKind { Value, Array, Reference, Lazy }   // the last entry repeats
internal sealed record FunctionInfo(string Name, string Prefix, int MinArguments, int MaxArguments, bool IsVolatile, ArgumentKind[] Arguments);
internal static class FunctionTable { public static IReadOnlyList<FunctionInfo> All { get; }  public static FunctionInfo? Find(ReadOnlySpan<char> name); }
public static class FormulaText
{
    public static string Shown(string fileText);        // _xlfn.XLOOKUP → XLOOKUP, _xlfn._xlws.SORT → SORT, _xlpm.x → x, _xlfn.ANCHORARRAY(D2) → D2#
    public static TypedFormula Read(string typed);      // with or without "="; the file form with upper-case names and Excel's prefixes
}
```
Grammar: A1 references with `$`, ranges, whole columns and rows, quoted and unquoted sheet names, defined names (those of the sheet first), array constants, texts, numbers, logicals and errors, `: , space & ^ * / + - = <> < <= > >= %`, unary `+ -`, `@`, `#`. Precedence as Excel's (probed): `-2^2` is 4, `2^3^2` is 64. A name is parsed in its place; one that names itself is `Unreadable`. Operators of one level are one node with a list, so a chain is no deep tree.

- [ ] **Step 1: Write the failing tests:** `AFormulaFilledDownIsOneTree` (`IF(D2="x",M2,0)` in Q2 and `IF(D3="x",M3,0)` in Q3 give the same instance), `AFixedReferenceKeepsTheTreesApart` (`$A$1` in B1 and `$A$2` in B2), `ReferencesOfNamesAreListed`, `ASheetNameWithApostropheIsRead` (`'It''s a sheet, too'!B1`), `UnsupportedPartsAreNamed` (`[1]Sheet1!A1`, `Table1[Qty]`, `Sheet1:Sheet3!A1`, `MEDIAN(A1)` with `UnknownFunction` "MEDIAN"), `EveryFormulaOfTheCorpusParses` (none is `Unreadable`; asserts at least 15 files had formulas), `AChainOf8192CharactersIsRead`, `NestingBeyondExcelsLimitIsTooDeep`, `ShownAndReadAreInverse` (over all corpus formulas), `ReadNamesTheUnknownFunction` (`=foo(1)`: text `FOO(1)`, `UnknownFunction` "FOO"), `ABrokenFormulaSaysWhere` (`=SUM(A1` and `=1+*2`: `Syntax` with the position).
- [ ] **Step 2:** Run both classes: fail to build.
- [ ] **Step 3:** Implement a lexer with source positions (5.3c marks references by them) and a precedence parser. The key of a tree is the token stream with relative references as offsets.
- [ ] **Step 4:** Both classes pass.
- [ ] **Step 5:** Commit `feat(sheets): formula parser`.

### Task 4: Evaluator, first functions and Excel's expected values

**Files:**
- Create: `Engine/Calculation/{CalcOptions,FormulaEvaluator}.cs`, `Engine/Functions/{LogicFunctions,MathFunctions,InfoFunctions}.cs`, `tools/excel-function-probe.ps1`, `testdata/sheets-functions/*`, `tests/.../Engine/Support/CalcBook.cs`
- Test: `Engine/EvaluatorTests.cs`, `Engine/ExcelFunctionTests.cs`

**Interfaces:**
- Consumes: `TreeCache`, `FunctionTable`, `Coercion`.
- Produces:
```csharp
public sealed record CalcOptions(CultureInfo Culture, Func<DateTime> Now);
public sealed class FormulaEvaluator(Workbook workbook, CalcOptions options)
{
    public CellValue[,] Evaluate(int sheet, CellRef at, string formula, bool isArray);   // reads stored values, writes nothing
}
internal interface IReadWatcher { void Reads(int sheet, CellRange range); bool IsInterrupted { get; } }   // told before the values of a range are read; Task 9 notes there what waits
internal delegate FormulaValue FunctionBody(EvaluationContext context, ReadOnlySpan<Node> arguments);
// FunctionInfo gets the property: public FunctionBody? Body { get; init; }
```
`CalcBook` (test support): `CalcBook.With(("A1", 1), ("B1", "=A1+1"))` makes a workbook; `Value("B1")` reads a cell.

Functions here: `IF IFERROR IFNA AND OR NOT`, `SUM MIN MAX COUNT COUNTA AVERAGE ABS INT MOD ROUND`, `ISBLANK ISNUMBER ISTEXT ISERROR`.

Rules read from Excel: a sum or difference that is the last step of a formula and nearly cancels is 0 (`=0.5-0.4-0.1` is 0, `=1*(0.5-0.4-0.1)` is not); `0^0` is `#NUM!`; `(-8)^(1/3)` is -2; `ROUND` is half away from zero on 15 digits (`ROUND(1.005,2)` is 1.01); a reference to an empty cell gives 0 as a result; `SUM("3",TRUE)` is 4 but a text inside a range or an array constant does not count.

The probe: `inputs.tsv` (`cell<TAB>value` of the sheet `Inputs`), `cases.tsv` (one formula a line in its file form, no volatile one), `excel.tsv` (`line<TAB>row<TAB>col<TAB>kind<TAB>value<TAB>text`, one line per result cell, errors by their English name). The script sets each formula through `Formula2` on an empty sheet, with `.` and `,` as separators, and restores the user's settings. It follows `excel-format-probe.ps1` (refuses to run beside another Excel, never kills it).

- [ ] **Step 1: Write the failing tests:** `ExcelFunctionTests.EveryCaseEqualsExcel` (kind equal, numbers to 15 digits, texts ordinal, displayed text through `NumberFormat.General`) and `EveryFunctionWithABodyHasAtLeastFiveCases`; `EvaluatorTests`: `ANormalFormulaIntersects` (`A1:A3*2` in B2 reads A2; in B9 `#VALUE!`), `AnArrayFormulaCalculatesTheWholeRange`, `IfEvaluatesOnlyTheBranchItTakes`, `AWholeColumnReadsOnlyStoredBlocks` (`SUM(A:A)`, `COUNTA(A:XFD)` on 1,000,000 rows), `AnArrayOverTheLimitIsNum` (`A:XFD*2` as array), `AChainOf4000AdditionsIsCalculated` (`1+1+…` gives 4000, on a thread with a 256 KiB stack), `GermanCultureReadsAndWritesCommas`.
- [ ] **Step 2:** Write at least five cases per function: an empty cell, a text that is a number, a logical, an error argument, a range with mixed kinds. Run `pwsh tools/excel-function-probe.ps1`; it writes `excel.tsv` and exits 0.
- [ ] **Step 3:** Run both classes: they fail.
- [ ] **Step 4:** Implement. Functions over ranges work on the blocks of the store, not cell by cell. An error argument passes through unless the function handles errors.
- [ ] **Step 5:** Both classes pass. A difference is fixed in the engine or recorded in `testdata/sheets-functions/README.md` with Excel's answer, never edited in `excel.tsv`.
- [ ] **Step 6:** Commit `feat(sheets): formula evaluator with Excel's expected values`.

### Task 5: Text and date functions

**Files:** Create `Engine/Functions/{TextFunctions,DateFunctions}.cs`; extend `cases.tsv`, `inputs.tsv`, `excel.tsv`. Test: `ExcelFunctionTests`, `Engine/DateFunctionTests.cs`.

**Interfaces:** Consumes `FunctionInfo.Body`. Produces the bodies of `LEFT RIGHT MID FIND SEARCH TRIM SUBSTITUTE LEN UPPER LOWER CONCAT CONCATENATE REPT`, `HEX2DEC`, `NOW TODAY YEAR MONTH DAY HOUR MINUTE SECOND DATE`.

Known answers: `DATE(1900,2,29)` is 60, `DAY(60)` is 29, `MONTH(60)` is 2, `DAY(0)` is 0, `YEAR(0)` is 1900, `LEFT("abc",-1)` is `#VALUE!`, `FIND("","abc")` is 1. A result over 32,767 characters is `#VALUE!`. `SEARCH` takes `?`, `*` and `~`.

- [ ] **Step 1:** Add the cases and run the probe. Write `DateFunctionTests.NowAndTodayComeFromTheOptions`, `The1904SystemCountsFrom1904`, and `ALongReptIsAValueErrorWithoutTheMemory` (`REPT("x",1E9)`).
- [ ] **Step 2:** Run `--filter-class "*ExcelFunctionTests"`: the new cases fail.
- [ ] **Step 3:** Implement. Text positions are UTF-16 units, as Excel's.
- [ ] **Step 4:** Both classes pass. **Step 5:** Commit `feat(sheets): text and date functions`.

### Task 6: Lookup, criteria and array functions

**Files:** Create `Engine/Functions/{LookupFunctions,ArrayFunctions,Criteria}.cs`; extend the case files. Test: `ExcelFunctionTests`, `Engine/CriteriaTests.cs`.

**Interfaces:** Produces the bodies of `XLOOKUP VLOOKUP INDEX MATCH XMATCH OFFSET INDIRECT ROW COLUMN ROWS COLUMNS`, `COUNTIF COUNTIFS SUMIF SUMIFS SUBTOTAL`, `FILTER UNIQUE SORT SORTBY SEQUENCE LET`, the operator `#`, and:
```csharp
internal sealed class Criteria { public static Criteria Parse(in CellValue criterion, CultureInfo culture); public bool Matches(in CellValue value); }
```
`OFFSET`, `INDIRECT`, `NOW` and `TODAY` are volatile. `ROW`, `ROWS`, `COLUMN`, `COLUMNS` and the first argument of `OFFSET` read no value. `SUBTOTAL` leaves out other `SUBTOTAL` cells and, for 101 to 111, hidden rows; filtered rows are 5.4. `SORT` uses `ExcelText.Compare` and is stable.

- [ ] **Step 1:** Cases: every match and search mode of `XLOOKUP` and `XMATCH`, an array of lookup values (`XLOOKUP({1;3},{1;2;3},{"a";"b";"c"})` gives a and c), `VLOOKUP` with a missing and an approximate key, `INDEX` with row 0, `FILTER` without a hit (`#CALC!`) and with a default, `INDIRECT` with R1C1, a hidden row for `SUBTOTAL`. Run the probe.
- [ ] **Step 2:** `CriteriaTests`: `">=5"`, `"<>"`, `""`, `"a*"`, `"~*"`, `"=TRUE"`, a number as text, each against every kind of value, with Excel's counts from the case file; `CountifsOver50000RowsReadsEachTextOnce` (a text is judged once per pool id); `SequenceOfABillionIsNum` (`SEQUENCE(1E9)`), and `ExcelFunctionTests.EveryFunctionHasABody`.
- [ ] **Step 3:** Run, see them fail. **Step 4:** Implement; `COUNTIFS` and `SUMIFS` work block by block.
- [ ] **Step 5:** Pass. **Step 6:** Commit `feat(sheets): lookup, criteria and array functions`.

### Task 7: Function table and census

**Files:** Create `bench/sheets-corpus/{FunctionsCommand,CensusCommand}.cs`, `Docs/sheets-functions.md`; modify `Program.cs`, `SheetsCorpus.csproj` (references Engine). Test: `Corpus/CorpusToolTests.cs`.

**Interfaces:** `sheets-corpus functions --out <md>` writes the list from `FunctionTable.All` (name, arguments, volatile, number of cases checked against Excel). `sheets-corpus census --root <dir>` prints function, files and formulas for every `.xlsx` and `.xlsm` below a folder, in cells, names, rules and validations. It prints function names and counts only: a name that is not in Excel's list is counted as `other`, a file that cannot be read as `unreadable`.

- [ ] **Step 1:** Failing tests: `TheFunctionTableIsUpToDate` (compares the committed file), `TheCensusCountsFormulasAndNamesNothingElse` (a workbook with `SUM`, a rule with `SEARCH` and a function `MYSECRET`: the output has `SUM`, `SEARCH`, `other`, and neither `MYSECRET`, a file name nor a sheet name).
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement; a shared formula counts once per cell.
- [ ] **Step 4:** Pass; run the census over `testdata/sheets-corpus` and put its counts into the decision (Task 14). The owner can run it over a folder of real files; that is an open item, not a gate.
- [ ] **Step 5:** Commit `feat(sheets): function table and census`.

### Task 8: The graph of runs

**Files:** Create `Engine/Calculation/FormulaGraph.cs`. Test: `Engine/FormulaGraphTests.cs`.

**Interfaces (Produces):**
```csharp
internal readonly record struct FormulaCells(int Sheet, int Col, int FirstRow, int LastRow);
internal sealed class FormulaGraph
{
    public void Add(FormulaCells cells, FormulaTree tree);       // joins the run above or below with the same tree
    public void Remove(int sheet, CellRange range);              // splits runs
    public FormulaTree? TreeAt(int sheet, CellRef at);
    public void FormulasIn(int sheet, CellRange range, List<FormulaCells> into);
    public void Dependents(int sheet, CellRange changed, List<FormulaCells> into);
    public int RunCount { get; }
}
```
How `Dependents` works: each end of a reference is a fixed row or an offset, so over the rows `r` of a run the lower end is at most `max(X)` for a half-line of `r`, and the upper end at least `min(X)` for another. The rows of a run that read `X` are therefore **one interval**, computed without visiting cells. Runs are found through the rows their references cover: per sheet and column in buckets of 1,024 rows, references that cover more than 64 buckets in a list per column, those wider than 64 columns in a list per sheet.

- [ ] **Step 1: Write the failing tests:** `AFilledColumnIsOneRun` (1,000,000 rows: `RunCount` 1), `DependentsOfARunningSumAreTheRowsBelow` (`SUM($M$2:M2)` down to 50,001, `M5` changed: rows 5 to 50,001), `RemovingAMiddleCellSplitsTheRun`, `AddingItBackJoinsIt`, `AWholeColumnReferenceIsFound`, `AnAreaChangeFindsEveryReader`, and `RandomGraphsEqualABruteForceScan` (seed 4242: 200 graphs of 300 formulas with fixed, relative and mixed ends, random adds and removes, against a scan of every formula).
- [ ] **Step 2:** Run, see them fail to build. **Step 3:** Implement.
- [ ] **Step 4:** Pass. **Step 5:** Commit `feat(sheets): dependency graph of runs`.

### Task 9: Incremental recalculation

**Files:** Create `Engine/Calculation/{Calculator,Calculator.Order}.cs`. Test: `Engine/{CalculatorTests,CycleTests,CalculatorPauseTests}.cs`.

**Interfaces:**
- Consumes: `FormulaGraph`, `TreeCache`, `IReadWatcher`, `Worksheet.SetResult`.
- Produces (namespace `Raffica.Sheets.Engine.Calculation`):
```csharp
public enum CellState { Current, Waiting, NotSupported, Stale, Cycle }
public sealed class Calculator(Workbook workbook, CalcOptions options)
{
    public bool IsPrepared { get; }
    public bool Prepare(Func<bool> pause);                         // reads the formulas; goes on where it stopped; true at the end
    public void CellsChanged(int sheet, CellRange range);          // after values or formulas in it were changed; also before Prepare is done
    public void Reset();                                           // names or the list of sheets changed: prepare again, keep what waits
    public void MarkAll();                                         // a full calculation
    public bool Run(Func<bool> pause, int viewSheet = -1, CellRange view = default);   // true when nothing waits; what the view shows goes first
    public CellState StateOf(int sheet, CellRef at);
    public NotSupported ReasonOf(int sheet, CellRef at);
    public long WaitingCells { get; }
    public int NotCurrentCells { get; }                            // Stale and Cycle
    public bool CachedValuesAreCurrent { get; }                    // nothing waits and NotCurrentCells is 0: for XlsxSaveOptions
    public CellValue[,] Evaluate(int sheet, CellRef at, string formula, bool isArray);
}
```
Rules:
- After `Prepare` nothing waits but formulas without a stored value; opening changes no value. Volatile formulas wait from the first `Run` after a change on.
- **Order:** take a waiting formula and evaluate it. If it reads a waiting cell, throw the result away, note the first cell it waits for, put that and every other waiting cell it met on the stack, and evaluate it again after them. If the first cell it waits for is on the stack because it waits for this one, those cells are a cycle. Only the first cell counts: each formula then waits for exactly one, so the cycles do not depend on where the walk begins.
- `pause` is asked at least every 65,536 cells read and between formulas. It says that an edit is waiting, not that a time slice is over: a formula that is interrupted starts again.
- `NotSupported` with a stored value keeps it; after a change upstream it is `Stale`, and so is everything that reads a stale cell (it is calculated with the stored value). Without a stored value it is `#NAME?`.
- With `iterate="1"` in `Workbook.Calc`, the cells of a cycle keep their values and are `Cycle`.

- [ ] **Step 1: Write the failing tests:**
  - `CalculatorTests`: `OpeningCalculatesNothing`, `OnlyWhatAnEditReachesIsCalculated` (a counter of evaluations), `TheFirstEditNeedsNoFullCalculation`, `AFormulaWithoutAStoredValueIsCalculated`, `AChainOfAMillionCellsIsCalculated` (bottom cell equals 1,000,000, thread with a 256 KiB stack), `VolatileCellsFollowEveryRunAndDirtyNothing`, `AnUnknownFunctionKeepsItsValueAndIsStaleAfterAnEditUpstream`, `ItsDependentsAreStaleToo`, `ATypedUnknownFunctionIsName`, `RemovingAFormulaRecalculatesItsReaders`, `ResultsOnAnotherSheetMarkItForTheSave`, `ANameChangeRecalculatesItsReaders`.
  - `CycleTests`: `TwoCellsAreZeroAndFlagged` (`A1=B1+1`, `B1=A1+1`, `C1=A1+5`: 0, 0, 5), `ABranchNotTakenIsNoCycle` (`IF(TRUE,1,A1)` in A1 is 1), `ASumOverItselfIsACycle`, `RowsOfItselfIsNone`, `BreakingACycleHeals`, `TheStartDoesNotMatter` (each order of marking gives the same cells and values), `WithIterationTheValuesStay`.
  - `CalculatorPauseTests`: `AnEditInTheMiddleEndsLikeAFullCalculation` (seed 4242: pause after n evaluations for 50 values of n, edit, run to the end, compare with a fresh workbook), `TheViewIsCalculatedFirst`, `AnEditBeforePrepareIsDoneIsNotLost`.
- [ ] **Step 2:** Run the three classes: fail to build.
- [ ] **Step 3:** Implement. State per run (bits for waiting, arrays for the walk made only while cells wait); a run whose references reach nothing that waits is evaluated straight down without the stack.
- [ ] **Step 4:** Pass. **Step 5:** Commit `feat(sheets): incremental recalculation`.

### Task 10: Spills and array formulas

**Files:** Create `Engine/Calculation/Calculator.Spills.cs`. Test: `Engine/SpillTests.cs`.

**Interfaces:** Consumes `SetArrayRange`, `IsDynamicArray`. Adds to `Calculator`: `public CellRange? SpillOf(int sheet, CellRef anchor);`

Rules: a dynamic array fills the range of its result; the range stored in the file is its first spill range. A cell in the way (value or formula, no spilled cell of the same anchor), a merge or the edge of the sheet gives `#SPILL!` in the anchor and empties the rest; freeing the cell spills again. A range that grows or shrinks makes the readers of the old and the new range wait. An array formula entered the old way keeps its range: `#N/A` outside the result, a single value or row repeated. Two spills that keep displacing each other end after 32 rounds as `#SPILL!`.

- [ ] **Step 1: Write the failing tests:** `ASpillGrowsAndShrinks` (`FILTER`, one more and two fewer hits; the emptied cells are empty, `cm` stays), `AReaderOfTheRangeFollows` (`SUM(D2#)`, `SUM(D:D)`), `ABlockedSpillShowsSpillAndComesBack`, `ASpillFromTheFileIsNotRewrittenOnOpen`, `AnOldArrayKeepsItsRange` (`C4:C6` of `generated-formulas`), `ASpillOffTheSheetIsSpill`, `TwoSpillsInEachOthersWayEnd`, `TenThousandAnchorsDoNotCostTenThousandLooksPerEdit` (a counter).
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement; spill ranges are found through an index by sheet and column, not by a walk over all.
- [ ] **Step 4:** Pass. **Step 5:** Commit `feat(sheets): spills in recalculation`.

### Task 11: The oracle over the corpus

**Files:** Create `tests/.../Engine/CorpusCalculationTests.cs`, `Engine/Support/CalculationOracle.cs`.

**Interfaces:** `CalculationOracle.AssertEqualToFull(Workbook incremental, Func<Workbook> reopen, IReadOnlyList<Edit> edits)`: opens the file again, applies the same edits, `MarkAll`, `Run`, and compares every value, state and spill range of every sheet (numbers by their bits). `Edit` is a value, a formula or an emptied cell.

- [ ] **Step 1: Write the tests** (seed FNV-1a of the file id, clock fixed at 2026-06-15 12:00):
  - `IncrementalEqualsFullAfterSeededEdits`: every corpus workbook, full calculation, then 30 edits; compared after each one.
  - `IncrementalFromStoredValuesEqualsFull`: full calculation, save, open again, **no** full calculation, 30 edits, compared after each one.
  - Both assert that every kind of edit happened, that at least 15 files had formulas, and that both runs used every generated workbook.
- [ ] **Step 2:** Run. A difference is a bug of the engine; add the smallest workbook that shows it to `CalculatorTests` or `SpillTests` first, then fix it.
- [ ] **Step 3:** The two tests together take under 60 s on the Windows PC (check a file after each edit only below 100,000 cells, a larger one after every tenth).
- [ ] **Step 4:** Commit `test(sheets): recalculation oracle over the corpus`.

### Task 12: Excel on the generated workbooks and on saved files

**Files:**
- Create: `bench/sheets-corpus/{Generate/FormulaBooks.cs,CalculateCommand.cs}`, `tools/excel-recalculate.ps1`, corpus file `generated-unsupported`
- Modify: `LargeFiles.cs`, `Generator.cs`, `EditCommand.cs`, `Program.cs` of the corpus tool, `testdata/sheets-corpus/corpus.json`, `Docs/sheets-corpus.md`, `Docs/sheets-excel-check.md`
- Test: `Corpus/CorpusToolTests.cs`

**Interfaces:**
- `generate --large` also writes `formulas-50k.xlsx`: the sheets `Rules`, `Lookup` and `Calc` with the formulas listed in the spike's `CalcSheet` (`spikes/sheets/testdata/Xlsx.cs`; 510,225 formulas, six spills, a chain of 10,000), rewritten on `BookBuilder` and saved with results calculated by the engine.
- `sheets-corpus calculate --in <xlsx> --expect <xlsx>`: a full calculation compared with the values of another file, volatile cells and what reads them left out; prints counts and cell addresses, exit 1 on a difference.
- `sheets-corpus edit ... --calculate`: calculates after the change and saves with `CachedValuesAreCurrent` from the `Calculator`.
- `generated-unsupported`: `MEDIAN(A1:A5)`, a formula that reads it, `[1]Sheet1!A1`, a structured reference, one supported formula; all with stored values.

- [ ] **Step 1:** Failing tests: `CalculateFindsAPlantedDifference`, `AnEditWithACurrentCalculationSetsNoFullCalcOnLoad`, `AnEditAboveAnUnsupportedFormulaSetsIt`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement; add the corpus file with `add`, then `check`, `run` and `table`.
- [ ] **Step 4 (Windows PC, Excel closed):** `generate --large`; `pwsh tools/excel-recalculate.ps1` (opens, `CalculateFull`, saves a copy under `artifacts/`) on both large workbooks and every `generated-*` workbook with formulas; `calculate --expect` on each: 0 differences without an explanation in `Docs/sheets-excel-check.md`.
- [ ] **Step 5 (Windows PC):** `edit --calculate` on `generated-formulas` (nothing flagged) and `generated-unsupported` (above `MEDIAN`), and a spill that is blocked and saved; `pwsh tools/excel-open-check.ps1 <files> -Expect …`: no repair, and Excel shows the recalculated `MEDIAN`. Record the rows in `Docs/sheets-excel-check.md`, "The engine (5.3a)".
- [ ] **Step 6:** Commit `feat(sheets): compare the engine with Excel`.

### Task 13: The engine in the bench

**Files:** Create `bench/sheets-bench/Calculate.cs`; modify `Program.cs`, `Measurement.cs`, `SheetsBench.csproj` (Engine), `.github/workflows/ci.yml` (one `calculate` sample of the published bench on Linux and Windows, no time judged). Test: `Bench/SheetsBenchTests.cs`.

**Interfaces:**
- `sheets-bench calculate --file <xlsx>`: one sample, `name=value` lines. Both large workbooks: `prepare`, `first-edit` (after `Prepare`, from stored values), `edit-few`, `calc-viewport`, `calc-memory`. `formulas-50k.xlsx` also: `full`, `edit-many` (`Lookup!E2`), `edit-hits` (`Rules!M5`), `edit-name` (`Lookup!B5`), `edit-zone` (`Rules!E5`). An edit is `SetValue`, `CellsChanged` and `Run`. Few dependents are `Lookup!E4` (10) and a hit count of `formulas-1m.xlsx` (1).
- `run` judges `first-edit` and `edit-few` at 16 ms and `calc-viewport` at 2 ms on both files and records the rest.

- [ ] **Step 1:** Failing tests: `TheEngineFiguresCarryTheirLimits`, `TheCalculateSampleRunsOnASmallFile` (`excel-formulas`), `ItsOutputHoldsNoCellText`.
- [ ] **Step 2:** Run, see them fail. **Step 3:** Implement; one sample stays under 30 s.
- [ ] **Step 4 (Windows PC):** Native AOT publish without `IL[23][0-9]{3}` in the log, `sheets-corpus generate --large`, then `sheets-bench run … --check`: exit 0. A missed limit is fixed in the library (profile first), never in the limit.
- [ ] **Step 5:** Commit `test(sheets): engine bench`.

### Task 14: Documents and the pull request

**Files:** `Docs/DECISIONS.md`, `CLAUDE.md` (section "Sheets engine (M5.3a)"), `Docs/sheets-excel-check.md`, `Docs/sheets-functions.md`, `Docs/roadmap.json`, `Docs/ROADMAP.md`.

- [ ] **Step 1:** Decision "Raffica Sheets: the formula engine library (M5.3a)": the seven calls, the census, the Excel comparison, the bench figures with the slow single-cell edits, Excel's answers of 2026-12-27 on cycles, text order and coercion (into `Docs/sheets-excel-check.md`, "The engine (5.3a)"), known limits (at least: a name with relative references does not wrap round the sheet, texts of results stay in the pool, no lookup index).
- [ ] **Step 2:** `dotnet build Raffica.slnx -c Release`, the full test run of `CLAUDE.md`, `dotnet format Raffica.slnx --verify-no-changes`, `dotnet run tools/roadmap.cs -- check`.
- [ ] **Step 3:** Tick tasks and criteria of 5.3.1 with evidence; pull request to `dev`; merge when every check is green.
- [ ] **Step 4:** On the laptop, on mains: `gh workflow run measure.yml --ref dev -f platform=linux -f target=sheets -f note="<machine>"`. Check "Mains power online" in `machine.txt` before reading the result. Record the engine figures as evidence; until then the speed criterion stays open and the milestone is not `done`.
