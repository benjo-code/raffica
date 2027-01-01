using System.Diagnostics;
using System.Globalization;
using System.Text;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>
/// What inserted, deleted and moved cells make of the references of a formula, compared with what Excel makes of them (testdata/sheets-shifts, written by
/// tools/excel-edit-probe.ps1 -References).
/// </summary>
public sealed class ReferenceRewriteTests
{
    private static readonly SheetId Data = Nth(0);
    private static readonly SheetId Other = Nth(1);

    private static readonly string[] s_sheets = Lines("sheets.txt");

    private static string[] Lines(string name) => File.ReadAllLines(Path.Combine(TestData.Root, "testdata", "sheets-shifts", name));

    /// <summary>The workbook of the probe: "Data", "Other sheet", "Last" and sheets with odd names; a name of the workbook and one of the first sheet.</summary>
    private static Workbook Book()
    {
        var workbook = new Workbook();
        foreach (var name in s_sheets)
        {
            workbook.AddSheet(name);
        }

        workbook.Names.Add(new DefinedName("global_name", null, "Data!$A$1", false, []));
        workbook.Names.Add(new DefinedName("local_name", Data, "Data!$A$1", false, []));
        return workbook;
    }

    /// <summary>"C5", "A1:D3", "B:C" or "3:4".</summary>
    private static CellRange Area(string text)
    {
        if (CellRange.TryParse(text, out var range))
        {
            return range;
        }

        var parts = text.Split(':');
        if (char.IsAsciiDigit(text[0]))
        {
            var rows = Array.ConvertAll(parts, p => int.Parse(p, CultureInfo.InvariantCulture) - 1);
            return new CellRange(new CellRef(rows[0], 0), new CellRef(rows[1], CellRef.MaxColumns - 1));
        }

        Assert.True(CellRef.TryParse(parts[0] + "1", out var first));
        Assert.True(CellRef.TryParse(parts[1] + CellRef.MaxRows, out var last));
        return new CellRange(first, last);
    }

    private static Shift Shift(ShiftKind kind, string area, SheetId toSheet = default, string to = "A1", SheetId? sheet = null) =>
        new(sheet ?? Data, kind, Area(area), toSheet, Area(to).First);

    private static string Rewritten(string formula, Shift shift, SheetId? home = null, bool isArray = false)
    {
        Assert.True(ReferenceRewrite.TryRewrite(formula, home ?? Data, shift, Book(), out var result, isArray), "The formula was refused.");
        return result;
    }

    private static string Moved(string formula, Shift shift)
    {
        Assert.True(ReferenceRewrite.TryRewriteMoved(formula, shift, Book(), out var result), "The formula was refused.");
        return result;
    }

    private static string Name(string formula, Shift shift, SheetId? scope = null)
    {
        Assert.True(ReferenceRewrite.TryRewriteName(formula, scope, shift, Book(), out var result), "The formula was refused.");
        return result;
    }

    /// <summary>The file form of a formula that Excel shows.</summary>
    private static string FileForm(string shown)
    {
        // Sheets does not read a typed LAMBDA.
        if (shown.StartsWith("LAMBDA(x,x+", StringComparison.Ordinal))
        {
            return "_xlfn.LAMBDA(_xlpm.x,_xlpm.x+" + shown["LAMBDA(x,x+".Length..];
        }

        var typed = FormulaText.Read(shown);
        Assert.Equal(FormulaProblem.None, typed.Problem);
        return typed.Text!;
    }

    /// <summary>Whether both are the same but for quotes that a sheet name may have and need not.</summary>
    private static bool IsSame(string sheets, string excel)
    {
        if (sheets == excel)
        {
            return true;
        }

        var name = s_sheets.FirstOrDefault(s => sheets.StartsWith("'" + s + "'!", StringComparison.Ordinal));
        return name is not null && excel == name + sheets[(name.Length + 2)..];
    }

    [Fact]
    public void ExcelWasAskedForEveryCase()
    {
        var formulas = Lines("formulas.tsv").Select(line => line.Split('\t')).ToLookup(f => f[0]);
        var asked = Lines("shifts.tsv").Select(line => line.Split('\t')).SelectMany(shift => shift[5].Split(',').SelectMany(set => formulas[set])
            .Select(f => string.Join('\t', [.. shift[..5], f[1]])));
        var answered = Lines("excel.tsv").Select(line => string.Join('\t', line.Split('\t')[..6]));
        Assert.Equal(asked.Order(StringComparer.Ordinal), answered.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EveryProbedRewriteIsExcels()
    {
        var workbook = Book();
        var problems = new List<string>();
        var known = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var lines = Lines("excel.tsv");
        foreach (var line in lines)
        {
            var f = line.Split('\t');
            var (home, before, after) = (f[5], f[6], f[7]);
            var kind = Enum.Parse<ShiftKind>(f[0]);
            var shift = Shift(kind, f[2], f[3].Length == 0 ? SheetId.None : Nth(int.Parse(f[3], CultureInfo.InvariantCulture)), f[4].Length == 0 ? "A1" : f[4],
                Nth(int.Parse(f[1], CultureInfo.InvariantCulture)));
            if (home.Contains("plain", StringComparison.Ordinal))
            {
                // A file has no "@" where Excel reads one cell of a range because the formula is no array formula.
                (before, after) = (before.Replace("@", "", StringComparison.Ordinal), after.Replace("@", "", StringComparison.Ordinal));
            }

            var text = FileForm(before);
            string result;
            var isRead = home switch
            {
                "moved" or "movedplain" => ReferenceRewrite.TryRewriteMoved(text, shift, workbook, out result),
                "name" => ReferenceRewrite.TryRewriteName(text, null, shift, workbook, out result),
                "plain" => ReferenceRewrite.TryRewrite(text, Data, shift, workbook, out result),
                _ => ReferenceRewrite.TryRewrite(text, Nth(int.Parse(home, CultureInfo.InvariantCulture)), shift, workbook, out result, isArray: true),
            };
            var sheets = isRead ? FormulaText.Shown(result) : null;
            if (sheets is not null && IsSame(sheets, after))
            {
                continue;
            }

            var why = Difference(shift, home, f[6], after, sheets);
            if (why is null)
            {
                problems.Add($"{line} -> {sheets ?? "refused"}");
            }
            else
            {
                known[why] = known.GetValueOrDefault(why) + 1;
            }
        }

        Assert.True(problems.Count == 0, $"{problems.Count} of {lines.Length}:\n{string.Join('\n', problems.Take(60))}");
        Assert.Equal(
            [
                "3 a name of the old sheet",
                "23 refused: a LAMBDA that is called where it stands",
                "28 refused: a diagonal move",
                "24 refused: a range in parentheses or with another one",
                "335 refused: a range that stands for one cell",
                "17 refused: cells inserted beside a part of a range to the end",
                "123 refused: columns or rows of a name with one dollar sign",
                "2 refused: one end of a name on another sheet",
            ],
            known.Select(k => $"{k.Value} {k.Key}"));
    }

    /// <summary>Why Sheets answers in another way than Excel, null for no known reason. testdata/sheets-shifts/README.md says more about each.</summary>
    private static string? Difference(Shift shift, string home, string before, string after, string? sheets)
    {
        var isMove = shift.Kind == ShiftKind.Move;
        if (sheets is null)
        {
            return before.StartsWith("LAMBDA(", StringComparison.Ordinal) ? "refused: a LAMBDA that is called where it stands"
                : shift.Kind is ShiftKind.InsertCellsDown or ShiftKind.InsertCellsRight && home == "0" ? "refused: cells inserted beside a part of a range to the end"
                : home == "name" && before is "Data!$C:C" or "Data!C:$C" or "Data!$B:E" or "Data!$3:5" or "Data!3:$5" or "Data!$5:5"
                    ? "refused: columns or rows of a name with one dollar sign"
                : isMove && home is "0" or "plain" && before.Contains('@', StringComparison.Ordinal) ? "refused: a range that stands for one cell"
                : isMove && home == "plain" ? "refused: a range in parentheses or with another one"
                : isMove && home == "name" && shift.ToSheet != shift.Sheet ? "refused: one end of a name on another sheet"
                : isMove && shift.ToSheet == shift.Sheet && shift.Area.First.Row != shift.To.Row && shift.Area.First.Col != shift.To.Col ? "refused: a diagonal move"
                : null;
        }

        return home == "moved" && after == "local_name" && sheets == "Data!local_name" ? "a name of the old sheet"
            : null;
    }

    [Theory]
    [InlineData("\"C5\"&LOG10(3)")]
    [InlineData("\"it's C5 \"\"C5\"\"\"")]
    [InlineData("C5_total+A5.b+LOG10(1)+\\C5")]
    [InlineData("TRUE+1E5+5+{1,2;3,4}+#N/A")]
    [InlineData("[1]Data!C5+[1]!C5_name+'[1]Data'!C5:D9")]
    [InlineData("SUM(Data:Last!C5)+SUM('Other sheet:Last'!C5:D9)")]
    [InlineData("SUM(Table1[C5])+Table1[[#This Row],[C5]]+Table1[C5]")]
    [InlineData("Last!C5+'Other sheet'!C5:D9+Missing!C5")]
    [InlineData("#REF!+Data!#REF!+#REF!C5+#REF!$C$5:$D$9")]
    [InlineData("_xlfn.LET(_xlpm.c_5,1,_xlpm.c_5+1)")]
    [InlineData("SUM( A1 , a2:$b4 )")]
    [InlineData("INDIRECT(\"C5\")")]
    public void ATextThatIsNotAReferenceIsUntouched(string formula)
    {
        foreach (var kind in Enum.GetValues<ShiftKind>())
        {
            var shift = Shift(kind, "C5:D9", to: "F9");
            Assert.Same(formula, Rewritten(formula, shift));
            Assert.Same(formula, Name(formula, shift, Data));
        }

        Assert.Same(formula, Rewritten(formula, Shift(ShiftKind.Move, "C5:D9", toSheet: Nth(2), to: "Z99")));
    }

    [Theory]
    [InlineData("sum( c5 , C5:d9 )", "sum( c8 , C8:d12 )")]
    [InlineData("$c$5 : d9", "$c$8 : d12")]
    [InlineData("D9:C5", "D12:C8")]
    [InlineData("$D3:C$9", "$D3:C$12")]
    [InlineData("data!C5+'DATA'!C5", "data!C8+'DATA'!C8")]
    [InlineData("C5:C5", "C8:C8")]
    [InlineData("9:$5", "12:$8")]
    [InlineData("C5+\"C5\"+C4+'Other sheet'!C5", "C8+\"C5\"+C4+'Other sheet'!C5")]
    [InlineData("_xlfn.ANCHORARRAY(C5)", "_xlfn.ANCHORARRAY(C8)")]
    [InlineData("C5 C5:D9", "C8 C8:D12")]
    public void OnlyTheNumbersThatChangeAreWrittenAgain(string formula, string expected) =>
        Assert.Equal(expected, Rewritten(formula, Shift(ShiftKind.InsertRows, "5:7")));

    [Theory]
    [InlineData(ShiftKind.DeleteRows, "5:5", "C5+$C$5+D6+C4:C6+C5:D5", "#REF!+#REF!+D5+C4:C5+#REF!")]
    [InlineData(ShiftKind.DeleteRows, "5:5", "Data!C5+'Data'!5:5+C:C", "Data!#REF!+'Data'!#REF!+C:C")]
    [InlineData(ShiftKind.DeleteRows, "1:1", "C2:C1048576", "C:C")]
    [InlineData(ShiftKind.DeleteRows, "1:1", "$C$2:D$1048576", "$C:D")]
    [InlineData(ShiftKind.DeleteColumns, "A:A", "B3:$XFD5", "3:5")]
    [InlineData(ShiftKind.InsertRows, "3:4", "C1048576+C1048575:D1048576+C5:C1048576", "#REF!+#REF!+C7:C1048576")]
    [InlineData(ShiftKind.InsertColumns, "B:B", "XFD1+B1+B:XFD+C:C", "#REF!+C1+C:XFD+D:D")]
    [InlineData(ShiftKind.InsertCellsDown, "B3:C4", "B3+D3+B2:C9+B2:D9+B:B", "B5+D3+B2:C11+B2:D9+B:B")]
    [InlineData(ShiftKind.InsertCellsRight, "B3:B4", "B3+B5+B3:C4+B3:C5+3:3", "C3+B5+C3:D4+B3:C5+3:3")]
    [InlineData(ShiftKind.DeleteCellsUp, "B3:C4", "B3+B5+D5+B1:C9+B1:D9", "#REF!+B3+D5+B1:C7+B1:D9")]
    [InlineData(ShiftKind.DeleteCellsLeft, "B3:C4", "B3+D3+D5+A3:E4+A3:E5", "#REF!+B3+D5+A3:C4+A3:E5")]
    public void ReferencesFollow(ShiftKind kind, string area, string formula, string expected) => Assert.Equal(expected, Rewritten(formula, Shift(kind, area)));

    [Fact]
    public void AMoveTakesTheReferencesToItsCellsAlongAndDeletesThoseToWhatItCovers()
    {
        var here = Shift(ShiftKind.Move, "B2:C4", to: "F9");
        Assert.Equal("F9+$G$11+F9:G11+Data!F9+D2+#REF!", Rewritten("B2+$C$4+B2:C4+Data!B2+D2+F10", here));
        Assert.Equal("F9+#REF!", Rewritten("B2+F10", here with { ToSheet = Data }));

        var there = Shift(ShiftKind.Move, "B2:C4", toSheet: Other, to: "F9");
        Assert.Equal("'Other sheet'!F9+'Other sheet'!$G$11+F10+'Other sheet'!G10", Rewritten("B2+Data!$C$4+F10+Data!C3", there));
        Assert.Equal("'Other sheet'!F9+#REF!+F12+B2+'Other sheet'!#REF!", Rewritten("Data!B2+F10+F12+B2+'Other sheet'!G11", there, Other));
        Assert.Equal("'Other sheet'!F9+F10", Rewritten("Data!B2+F10", there, home: Nth(2)));
    }

    [Theory]
    [InlineData("B2+$A$9+B2:C3", "F9+Data!$A$9+F9:G10")]
    [InlineData("SUM( Data!B2 , Data!A9 )", "SUM( 'Other sheet'!F9 , Data!A9 )")]
    [InlineData("'Other sheet'!A1+'Other sheet'!F9", "'Other sheet'!A1+'Other sheet'!#REF!")]
    [InlineData("local_name+global_name+Data!local_name+unknown_name", "Data!local_name+global_name+Data!local_name+unknown_name")]
    [InlineData("INDEX(A9:B9,1):B2", "INDEX(Data!A9:B9,1):F9")]
    [InlineData("A:B+3:3", "F$9:F$11+$F10:$G10")]
    [InlineData("Last!B2+[1]Data!B2+\"B2\"", "Last!B2+[1]Data!B2+\"B2\"")]
    public void AFormulaThatMovesToAnotherSheetStillReadsItsCells(string formula, string expected) =>
        Assert.Equal(expected, Moved(formula, Shift(ShiftKind.Move, "B2:C4", toSheet: Other, to: "F9")));

    [Fact]
    public void TheNamesOfASheetAreReadOnceForAMove()
    {
        var workbook = Book();
        var shift = Shift(ShiftKind.Move, "B2:C4", toSheet: Other, to: "F9");
        var names = ReferenceRewrite.NamesOf(workbook, Data);
        Assert.Equal(["local_name"], names);
        workbook.Names.Clear();
        Assert.True(ReferenceRewrite.TryRewriteMoved("LOCAL_NAME+global_name", shift, workbook, out var result, names));
        Assert.Equal("Data!LOCAL_NAME+global_name", result);
        Assert.True(ReferenceRewrite.TryRewriteMoved("LOCAL_NAME", shift, workbook, out result));
        Assert.Equal("LOCAL_NAME", result);
    }

    [Fact]
    public void AMoveToTheSamePlaceChangesNothing()
    {
        foreach (var formula in new[] { "B2", "A1:B3", "B3:D9", "B:B", "Data!$C$4", "B2:C4" })
        {
            Assert.Same(formula, Rewritten(formula, Shift(ShiftKind.Move, "B2:C4", to: "B2")));
        }
    }

    [Fact]
    public void ADiagonalMoveIsRefusedOnlyWhereExcelHasNoRule()
    {
        // The cells of D2:D7 are moved but for the last one, which is covered: what moved is left. C5:D7 loses only a corner of its last row.
        var shift = Shift(ShiftKind.Move, "C1:D6", to: "D7");
        Assert.Equal("SUM(E8:E12)", Rewritten("SUM(D2:D7)", shift));
        Assert.Equal("SUM(B1:E9)", Rewritten("SUM(B1:E9)", shift));
        Assert.False(ReferenceRewrite.TryRewrite("1+SUM(C5:D7)", Data, shift, Book(), out var result));
        Assert.Equal("1+SUM(C5:D7)", result);
    }

    [Fact]
    public void EveryFormulaOfTheCorpusThatCanBeReadFollows()
    {
        var workbook = Book();
        var (read, changed, refused) = (0, 0, 0);
        foreach (var formula in CorpusFormulas.Texts())
        {
            var isRead = ReferenceRewrite.TryRewrite(formula, Data, Shift(ShiftKind.InsertRows, "1:3"), workbook, out var there);
            Assert.Equal(FormulaText.Check(formula) == FormulaProblem.None, isRead);
            if (!isRead)
            {
                refused++;
                continue;
            }

            read++;
            changed += ReferenceEquals(formula, there) ? 0 : 1;
            Assert.True(ReferenceRewrite.TryRewrite(there, Data, Shift(ShiftKind.DeleteRows, "1:3"), workbook, out var back));
            Assert.Equal(formula, back);
        }

        Assert.Equal(0, refused);
        Assert.InRange(changed, 100, read);
    }

    [Fact]
    public void AFormulaThatMovesInsideItsSheetIsLikeOneThatStays()
    {
        foreach (var toSheet in new[] { SheetId.None, Data })
        {
            Assert.Equal("F9+A9+local_name+#REF!", Moved("B2+A9+local_name+G11", Shift(ShiftKind.Move, "B2:C4", toSheet, "F9")));
        }
    }

    [Fact]
    public void AReferenceThatWouldReadAsSheetsIsRefused()
    {
        // "global_name:Data!A9" names two sheets.
        var shift = Shift(ShiftKind.Move, "B2:C4", toSheet: Other, to: "F9");
        Assert.False(ReferenceRewrite.TryRewriteMoved("SUM(global_name:A9)", shift, Book(), out var result));
        Assert.Equal("SUM(global_name:A9)", result);
        Assert.Equal("SUM(global_name:F9)", Moved("SUM(global_name:B2)", shift));
    }

    [Theory]
    [InlineData("Data!$B$2+Data!B2+Data!$B2", "Data!$B$5+Data!B2+Data!$B2")]
    [InlineData("Data!$A:$C,Data!$1:$3", "Data!$A:$C,Data!$1:$6")]
    [InlineData("OFFSET(Data!$B$2,0,0,COUNTA(Data!$B:$B),1)", "OFFSET(Data!$B$5,0,0,COUNTA(Data!$B:$B),1)")]
    public void ANameFollowsWithItsFixedParts(string formula, string expected) => Assert.Equal(expected, Name(formula, Shift(ShiftKind.InsertRows, "2:4")));

    [Theory]
    [InlineData("Data!$C5", "C:C", "H1", "Data!$H5")]
    [InlineData("Data!$C$3:$C8", "A:C", "F1", "Data!$H$3:$H8")]
    [InlineData("Data!C$3:$D$8", "3:5", "A9", "Data!C$9:$D$8")]
    [InlineData("Data!C$5+Data!C5", "3:5", "A9", "Data!C$11+Data!C5")]
    public void WholeRowsAndColumnsTakeThePartsOfANameWithADollarSignAlong(string formula, string area, string to, string expected)
    {
        Assert.Equal(expected, Name(formula, Shift(ShiftKind.Move, area, to: to)));
        Assert.False(ReferenceRewrite.TryRewriteName(formula, null, Shift(ShiftKind.Move, area, Other, to), Book(), out _));
    }

    /// <summary>Columns or rows of a name with one dollar sign: Excel makes other cells or "#REF!" of them ("Data!$C:C" becomes "Data!$D$2:C$1048576").</summary>
    [Theory]
    [InlineData("Data!$C:C", ShiftKind.InsertColumns, "B:B", false)]
    [InlineData("Data!C:$C", ShiftKind.DeleteColumns, "A:A", false)]
    [InlineData("SUM(Data!$3:5)+1", ShiftKind.InsertRows, "2:2", false)]
    [InlineData("Data!3:$5", ShiftKind.DeleteRows, "3:5", false)]
    [InlineData("Data!$C:C", ShiftKind.Move, "A:D", false)]
    [InlineData("'Other sheet'!$C:C", ShiftKind.InsertColumns, "B:B", true)]
    public void ColumnsOrRowsOfANameWithOneDollarSignAreRefused(string formula, ShiftKind kind, string area, bool isRead)
    {
        Assert.Equal(isRead, ReferenceRewrite.TryRewriteName(formula, null, Shift(kind, area, to: "H9"), Book(), out var result));
        Assert.Same(formula, result);
    }

    /// <summary>Excel moves the start of some ranges when their end would leave the sheet, and leaves others. The last three it never changes.</summary>
    [Theory]
    [InlineData(ShiftKind.InsertCellsDown, "B3", "B5:D1048576", false)]
    [InlineData(ShiftKind.InsertCellsDown, "A1:E1", "1048575:1048576", false)]
    [InlineData(ShiftKind.InsertCellsRight, "B1:B3", "B2:XFD4", false)]
    [InlineData(ShiftKind.InsertCellsRight, "A1:A8", "XFB:XFD", false)]
    [InlineData(ShiftKind.InsertCellsDown, "B3:B5", "B5:D1048574", false)]
    [InlineData(ShiftKind.InsertCellsDown, "B3:B5", "B5:D1048573", true)]
    [InlineData(ShiftKind.InsertCellsDown, "B6", "B5:D1048576", true)]
    [InlineData(ShiftKind.InsertCellsDown, "E3", "B5:D1048576", true)]
    public void CellsInsertedBesideAPartOfARangeToTheEndOfTheSheetAreRefused(ShiftKind kind, string area, string formula, bool isRead)
    {
        Assert.Equal(isRead, ReferenceRewrite.TryRewrite(formula, Data, Shift(kind, area), Book(), out var result));
        Assert.Same(formula, result);
    }

    /// <summary>
    /// "C5:C9*2" stands for the cell in the row of the formula. When such cells move, Excel changes the formula only when it reads one of them by something else too.
    /// </summary>
    [Theory]
    [InlineData("C5:C9*2")]
    [InlineData("-C5:C9")]
    [InlineData("ABS(C5:C9)")]
    [InlineData("SUM(C5:C9*2)")]
    [InlineData("IF(C5:C9>1,1,2)+D1")]
    [InlineData("VLOOKUP(C5:C9,A:B,2)")]
    [InlineData("SUMPRODUCT(IF(C5:C9>1,1,2))")]
    [InlineData("INDEX(D1:D9,MATCH(1,(C5:C9=1)*1,0))")]
    public void ARangeThatStandsForOneCellMovesOnlyInAnArrayFormula(string formula)
    {
        foreach (var toSheet in new[] { Data, Other, Nth(2) })
        {
            var shift = Shift(ShiftKind.Move, "C5:C9", toSheet, "F9");
            Assert.False(ReferenceRewrite.TryRewrite(formula, Data, shift, Book(), out var result));
            Assert.Same(formula, result);
            var there = toSheet == Data ? "F9:F13" : SheetPrefix.Of(s_sheets[NumberOf(toSheet)]) + "F9:F13";
            Assert.Equal(formula.Replace("C5:C9", there, StringComparison.Ordinal), Rewritten(formula, shift, isArray: true));
        }

        Assert.NotEqual(formula, Rewritten(formula, Shift(ShiftKind.InsertRows, "2:2")));
        Assert.NotEqual(formula, Moved(formula, Shift(ShiftKind.Move, "A1:F9", Other, "B1")));
    }

    [Theory]
    [InlineData("SUM(C5:C9)", "SUM(F9:F13)")]
    [InlineData("C5:C9*2+C6", "F9:F13*2+F10")]
    [InlineData("C5:C5*2", "F9:F9*2")]
    [InlineData("COUNTIF(C5:C9,C5:C9)", "COUNTIF(F9:F13,F9:F13)")]
    [InlineData("_xlfn.XLOOKUP(1,C5:C9,D5:D9)", "_xlfn.XLOOKUP(1,F9:F13,D5:D9)")]
    [InlineData("SUMPRODUCT((C5:C9>1)*(D5:D9<9))", "SUMPRODUCT((F9:F13>1)*(D5:D9<9))")]
    [InlineData("SUMPRODUCT(--(LEFT(C5:C9,{1,2})=\"a\"))", "SUMPRODUCT(--(LEFT(F9:F13,{1,2})=\"a\"))")]
    [InlineData("LOOKUP(2,1/(C5:C9>1))", "LOOKUP(2,1/(F9:F13>1))")]
    [InlineData("C:C*2+SUM(C5:C9)", "C:C*2+SUM(F9:F13)")]
    public void AFormulaThatReadsWholeRangesFollows(string formula, string expected) =>
        Assert.Equal(expected, Rewritten(formula, Shift(ShiftKind.Move, "C5:C9", to: "F9")));

    [Fact]
    public void TheFirstValueOfARangeInAnArrayFormulaIsRefused()
    {
        var shift = Shift(ShiftKind.Move, "C5:C9", Other, "F9");
        Assert.False(ReferenceRewrite.TryRewrite("_xlfn.SINGLE(C5:C9)*D5:D9", Data, shift, Book(), out _, isArray: true));
        Assert.Equal("_xlfn.SINGLE('Other sheet'!F9:F13)*'Other sheet'!F9:F13", Rewritten("_xlfn.SINGLE(C5:C9)*C5:C9", shift, isArray: true));
    }

    [Fact]
    public void ANameThatExcelWritesWrongIsRefused()
    {
        var shift = Shift(ShiftKind.Move, "B2:C4", toSheet: Other, to: "F9");
        var workbook = Book();
        Assert.True(ReferenceRewrite.TryRewriteName("Data!$B$2:$C$3", null, shift, workbook, out var fixedName));
        Assert.Equal("'Other sheet'!$F$9:$G$10", fixedName);
        Assert.False(ReferenceRewrite.TryRewriteName("Data!$B$2:C3", null, shift, workbook, out _));
        Assert.False(ReferenceRewrite.TryRewriteName("$B$2", null, shift, workbook, out _));
        Assert.True(ReferenceRewrite.TryRewriteName("$B$2", Data, shift, workbook, out var scoped));
        Assert.Equal("'Other sheet'!$F$9", scoped);
        Assert.False(ReferenceRewrite.TryRewriteName("$F$9", null, shift, workbook, out _));
        Assert.True(ReferenceRewrite.TryRewriteName("$B$9", null, shift, workbook, out _));
    }

    [Theory]
    [InlineData("SUM(C5")]
    [InlineData("C5+")]
    [InlineData("C5 'Data'")]
    [InlineData("")]
    [InlineData("\"C5")]
    [InlineData("C5+\uD83D")]
    public void WhatCannotBeReadIsRefused(string formula)
    {
        var shift = Shift(ShiftKind.InsertRows, "9:9");
        Assert.False(ReferenceRewrite.TryRewrite(formula, Data, shift, Book(), out var result));
        Assert.Same(formula, result);
        Assert.False(ReferenceRewrite.TryRewriteName(formula, null, shift, Book(), out _));
        Assert.False(ReferenceRewrite.TryRewriteMoved(formula, Shift(ShiftKind.Move, "B2:C4", toSheet: Other, to: "F9"), Book(), out _));
    }

    [Theory]
    [InlineData("A1:B2", "XFD5")]
    [InlineData("A1:B2", "B1048576")]
    [InlineData("A:A", "B2")]
    public void AMoveOutOfTheSheetIsRefused(string area, string to) =>
        Assert.False(ReferenceRewrite.TryRewrite("1+1", Data, Shift(ShiftKind.Move, area, to: to), Book(), out _));

    [Fact]
    public void AResultThatIsTooLongIsRefused()
    {
        static string Sum(int length) => string.Concat(Enumerable.Repeat("C9+", (length - 2) / 3)) + "C9" + new string('0', (length - 2) % 3);

        var shift = Shift(ShiftKind.InsertRows, "3:3");
        Assert.False(ReferenceRewrite.TryRewrite(Sum(8192), Data, shift, Book(), out _));
        Assert.True(ReferenceRewrite.TryRewrite(Sum(8192), Data, shift with { Area = Area("999:999") }, Book(), out _));
        Assert.False(ReferenceRewrite.TryRewrite(Sum(8193), Data, shift with { Area = Area("999:999") }, Book(), out _));

        // The prefixes of a file do not count.
        var prefixed = "_xlfn.ANCHORARRAY(C3)+" + Sum(8180);
        Assert.True(ReferenceRewrite.TryRewrite(prefixed, Data, Shift(ShiftKind.InsertRows, "999:999"), Book(), out _));
    }

    [Fact]
    public void ALongFormulaTakesLinearTime()
    {
        // 135,000 references take about 0.4 s, and more than a minute when each of them walks the text.
        var formula = string.Join('+', Enumerable.Repeat("C9", 2700));
        var workbook = Book();
        var shift = Shift(ShiftKind.InsertColumns, "A:A");
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 50; i++)
        {
            Assert.True(ReferenceRewrite.TryRewrite(formula, Data, shift, workbook, out _));
        }

        Assert.True(watch.ElapsedMilliseconds < 5000, $"{watch.ElapsedMilliseconds} ms");
    }

    [Theory]
    [InlineData("Data", "Data!")]
    [InlineData("a_b.c1x", "a_b.c1x!")]
    [InlineData("Größe", "Größe!")]
    [InlineData("It's", "'It''s'!")]
    [InlineData("A1", "'A1'!")]
    [InlineData("xfe12", "'xfe12'!")]
    [InlineData("RC", "'RC'!")]
    [InlineData("r1c1", "'r1c1'!")]
    [InlineData("C", "'C'!")]
    [InlineData("2024", "'2024'!")]
    [InlineData("true", "'true'!")]
    [InlineData("a b", "'a b'!")]
    [InlineData("€", "'€'!")]
    public void ASheetNameHasQuotesWhereItNeedsThem(string name, string expected) => Assert.Equal(expected, SheetPrefix.Of(name));

    [Fact]
    public void ASheetNameThatNoFormulaCanHoldIsRefused()
    {
        var workbook = new Workbook();
        workbook.AddSheet("Data");
        workbook.AddSheet("[1]x");
        workbook.AddSheet("a:b");
        foreach (var target in new[] { 1, 2 })
        {
            var shift = Shift(ShiftKind.Move, "C5", toSheet: Nth(target));
            Assert.False(ReferenceRewrite.TryRewrite("C5", Data, shift, workbook, out _));
            Assert.True(ReferenceRewrite.TryRewrite("C6", Data, shift, workbook, out _));
        }
    }

    [Fact]
    public void InsertThenDeleteGivesTheTextBack()
    {
        var random = new Random(4242);
        var workbook = Book();
        var changed = 0;
        for (var round = 0; round < 20_000; round++)
        {
            var formula = RandomFormula(random);
            var (first, count) = (random.Next(12), random.Next(1, 5));
            var (insert, delete, area) = random.Next(4) switch
            {
                0 => (ShiftKind.InsertRows, ShiftKind.DeleteRows, Box(first, count, 0, 1)),
                1 => (ShiftKind.InsertColumns, ShiftKind.DeleteColumns, Box(0, 1, first, count)),

                // Beside a part of a range a deletion of cells makes the range smaller, so the area is as wide as any of them.
                2 => (ShiftKind.InsertCellsDown, ShiftKind.DeleteCellsUp, Box(first, count, 0, 12)),
                _ => (ShiftKind.InsertCellsRight, ShiftKind.DeleteCellsLeft, Box(0, 12, first, count)),
            };
            Assert.True(ReferenceRewrite.TryRewrite(formula, Data, new Shift(Data, insert, area), workbook, out var there), formula);
            Assert.True(ReferenceRewrite.TryRewrite(there, Data, new Shift(Data, delete, area), workbook, out var back), there);
            Assert.Equal(formula, back);
            Assert.Equal(formula == there, ReferenceEquals(formula, there));
            changed += formula == there ? 0 : 1;
        }

        Assert.InRange(changed, 12_000, 20_000);

        static CellRange Box(int row, int rows, int col, int cols) => new(new CellRef(row, col), new CellRef(row + rows - 1, col + cols - 1));
    }

    private static string RandomFormula(Random random)
    {
        string[] between = ["+", " + ", ",", " , ", "&\"C5 it's\"&", "*'Other sheet'!C5*", "+Last!A1:B2+", "+[1]Data!B3+", "+LOG10(3)+", "+global_name+"];
        var text = new StringBuilder("SUM(");
        for (var i = random.Next(1, 6); i > 0; i--)
        {
            text.Append(random.Next(5) switch { 0 => "Data!", 1 => "'data'!", _ => "" });
            var (row, col) = (random.Next(12), random.Next(12));
            switch (random.Next(5))
            {
                case 0:
                    text.Append(Column(random, col)).Append(':').Append(Column(random, random.Next(12)));
                    break;
                case 1:
                    text.Append(Row(random, row)).Append(':').Append(Row(random, random.Next(12)));
                    break;
                case 2:
                    text.Append(Column(random, col)).Append(Row(random, row));
                    break;
                default:
                    text.Append(Column(random, col)).Append(Row(random, row)).Append(random.Next(6) == 0 ? " : " : ":");
                    text.Append(Column(random, random.Next(12))).Append(Row(random, random.Next(12)));
                    break;
            }

            text.Append(i == 1 ? ")" : between[random.Next(between.Length)]);
        }

        return text.ToString();
    }

    private static string Column(Random random, int col) => (random.Next(3) == 0 ? "$" : "") + (char)('A' + col);

    private static string Row(Random random, int row) => (random.Next(3) == 0 ? "$" : "") + (row + 1).ToString(CultureInfo.InvariantCulture);
}
