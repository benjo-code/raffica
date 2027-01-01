using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Editing.Clipboard;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;
using static Raffica.Sheets.Tests.Editing.StructureTests;

namespace Raffica.Sheets.Tests.Editing;

[Collection(WallClockGroup.Name)]
public sealed class ClipboardTests
{
    private const long MostBytes = 16L << 20;
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static readonly CultureInfo s_english = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo s_german = CultureInfo.GetCultureInfo("de-DE");

    // What is refused of cells from the same workbook, with the book it is pasted into.
    private static readonly Dictionary<string, (Reason Reason, Func<EditBook> Make, Func<EditBook, EditOutcome> Edit)> s_refused = new(StringComparer.Ordinal)
    {
        ["sheet not loaded"] = (EditRefusal.SheetNotLoaded, () => With(book => book.Workbook.Sheets[1].IsLoaded = false), book => PasteHere(book, "A2", "K2", toSheet: 1)),
        ["past the last row"] = (EditRefusal.TooLarge, () => Sample(), book => PasteHere(book, "A2:B3", "A1048576")),
        ["more cells than a sheet can hold"] = (EditRefusal.TooLarge, () => Sample(), book => PasteHere(book, "A1", "K1:XFD1048576")),
        ["onto a part of an array formula"] = (EditRefusal.PartOfArray, () => Sample(), book => PasteHere(book, "A2", "D2")),
        ["onto a part of merged cells"] = (EditRefusal.SplitsMerge, () => Sample(), book => PasteHere(book, "A5:B6", "F2")),
        ["onto the header of a table"] = (EditRefusal.TableHeader, WithTable, book => PasteHere(book, "B6", "B1")),
        ["a whole table"] = (MoveObstacle.Table, WithTable, book => PasteHere(book, "A1:B4", "F1")),
        ["lost formulas"] = (EditRefusal.LostFormulas, () => With(book => book.Sheet.HasLostFormulas = true), book => PasteHere(book, "A2", "K2", PasteWhat.Values)),
        ["a value that waits"] = (EditRefusal.NotCalculated, () => With(book => Done(book.Set("A8", 80))), book => PasteHere(book, "B8", "K2", PasteWhat.Values)),
        ["a value that an array formula fills in"] = (EditRefusal.NotCalculated, () => With(book => Done(book.Set("A4", 3))), book => PasteHere(book, "C2", "K2", PasteWhat.Values)),
        ["rows that a filter hides"] = (EditRefusal.HiddenByFilter, Filtered, book => PasteHere(book, "K1:K6", "A1", PasteWhat.Values, 1)),
        ["several times onto rows that a filter hides"] = (EditRefusal.HiddenByFilter, Filtered, book => PasteHere(book, "A8", "K3:K4")),
        ["history"] = (EditRefusal.DoesNotFitHistory, () => Sample(new EditOptions(MaxBytes: 1_000)), book => PasteHere(book, "A1:H8", "K1")),
        ["a formula with a name of its sheet"] = (MoveObstacle.Formula, () => With(book => { WithName(book, Nth(0)); Done(book.Formula("J5", "Rate*2")); }), book => PasteHere(book, "J5", "A1", toSheet: 1)),
        ["formulas whose cells have moved"] = (MoveObstacle.Formula, () => Sample(), book => PasteAfterAShift(book)),
        ["what is there already"] = (EditRefusal.Nothing, () => Sample(), book => PasteHere(book, "E3", "E3")),
        ["a text where the sheet ends"] = (EditRefusal.TooLarge, () => Sample(), book => book.Editor.PasteText(Nth(0), At("XFD1"), "1\t2", s_english)),
        ["a text past the last row"] = (EditRefusal.TooLarge, () => Sample(), book => book.Editor.PasteText(Nth(0), At("A1048576"), "1\n2", s_english)),
        ["a text that is too long"] = (EditRefusal.TooLarge, () => Sample(), book => book.Editor.PasteText(Nth(0), At("K1"), "1\t" + new string('x', SheetLimits.MaxText + 1), s_english)),
        ["a text without anything"] = (EditRefusal.Nothing, () => Sample(), book => book.Editor.PasteText(Nth(0), At("K1"), string.Empty, s_english)),
        ["a text onto the header of a table"] = (EditRefusal.TableHeader, WithTable, book => book.Editor.PasteText(Nth(0), At("A1"), "x\ty", s_english)),
        ["a text of which a part would come under merged cells"] = (EditRefusal.SplitsMerge, () => Sample(), book => book.Editor.PasteText(Nth(0), At("G1"), "left\tright", s_english)),
        ["a text onto a part of an array formula"] = (EditRefusal.PartOfArray, () => Sample(), book => book.Editor.PasteText(Nth(0), At("D2"), "x", s_english)),
        ["a line that ends in front of a cell of an array formula"] = (EditRefusal.PartOfArray, () => Sample(), book => book.Editor.PasteText(Nth(0), At("C1"), "1\t2\n3\n4\t5\n6\t7", s_english)),
        ["a text onto a sheet that is not loaded"] = (EditRefusal.SheetNotLoaded, () => With(book => book.Sheet.IsLoaded = false), book => book.Editor.PasteText(Nth(0), At("K2"), "1", s_english)),
        ["a text that needs a style and does not fit"] = (EditRefusal.DoesNotFitHistory, () => Sample(new EditOptions(MaxBytes: 1_000)), book => book.Editor.PasteText(Nth(0), At("A1"), string.Concat(Enumerable.Repeat("50%\t50%\n", 8)), s_english)),
    };

    // What cannot come from another workbook.
    private static readonly Dictionary<string, (Action<EditBook> Change, PasteWhat What, Reason Reason)> s_foreign = new(StringComparer.Ordinal)
    {
        ["another sheet"] = (book => Done(book.Formula("K1", "Sheet2!A1")), PasteWhat.All, MoveObstacle.Formula),
        ["its own sheet"] = (book => Done(book.Formula("K1", "Sheet1!A1")), PasteWhat.Formulas, MoveObstacle.Formula),
        ["a name"] = (book => { WithName(book, null); Done(book.Formula("K1", "Rate*2")); }, PasteWhat.Formulas, MoveObstacle.Formula),
        ["a name that is called"] = (book => { WithName(book, null); Done(book.Formula("K1", "Rate(2)")); }, PasteWhat.All, MoveObstacle.Formula),
        ["a link to a third workbook"] = (book => book.Sheet.SetFormula(At("K1"), "[1]Sheet1!A1"), PasteWhat.All, MoveObstacle.Formula),
        ["a table"] = (book => book.Sheet.SetFormula(At("K1"), "SUM(Table1[Qty])"), PasteWhat.All, MoveObstacle.Formula),
        ["several sheets"] = (book => book.Sheet.SetFormula(At("K1"), "SUM(Sheet1:Sheet2!A1)"), PasteWhat.All, MoveObstacle.Formula),
        ["a list on another sheet"] = (book => book.Sheet.Validations.Add(new DataValidation([Range("K1")], "list", null, "Sheet2!A1:A3", null, [])), PasteWhat.All, MoveObstacle.Rule),
        ["results that spill"] = (book => Done(book.Editor.Copy(Nth(0), Range("C1"), Nth(0), Range("K1"), PasteWhat.All)), PasteWhat.All, MoveObstacle.Formula),
        ["a day of another calendar"] = (book => { book.Workbook.Date1904 = true; Done(book.Set("K1", 45_000)); Done(book.Style("K1", DateStyle(book))); }, PasteWhat.Values, MoveObstacle.Other),
        ["a colour of a palette of its own"] = (book =>
        {
            book.Workbook.Styles.Unknown.Elements.Add(new UnknownElement("colors", $"<colors xmlns=\"{Main}\"><indexedColors><rgbColor rgb=\"00FF00FF\"/></indexedColors></colors>"));
            Done(book.Style("K1", StyleWith(book, fill: "<fill><patternFill patternType=\"solid\"><fgColor indexed=\"8\"/></patternFill></fill>")));
        }, PasteWhat.Formats, MoveObstacle.Other),
        ["a number format that cannot be read"] = (book => Done(book.Style("K1", book.Workbook.Styles.AddCellFormat(new CellFormat(book.Workbook.Styles.AddNumberFormat("[[["), 0, 0, 0, 0, "<xf/>")))), PasteWhat.All, MoveObstacle.Other),
    };

    public static TheoryData<string> Refusals() => [.. s_refused.Keys];

    public static TheoryData<string> Foreign() => [.. s_foreign.Keys];

    [Fact]
    public void TextRoundTripsTabsQuotesAndLineBreaks()
    {
        string[][] fields =
        [
            ["plain", "with\ttab", "two\nlines", "two\r\nlines"],
            ["\"quoted\"", "in \"the\" middle", "\"", "\"\t\""],
            [string.Empty, " spaces ", "end", string.Empty],
        ];
        var book = Blank();
        for (var row = 0; row < fields.Length; row++)
        {
            for (var col = 0; col < fields[row].Length; col++)
            {
                if (fields[row][col].Length == 0)
                {
                    continue;
                }

                Done(book.Editor.SetValues(Nth(0), new CellRef(row + 1, col + 1), Row(fields[row][col])));
            }
        }

        var text = TabText.Write(book.Workbook, Nth(0), Range("B2:E4"), s_english)!;

        Assert.Equal("plain\t\"with\ttab\"\t\"two\nlines\"\t\"two\r\nlines\"\r\n\"\"\"quoted\"\"\"\tin \"the\" middle\t\"\"\"\"\t\"\"\"\t\"\"\"\r\n\t spaces \tend\t\r\n", text);
        Assert.Equal(fields, TabText.Read(text));
        Done(book.Editor.PasteText(Nth(0), At("H2"), text, s_english));
        Assert.Equal(text, TabText.Write(book.Workbook, Nth(0), Range("H2:K4"), s_english));
    }

    // Bytes can say of themselves that they come from this workbook, and what they hold could mean something else there.
    [Fact]
    public void AFragmentThatIsNotTrustedIsOfAnotherWorkbook()
    {
        var book = Sample();
        Done(book.Formula("K1", "Sheet2!A1"));
        Done(book.Formula("K2", "A1+1"));
        var fragment = Fragment(book, Range("K1"));
        var plain = Fragment(book, Range("K2"));

        Assert.Equal(MoveObstacle.Formula, book.Editor.Paste(Nth(0), At("L5"), fragment.AsForeign(), PasteWhat.All).Obstacle);
        Done(book.Editor.Paste(Nth(0), At("L5"), fragment, PasteWhat.All));
        Done(book.Editor.Paste(Nth(0), At("L6"), plain.AsForeign(), PasteWhat.All));
        Assert.Equal(("Sheet2!B5", "B5+1"), (book.FormulaOf("L5"), book.FormulaOf("L6")));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("a", "a")]
    [InlineData("a\r\n", "a")]
    [InlineData("a\nb\rc", "a|b|c")]
    [InlineData("\n", "")]
    [InlineData("\n\n", "|")]
    [InlineData("a\t", "a,")]
    [InlineData("a\n\nb", "a||b")]
    [InlineData("\t\ta", ",,a")]
    [InlineData("\"a\"b\tc", "ab,c")]
    [InlineData("a\"b\"", "a\"b\"")]
    [InlineData("\"a\tb\nc", "\"a,b|c")]
    [InlineData("\"a\"\t\"b", "a,\"b")]
    public void LinesAndFieldsAreFound(string text, string expected)
    {
        var lines = TabText.Read(text);

        Assert.Equal(expected, string.Join('|', lines.Select(line => string.Join(',', line))));
        Assert.Equal(text.Length == 0, lines.Length == 0);
    }

    // What is on the clipboard is what is seen, however narrow the column is.
    [Fact]
    public void ATextHasWhatTheCellsShow()
    {
        var book = Sample();
        Done(book.Set("K1", 1234.5, 0.5, true, CellValue.Err(CellError.NA), 45_000));
        Done(book.Style("K1", StyleWith(book, code: "#,##0.00")));
        Done(book.Style("L1", StyleWith(book, code: "0%")));
        Done(book.Style("O1", StyleWith(book, code: "yyyy\\-mm\\-dd")));

        Assert.Equal("1,234.50\t50%\tTRUE\t#N/A\t2023-03-15\r\n", TabText.Write(book.Workbook, Nth(0), Range("K1:O1"), s_english));
        Assert.StartsWith("1.234,50\t50%\t", TabText.Write(book.Workbook, Nth(0), Range("K1:O1"), s_german), StringComparison.Ordinal);

        // Whole columns end where the sheet does, and the cells under a merged one show nothing.
        Assert.Equal(20, TabText.Read(TabText.Write(book.Workbook, Nth(0), Columns("A1:B1"), s_english)!).Length);
        book.Sheet.Cells.Set(1, 6, CellValue.Str("covered"));
        Assert.Equal("merged\t\r\n\t\r\n", TabText.Write(book.Workbook, Nth(0), Range("G1:H2"), s_english));

        // Rows that a filter hides are left out.
        Assert.Equal("1\r\n2\r\n5\r\n", TabText.Write(Filtered().Workbook, Nth(0), Range("K1:K6"), s_english));
    }

    [Fact]
    public void PastedTextFollowsTheEntryRule()
    {
        var book = Sample();

        var outcome = book.Editor.PasteText(Nth(0), At("K1"), "12\t12.50\t50%\tTRUE\r\n=A2*2\t+A2\t-5\t@x\r\n\ttext\t#N/A\t'1\r\n", s_english);

        Done(outcome);
        Assert.Equal(((Nth(0), Range("K1:N3")), true), (outcome.Changed.Single(), outcome.KeptAsText));
        Assert.Equal([CellValue.Num(12), CellValue.Str("12.50"), CellValue.Num(0.5), CellValue.Bool(true)], Values(book, "K1", "L1", "M1", "N1"));
        Assert.Equal((CellValue.Num(-5), CellValue.Str("@x"), default, CellValue.Str("text")), (book["M2"], book["N2"], book["K3"], book["L3"]));
        Assert.Equal((CellValue.Err(CellError.NA), CellValue.Str("'1")), (book["M3"], book["N3"]));
        Assert.Equal(("A2*2", CellValue.Str("+A2"), null), (book.FormulaOf("K2"), book["L2"], book.FormulaOf("L2")));
        Assert.Equal("50%", TabText.Write(book.Workbook, Nth(0), Range("M1"), s_english)!.TrimEnd());
        book.Run();
        Assert.Equal(CellValue.Num(4), book["K2"]);
        HistoryTests.AssertCalculated(book);

        // The same text in another language, and a formula that cannot be read.
        Done(book.Editor.PasteText(Nth(0), At("K5"), "1,5\t1.5", s_german));
        Assert.Equal(CellValue.Num(1.5), book["K5"]);
        outcome = book.Editor.PasteText(Nth(0), At("K6"), "=1+", s_english);
        Assert.Equal((EditRefusal.None, true, CellValue.Str("=1+")), (outcome.Refusal, outcome.KeptAsText, book["K6"]));
        outcome = book.Editor.PasteText(Nth(0), At("K7"), "=[9]Sheet1!A1\t=Nowhere[x]", s_english);
        Assert.Equal((EditRefusal.None, true, null), (outcome.Refusal, outcome.KeptAsText, book.FormulaOf("K7")));
        Assert.Equal(CellKind.Text, book["L7"].Kind);
    }

    // A pasted field is the same as a typed one, whatever the cell looks like.
    [Fact]
    public void APastedFieldIsWhatIsTyped()
    {
        string[] typed = ["12", "1.5", "007", "1e3", "3/4/2026", "10:30", "$5.00", "12%", "text", "=A1+1", "=A1:A2", "1,234", "TRUE", "-", "=", "#REF!", " 5", "+5", "x=1"];
        foreach (var code in (string?[])[null, "0.00", "@", "yyyy\\-mm\\-dd"])
        {
            var (pasted, entered) = (Sample(), Sample());
            foreach (var book in (EditBook[])[pasted, entered])
            {
                Done(book.Set("K1", 1));
                if (code is not null)
                {
                    Done(book.Style("K1:K30", StyleWith(book, code: code)));
                }
            }

            Done(pasted.Editor.PasteText(Nth(0), At("K1"), string.Join('\n', typed), s_english));
            for (var row = 0; row < typed.Length; row++)
            {
                var outcome = entered.Editor.Enter(Nth(0), new CellRef(row, 10), typed[row], s_english);
                if (outcome.Refusal == EditRefusal.BadFormula)
                {
                    Done(entered.Editor.SetValues(Nth(0), new CellRef(row, 10), Row(typed[row])));
                }
            }

            pasted.Run();
            entered.Run();
            AssertSame(entered.Workbook, pasted.Workbook);
        }
    }

    // Excel leaves alone what a line does not reach, and takes an empty field for an empty cell.
    [Fact]
    public void AShortLineLeavesTheRestAlone()
    {
        var book = Sample();
        Done(book.Set("K1", 1, 2, 3));
        Done(book.Set("K2", 4, 5, 6));
        Done(book.Style("K2", Red));

        Done(book.Editor.PasteText(Nth(0), At("K1"), "a\t\tc\n\n", s_english));

        Assert.Equal([CellValue.Str("a"), default, CellValue.Str("c")], Values(book, "K1", "L1", "M1"));
        Assert.Equal([default, CellValue.Num(5), CellValue.Num(6)], Values(book, "K2", "L2", "M2"));
        Assert.Equal(Red, book.StyleOf("K2"));
        Done(book.Editor.Undo());
        Assert.Equal([CellValue.Num(1), CellValue.Num(2), CellValue.Num(3), CellValue.Num(4)], Values(book, "K1", "L1", "M1", "K2"));

        // An array formula goes when all of it is replaced.
        Done(book.Editor.PasteText(Nth(0), At("D1"), "1\t2\n3\n4", s_english));
        Assert.Equal((null, CellValue.Num(3), CellValue.Num(36)), (book.FormulaOf("D1"), book["D2"], book["E2"]));

        // Under merged cells there is no place, which an empty field does not need.
        Done(book.Editor.PasteText(Nth(0), At("G1"), "a\t\tc", s_english));
        Assert.Equal((CellValue.Str("a"), default, CellValue.Str("c")), (book["G1"], book["H1"], book["I1"]));
        book.Run();
        HistoryTests.AssertCalculated(book);
    }

    // The rows and columns of a text are found again in a format of their own.
    [Fact]
    public void PastedCellsTakeTheStyleOfTheirRowAndColumn()
    {
        var book = Sample();

        Done(book.Editor.PasteText(Nth(0), At("F6"), "1\t2\n\t3", s_english));

        Assert.Equal((Red, 0, Bold, Bold), (book.StyleOf("F6"), book.StyleOf("G6"), book.StyleOf("F7"), book.StyleOf("G7")));
        book.Run();
        HistoryTests.AssertCalculated(book);
    }

    public static TheoryData<string> Pastes() => ["cells", "arrays", "twice", "values", "formulas", "formats", "transposed", "transposed text", "sheet", "rows", "columns", "text"];

    // Pasted cells are copied ones: nothing says that they went through bytes, but for the colour rules and links that these do not have, and for a validation, which
    // copies on its sheet belong to while pasted cells have one of their own.
    [Theory]
    [MemberData(nameof(Pastes))]
    public void AFragmentOfTheSameWorkbookIsACopy(string name)
    {
        var books = new[] { WithoutRules(), WithoutRules(), WithoutRules() };
        if (name != "sheet")
        {
            Array.ForEach(books, book => book.Sheet.Validations.Clear());
        }

        var (copied, pasted, original) = (books[0], books[1], books[2]);
        var (cells, to, what, toSheet) = name switch
        {
            "cells" => (Range("A1:D8"), Range("J5"), PasteWhat.All, 0),
            "arrays" => (Range("C1:D2"), Range("J5"), PasteWhat.All, 0),
            "twice" => (Range("A1:B2"), Range("J1:O8"), PasteWhat.All, 0),
            "values" => (Range("A1:E8"), Range("J5"), PasteWhat.Values, 0),
            "formulas" => (Range("A1:D8"), Range("J10"), PasteWhat.Formulas, 0),
            "formats" => (Range("A1:G8"), Range("J5"), PasteWhat.Formats, 0),
            "transposed" => (Range("A1:B8"), Range("J5"), PasteWhat.Transposed, 0),
            "transposed text" => (Range("E3:G7"), Range("J5"), PasteWhat.Transposed, 0),
            "sheet" => (Range("A1:H8"), Range("B3"), PasteWhat.All, 1),
            "rows" => (Rows("A6:A7"), Rows("A10:A13"), PasteWhat.All, 0),
            "columns" => (Columns("F1:G1"), Columns("K1:N1"), PasteWhat.All, 0),
            _ => (Range("E1:G3"), Range("K1"), PasteWhat.All, 0),
        };

        Done(copied.Editor.Copy(Nth(0), cells, Nth(toSheet), to, what));
        var fragment = Fragment(pasted, cells);
        Done(pasted.Editor.Paste(Nth(toSheet), to, fragment, what));
        copied.Run();
        pasted.Run();
        AssertSame(copied.Workbook, pasted.Workbook);
        HistoryTests.AssertCalculated(pasted);
        for (var i = 0; i < 2; i++)
        {
            Done(pasted.Editor.Undo());
            pasted.Run();
            AssertSame(original.Workbook, pasted.Workbook);
            Done(pasted.Editor.Redo());
            pasted.Run();
            AssertSame(copied.Workbook, pasted.Workbook);
        }
    }

    [Fact]
    public void AFragmentKeepsTheStylesOfItsWorkbook()
    {
        var book = Sample();
        var style = StyleWith(book, code: "0.000", font: "<font><b/></font>");
        Done(book.Style("K1", style));
        var fragment = Fragment(book, Range("K1"));
        var count = book.Workbook.Styles.CellFormats.Count;

        Done(book.Editor.Paste(Nth(1), At("B2"), fragment, PasteWhat.All));

        Assert.Equal((style, count), (Shown(book.Workbook.Sheets[1], At("B2")), book.Workbook.Styles.CellFormats.Count));
    }

    // The fragment is the cells as they were copied, whatever becomes of them.
    [Fact]
    public void AFragmentIsWhatWasCopied()
    {
        var book = Sample();
        var fragment = Fragment(book, Range("A2:B3"));
        Done(book.Clear("A2:B3", ClearWhat.All));

        Done(book.Editor.Paste(Nth(0), At("K2"), fragment, PasteWhat.All));

        Assert.Equal((CellValue.Num(2), "K2*2"), (book["K2"], book.FormulaOf("L2")));

        // Where a shift was taken back, the cells are again where the formulas expect them.
        Done(book.Editor.Insert(Nth(0), Range("A1"), ShiftKind.InsertRows));
        Assert.Equal(EditRefusal.CannotMove, book.Editor.Paste(Nth(0), At("K10"), fragment, PasteWhat.All).Refusal);
        Done(book.Editor.Paste(Nth(0), At("K10"), fragment, PasteWhat.Values));
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Done(book.Editor.Paste(Nth(0), At("K10"), fragment, PasteWhat.All));
    }

    // A text with formats in it keeps them where they are known.
    [Fact]
    public void AFormattedTextKeepsItsRunsInItsWorkbook()
    {
        var book = Sample();
        const string Runs = "<r><rPr><b/></rPr><t>bo</t></r><r><t>ld</t></r>";
        var id = book.Workbook.Strings.AddRich("bold", Runs);
        book.Sheet.Cells.Set(0, 10, CellValue.Str("bold"));
        book.Sheet.Cells.SetTextId(0, 10, id);
        var fragment = Fragment(book, Range("K1"));

        Done(book.Editor.Paste(Nth(0), At("K5"), fragment, PasteWhat.All));
        Assert.Equal(id, book.Sheet.Cells.TextId(4, 10));

        var other = Blank();
        Done(other.Editor.Paste(Nth(0), At("K5"), fragment, PasteWhat.All));
        Assert.Equal((CellValue.Str("bold"), null), (other["K5"], other.Workbook.Strings.RichXmlOf(other.Sheet.Cells.TextId(4, 10))));
    }

    [Fact]
    public async Task AFragmentPastesIntoAnotherWorkbookWithItsFormats()
    {
        var source = Sample();
        const string Font = "<font><b/><sz val=\"14\"/><color rgb=\"FFFF0000\"/><name val=\"Arial\"/></font>";
        const string Fill = "<fill><patternFill patternType=\"solid\"><fgColor theme=\"4\" tint=\"0.5\"/><bgColor indexed=\"64\"/></patternFill></fill>";
        const string Border = "<border><left style=\"thin\"><color auto=\"1\"/></left><right/><top/><bottom/><diagonal/></border>";
        var style = StyleWith(source, "#,##0.000", Font, Fill, Border, "<xf quotePrefix=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" wrapText=\"1\"/></xf>");
        Done(source.Style("A2:B3", style));
        Done(source.Style("E3", StyleWith(source, code: "0.00")));
        source.Run();
        var fragment = Fragment(source, Range("A1:H8"), "A1:B8");

        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "book.xlsx");
        await File.WriteAllBytesAsync(path, new XlsxBuilder().Formats(1).Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>").Build(), TestContext.Current.CancellationToken);
        using var file = XlsxFile.Open(path);
        file.ReadAll(TestContext.Current.CancellationToken);
        var book = new EditBook(file.Workbook);
        var strings = book.Workbook.Strings.Count;

        Done(book.Editor.Paste(Nth(0), At("C3"), fragment, PasteWhat.All));
        book.Run();

        Assert.Equal((CellValue.Num(1), CellValue.Num(8), CellValue.Num(16)), (book["C3"], book["C10"], book["D10"]));
        Assert.Equal(("C4*2", 1), (book.FormulaOf("D4"), book.Sheet.Validations.Count));
        var (styles, id) = (book.Workbook.Styles, book.StyleOf("C4"));
        var format = styles.CellFormats[id];
        Assert.Equal(id, book.StyleOf("D5"));
        Assert.Equal("#,##0.000", styles.NumberFormats[format.NumberFormatId]);
        Assert.Contains("<b />", styles.Fonts[format.FontId].Xml, StringComparison.Ordinal);
        Assert.Contains("theme=\"4\"", styles.Fills[format.FillId].Xml, StringComparison.Ordinal);
        Assert.Contains("thin", styles.Borders[format.BorderId].Xml, StringComparison.Ordinal);
        Assert.Contains("center", format.Xml, StringComparison.Ordinal);
        Assert.True(format.FillId > 1);
        Assert.Equal(0, book.StyleOf("C3"));
        HistoryTests.AssertCalculated(book);

        // Again: nothing is added twice, not even after a save has written the entries in its form.
        await SaveAndCompare(file);
        var counts = Counts(styles);
        Done(book.Editor.Paste(Nth(0), At("M3"), fragment, PasteWhat.All));
        Assert.Equal((counts, id), (Counts(styles), book.StyleOf("M4")));
        book.Run();
        await SaveAndCompare(file);
        KeepForExcel("pasted from another workbook", await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        while (book.Editor.CanUndo)
        {
            Done(book.Editor.Undo());
        }

        book.Run();
        await SaveAndCompare(file);
        Assert.Equal(CellValue.Num(1), book["A1"]);
    }

    // The usual look of a cell is that of the workbook it is in.
    [Fact]
    public void AnUnformattedCellTakesTheLookOfItsNewWorkbook()
    {
        var (source, book) = (Blank(), Blank());
        source.Workbook.Styles.AddFont("<font><sz val=\"11\"/><name val=\"Aptos\"/></font>");
        book.Workbook.Styles.AddFont("<font><sz val=\"10\"/><name val=\"Arial\"/></font>");
        source.Workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        book.Workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        var percent = source.Workbook.Styles.AddCellFormat(new CellFormat(9, 0, 0, 0, 0, "<xf applyNumberFormat=\"1\"/>"));
        Done(source.Set("A1", 1, 0.5));
        Done(source.Style("B1", percent));

        Done(book.Editor.Paste(Nth(0), At("A1"), Fragment(source, Range("A1:B1")), PasteWhat.All));

        Assert.Equal((0, 1, 1), (book.StyleOf("A1"), book.StyleOf("B1"), book.Workbook.Styles.Fonts.Count));
        Assert.Equal((9, 0), (book.Workbook.Styles.CellFormats[1].NumberFormatId, book.Workbook.Styles.CellFormats[1].FontId));
    }

    [Theory]
    [MemberData(nameof(Foreign))]
    public void WhatWouldMeanSomethingElseInAnotherWorkbookIsRefused(string name)
    {
        var (change, what, refusal) = s_foreign[name];
        var source = Sample();
        change(source);
        source.Run();
        var fragment = Fragment(source, Range("K1:L2"));

        AssertRefused(refusal, () => Sample(), book => book.Editor.Paste(Nth(0), At("K1"), fragment, what));

        // The values mean the same everywhere, but for the days. They may be none, or not calculated.
        var values = Sample().Editor.Paste(Nth(0), At("K1"), fragment, PasteWhat.Values);
        Assert.Equal(name == "a day of another calendar", values.Refusal == EditRefusal.CannotMove);

        // It is the other workbook that is in the way, unless what is named is nowhere.
        if (name is not ("a table" or "a link to a third workbook"))
        {
            Done(source.Editor.Paste(Nth(0), At("K10"), fragment, what));
        }
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public void EveryRefusalLeavesTheWorkbookAsItWas(string name)
    {
        var (refusal, make, edit) = s_refused[name];
        AssertRefused(refusal, () => make(), book =>
        {
            var counts = Counts(book.Workbook.Styles);
            var outcome = edit(book);
            Assert.Equal(counts, Counts(book.Workbook.Styles));
            return outcome;
        });
    }

    [Fact]
    public void WhatAFragmentCannotHoldIsNotWritten()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        for (var row = 0; row <= CellFragment.MaxCells; row++)
        {
            sheet.Cells.Set(row, 0, CellValue.Num(row));
        }

        for (var row = 0; row < 300; row++)
        {
            sheet.Cells.Set(row, 1, CellValue.Str(new string('ä', SheetLimits.MaxText)));
        }

        workbook.MarkClean();
        var book = new EditBook(workbook);
        Assert.Null(CellFragment.Write(workbook, book.Calculator, Nth(0), Columns("A1")));
        Assert.Null(CellFragment.Write(workbook, book.Calculator, Nth(0), Range("B1:B300")));
        var bytes = CellFragment.Write(workbook, book.Calculator, Nth(0), Range("A1:A" + CellFragment.MaxCells));
        Assert.True(CellFragment.TryRead(bytes, out var fragment));
        Assert.Equal(CellFragment.MaxCells, fragment.Cells.Count);
        sheet.IsLoaded = false;
        Assert.Null(CellFragment.Write(workbook, book.Calculator, Nth(0), Range("A1")));
        Assert.Null(TabText.Write(workbook, Nth(0), Range("A1"), s_english));
    }

    [Fact]
    public void ACutOffOrOversizedFragmentIsRefused()
    {
        var bytes = Bytes(Sample(), Range("A1:H8"));
        Assert.True(CellFragment.TryRead(bytes, out _));
        for (var length = 0; length < bytes.Length; length++)
        {
            AssertNotRead(bytes[..length]);

            // The same with a length that says so.
            AssertNotRead(WithLength(bytes[..length]));
        }

        AssertNotRead(WithLength([.. bytes, 0]));
        AssertNotRead(new byte[CellFragment.MaxBytes + 1]);
        var next = (byte[])bytes.Clone();
        next[CellFragment.Mark.Length - 1]++;
        AssertNotRead(next);
    }

    // Each count of a fragment with only that claims more than there can be, and more than there is.
    [Theory]
    [InlineData(int.MaxValue + 1L)]
    [InlineData(uint.MaxValue)]
    [InlineData(long.MaxValue)]
    [InlineData(200_000)]
    [InlineData(100_000)]
    public void AHeaderThatClaimsManyCellsTakesNoMemory(long count)
    {
        for (var place = 0; place < 7; place++)
        {
            var writer = Header();
            for (var i = 0; i < 7; i++)
            {
                writer.Number(i == place ? count : 0);
            }

            // Something that could be the first of them.
            writer.Raw(new byte[64]);
            AssertNotRead(WithLength(writer.Written.ToArray()));
        }

        var name = new FragmentWriter();
        name.Raw(CellFragment.Mark);
        name.Raw(new byte[sizeof(int) + 16]);
        name.Number(0);
        name.Number(1);
        name.Number(count);
        AssertNotRead(WithLength(name.Written.ToArray()));
    }

    // Between the name of the sheet and the flags stand the sheets and the names of the formulas.
    [Theory]
    [InlineData(long.MaxValue)]
    [InlineData(int.MaxValue)]
    [InlineData(16_384)]
    public void AListOfNamesThatIsNotThereTakesNoMemory(long count)
    {
        for (var place = 0; place < 2; place++)
        {
            var writer = new FragmentWriter();
            writer.Raw(CellFragment.Mark);
            writer.Raw(new byte[sizeof(int) + 16]);
            writer.Number(0);
            writer.Number(1);
            writer.Text("Sheet1");
            writer.Number(place == 0 ? count : 0);
            writer.Number(place == 1 ? count : 0);
            writer.Raw(new byte[64]);
            AssertNotRead(WithLength(writer.Written.ToArray()));
        }
    }

    [Fact]
    public void WhatNoWorkbookHasIsRefused()
    {
        // The lists are rows, columns, merged cells, array formulas, shared formulas, cells and validations.
        Assert.True(CellFragment.TryRead(WithLength(Lists(7, 0, _ => { })), out _));
        AssertNotRead(WithLength(Lists(5, 1, writer => { writer.Number(0); writer.Byte(1); writer.Number(0); writer.Raw(BitConverter.GetBytes(double.NaN)); })));
        AssertNotRead(WithLength(Lists(5, 1, writer => { writer.Number(0); writer.Byte(8); writer.Number(0); writer.Text("1+"); })));
        AssertNotRead(WithLength(Lists(5, 1, writer => { writer.Number(0); writer.Byte(8); writer.Number(0); writer.Text("1+" + new string('1', 9_000)); })));
        AssertNotRead(WithLength(Lists(5, 1, writer => { writer.Number(0); writer.Byte(2); writer.Number(0); writer.Text(new string('x', SheetLimits.MaxText + 1)); })));
        AssertNotRead(WithLength(Lists(5, 1, writer => { writer.Number(0); writer.Byte(1); writer.Number(9); writer.Double(1); })));
        AssertNotRead(WithLength(Lists(5, 1, writer => { writer.Number(400); writer.Byte(1); writer.Number(0); writer.Double(1); })));
        AssertNotRead(WithLength(Lists(5, 1, writer => { writer.Number(0); writer.Byte(0x11); writer.Number(0); writer.Double(1); writer.Number(0); })));
        AssertNotRead(WithLength(Lists(2, 2, writer => { writer.Range(Range("A1:B2")); writer.Range(Range("B2:C3")); })));
        AssertNotRead(WithLength(Lists(2, 1, writer => writer.Range(Range("X1:Y2")))));
        AssertNotRead(WithLength(Lists(3, 2, writer => { foreach (var range in (string[])["A1:B2", "B1:B1"]) { writer.Range(Range(range)); writer.Text("1"); writer.Text(string.Empty); } })));
        AssertNotRead(WithLength(Lists(6, 1, writer => { writer.Byte(3); writer.Byte(0); writer.Byte(0); writer.Number(0); writer.Number(1); writer.Range(Range("A1")); })));

        // The same as a cell that is one.
        Assert.True(CellFragment.TryRead(WithLength(Lists(5, 1, writer => { writer.Number(0); writer.Byte(8); writer.Number(0); writer.Text("1+1"); })), out _));
    }

    // Whatever is changed in a fragment, it is refused or it is one: it can be pasted, taken back, and saved.
    [Fact]
    public async Task ADamagedFragmentDoesNoHarm()
    {
        var source = Sample();
        Done(source.Style("A2:B3", StyleWith(source, "#,##0.000", "<font><b/><sz val=\"14\"/></font>", "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF00FF00\"/></patternFill></fill>")));
        source.Run();
        var bytes = Bytes(source, Range("A1:H8"));
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "book.xlsx");
        await File.WriteAllBytesAsync(path, new XlsxBuilder().Formats(1).Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>").Build(), TestContext.Current.CancellationToken);
        using var file = XlsxFile.Open(path);
        file.ReadAll(TestContext.Current.CancellationToken);
        var (random, book, read, pasted, most) = (new Random(4242), new EditBook(file.Workbook), 0, 0, 0L);
        for (var i = 0; i < 8_000; i++)
        {
            var damaged = (byte[])bytes.Clone();
            for (var changes = random.Next(1, 4); changes > 0; changes--)
            {
                damaged[random.Next(CellFragment.Mark.Length + sizeof(int), damaged.Length)] = (byte)random.Next(256);
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            var isRead = CellFragment.TryRead(damaged, out var fragment);
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, MostBytes);
            if (!isRead)
            {
                continue;
            }

            read++;
            var (target, what) = (i % 2 == 0 ? book : source, (PasteWhat)(i % 5));
            before = GC.GetAllocatedBytesForCurrentThread();
            var outcome = target.Editor.Paste(Nth(0), At("K1"), fragment!, what);
            most = Math.Max(most, GC.GetAllocatedBytesForCurrentThread() - before);
            if (!outcome.IsDone)
            {
                continue;
            }

            pasted++;
            target.Run();
            if (target == book && pasted % 50 == 0)
            {
                await SaveAndCompare(file);
            }

            Done(target.Editor.Undo());
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{read} read, {pasted} pasted, {most} bytes at most");
        Assert.InRange(most, 0, 4 * MostBytes);
        Assert.InRange(pasted, 500, 8_000);
        Assert.Equal((CellValue.Num(1), default), (book["A1"], book["K1"]));
    }

    [Fact]
    public void FormulasOfAFragmentHaveABound()
    {
        // One text of 8,000 characters, which 190,000 cells have, each read from its place, is 1.4 billion of them.
        var writer = Header(Range("A1:A190000"));
        for (var i = 0; i < 4; i++)
        {
            writer.Number(0);
        }

        writer.Number(1);
        writer.Cell(At("A1"));
        writer.Text("#REF!+" + string.Join('+', Enumerable.Repeat("B1", 2_600)));
        writer.Number(190_000);
        for (var i = 0; i < 190_000; i++)
        {
            writer.Raw([0, 16, 0, 0]);
        }

        writer.Number(0);
        Assert.True(CellFragment.TryRead(WithLength(writer.Written.ToArray()), out var fragment));
        var book = Blank();
        var (watch, before) = (Stopwatch.StartNew(), GC.GetAllocatedBytesForCurrentThread());

        Assert.Equal(EditRefusal.TooLarge, book.Editor.Paste(Nth(0), At("A1"), fragment!, PasteWhat.All).Refusal);

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1L << 30);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 10);
    }

    // Many of everything that can be read are pasted, or refused, in a time that a user waits.
    [Theory]
    [InlineData("merges")]
    [InlineData("merges beside merges")]
    [InlineData("validations")]
    [InlineData("ranges of validations")]
    [InlineData("arrays")]
    [InlineData("arrays beside merges")]
    [InlineData("rows")]
    public void AFullFragmentIsPastedInTime(string name)
    {
        var bytes = WithLength(name switch
        {
            "merges" or "merges beside merges" => Lists(2, 50_000, writer =>
            {
                for (var row = 0; row < 50_000; row++)
                {
                    writer.Range(new CellRange(new CellRef(row, 0), new CellRef(row, 1)));
                }
            }, Range("A1:B50000")),
            "validations" => Lists(6, 16_384, writer =>
            {
                for (var row = 0; row < 16_384; row++)
                {
                    FragmentRules.Write(writer, new DataValidation([new CellRange(new CellRef(row, 0), new CellRef(row, 0))], "custom", null, "B1>1", null, []));
                }
            }, Range("A1:B50000")),
            "ranges of validations" => Lists(6, 200, writer =>
            {
                for (var i = 0; i < 200; i++)
                {
                    FragmentRules.Write(writer, new DataValidation([.. Enumerable.Range(0, 4_096).Select(row => new CellRange(new CellRef(row * 2, i), new CellRef(row * 2, i)))], "custom", null, "B1>1", null, []));
                }
            }, Range("A1:GR10000")),
            "arrays" or "arrays beside merges" => Lists(3, 60_000, writer =>
            {
                for (var row = 0; row < 60_000; row++)
                {
                    writer.Range(new CellRange(new CellRef(row, 0), new CellRef(row, 1)));
                    writer.Text("C1:D1*2");
                    writer.Text(string.Empty);
                }
            }, Range("A1:B60000")),
            _ => Lists(0, 60_000, writer =>
            {
                for (var row = 0; row < 60_000; row++)
                {
                    writer.Raw([0, 1, 0]);
                    writer.Double(20);
                }
            }, Rows("A1:A60000")),
        });
        Assert.True(CellFragment.TryRead(bytes, out var fragment));
        var book = Blank();
        for (var row = 0; name.EndsWith("beside merges", StringComparison.Ordinal) && row < 50_000; row++)
        {
            book.Sheet.Merges.Add(new CellRange(new CellRef(row, 3), new CellRef(row, 4)));
        }

        var watch = Stopwatch.StartNew();
        var outcome = book.Editor.Paste(Nth(0), At("A1"), fragment, PasteWhat.All);
        if (outcome.IsDone)
        {
            Done(book.Editor.Undo());
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{outcome.Refusal} after {watch.ElapsedMilliseconds} ms");
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 10);
    }

    // The time to make a tree of nested elements grows with the square of their depth.
    [Theory]
    [InlineData(40)]
    [InlineData(290_000)]
    public void NestedStylesAreRefusedAtOnce(int depth)
    {
        foreach (var name in (string[])["font", "x"])
        {
            var nested = string.Concat(Enumerable.Repeat($"<{name[..1]}>", depth)) + string.Concat(Enumerable.Repeat($"</{name[..1]}>", depth));
            var writer = Header(styles: $"<styles><parts><{name}>{nested}</{name}></parts><codes/><formats><xf/></formats></styles>");
            Lists(writer, 0, 0, _ => { });
            var bytes = WithLength(writer.Written.ToArray());
            var watch = Stopwatch.StartNew();

            Assert.False(CellFragment.TryRead(bytes, out _));

            Assert.InRange(watch.Elapsed.TotalSeconds, 0, 2);
        }
    }

    // Reading a formula takes no more memory for each of its prefixes.
    [Fact]
    public void ManyPrefixesOfAFunctionAreReadInTime()
    {
        var formula = string.Concat(Enumerable.Repeat("_xlfn.", 5_400)) + "SUM(1)";
        var before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(FormulaProblem.None, FormulaText.Check(formula));

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 4L << 20);
        var bytes = WithLength(Lists(4, 240, writer =>
        {
            for (var i = 0; i < 240; i++)
            {
                writer.Cell(At("A1"));
                writer.Text(formula);
            }
        }));
        before = GC.GetAllocatedBytesForCurrentThread();
        Assert.True(CellFragment.TryRead(bytes, out _));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 512L << 20);
    }

    [Theory]
    [InlineData("looks")]
    [InlineData("number formats")]
    public void ManyStylesAreAddedInTime(string name)
    {
        const int Count = 37_000;
        var (codes, formats) = (new StringBuilder(), new StringBuilder());
        for (var i = 0; i < Count; i++)
        {
            if (name == "looks")
            {
                formats.Append(CultureInfo.InvariantCulture, $"<xf><alignment textRotation=\"{i % 181}\" indent=\"{i / 181}\"/></xf>");
            }
            else
            {
                codes.Append(CultureInfo.InvariantCulture, $"<code value=\"0.0&quot;{i}&quot;\"/>");
                formats.Append(CultureInfo.InvariantCulture, $"<xf code=\"{i + 1}\"/>");
            }
        }

        var text = $"<styles><parts/><codes>{codes}</codes><formats><xf/>{formats}</formats></styles>";
        Assert.InRange(text.Length, 0, FragmentStyles.MaxLength);
        var styles = FragmentStyles.Read(text)!;
        Assert.Equal(Count + 1, styles.Count);
        var (table, watch) = (Blank().Workbook.Styles, Stopwatch.StartNew());

        Assert.Equal(EditRefusal.None, FragmentStyles.AddTo(table, styles, out var ids));
        Assert.Equal(EditRefusal.None, FragmentStyles.AddTo(table, styles, out var again));

        TestContext.Current.TestOutputHelper?.WriteLine($"twice in {watch.ElapsedMilliseconds} ms");
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 10);
        Assert.Equal((Count + 1, Count + 1), (ids.Distinct().Count(), table.CellFormats.Count));
        Assert.Equal(ids, again);
    }

    // Says what does not come along, also when nothing else would.
    [Fact]
    public void APasteSaysWhatItLeavesOut()
    {
        var source = Sample();
        source.Sheet.Unknown.Elements.Add(new UnknownElement("protectedRanges", $"<protectedRanges xmlns=\"{Main}\"><protectedRange sqref=\"A2:A3\" name=\"x\"/></protectedRanges>"));
        var id = source.Workbook.Strings.AddRich("bold", "<r><rPr><b/></rPr><t>bold</t></r>");
        source.Sheet.Cells.Set(0, 10, CellValue.Str("bold"));
        source.Sheet.Cells.SetTextId(0, 10, id);
        LeftOut Of(EditBook book, string cells, PasteWhat what, EditRefusal refusal = EditRefusal.None)
        {
            var outcome = book.Editor.Paste(Nth(0), At("M1"), Fragment(source, Range(cells)), what);
            Assert.Equal(refusal, outcome.Refusal);
            return outcome.LeftOut;
        }

        Assert.Equal(LeftOut.ColorRules | LeftOut.Links | LeftOut.ProtectedRanges, Of(Sample(), "A1:A8", PasteWhat.All));
        Assert.Equal(LeftOut.ColorRules | LeftOut.Links, Of(Sample(), "A4:A8", PasteWhat.Transposed));
        Assert.Equal(LeftOut.ColorRules, Of(Sample(), "A8", PasteWhat.All));
        Assert.Equal(LeftOut.ColorRules, Of(Sample(), "A5", PasteWhat.Formats, EditRefusal.Nothing));
        Assert.Equal(LeftOut.None, Of(Sample(), "A5", PasteWhat.Values));
        Assert.Equal(LeftOut.None, Of(Sample(), "B1:B2", PasteWhat.All));
        Assert.Equal(LeftOut.TextFormats, Of(Sample(), "K1", PasteWhat.Values));

        // In its own workbook a text keeps its formats, and the rest is not in the fragment there either.
        Assert.Equal(LeftOut.None, Of(source, "K1", PasteWhat.All));
        Assert.Equal(LeftOut.Links | LeftOut.ColorRules, Of(source, "A5", PasteWhat.All));
    }

    // The first format of a workbook is how all its cells look that say nothing, so a value would be shown as another one with that of the other workbook.
    [Fact]
    public void AnUnformattedCellKeepsItsNumberFormat()
    {
        static EditBook Book(int number)
        {
            var book = Blank();
            book.Workbook.Styles.AddFont("<font><sz val=\"11\"/><name val=\"Calibri\"/></font>");
            book.Workbook.Styles.AddCellFormat(new CellFormat(number, 0, 0, 0, 0, "<xf/>"));
            Done(book.Set("A1", 0.5));
            return book;
        }

        foreach (var (from, to, expected) in ((int, int, string)[])[(9, 0, "50%"), (0, 9, "0.5"), (9, 9, "50%"), (2, 9, "0.50"), (0, 0, "0.5")])
        {
            var (source, book) = (Book(from), Book(to));
            Done(book.Editor.Paste(Nth(0), At("C3"), Fragment(source, Range("A1")), PasteWhat.All));

            Assert.Equal(expected + "\r\n", TabText.Write(book.Workbook, Nth(0), Range("C3"), s_english));
            Assert.Equal(from == to ? 1 : 2, book.Workbook.Styles.CellFormats.Count);
        }
    }

    // The dates of eastern languages have numbers without a code.
    [Theory]
    [InlineData(14, true)]
    [InlineData(27, true)]
    [InlineData(36, true)]
    [InlineData(50, true)]
    [InlineData(58, true)]
    [InlineData(81, true)]
    [InlineData(4, false)]
    [InlineData(44, false)]
    public void ADayOfAnotherCalendarIsKnownByItsNumberFormat(int number, bool isDate)
    {
        var source = Blank();
        source.Workbook.Date1904 = true;
        Done(source.Set("A1", 45_000));
        Done(source.Style("A1", source.Workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>")) + source.Workbook.Styles.AddCellFormat(new CellFormat(number, 0, 0, 0, 0, "<xf/>"))));

        Assert.Equal(isDate ? EditRefusal.CannotMove : EditRefusal.None, Blank().Editor.Paste(Nth(0), At("A1"), Fragment(source, Range("A1")), PasteWhat.All).Refusal);
    }

    [Fact]
    public void RangesOfTwoListsThatTouchAreFound()
    {
        Assert.False(Rectangles.AnyOverlap([], [Range("A1:B2")]));
        Assert.False(Rectangles.AnyOverlap([Range("A1:B2"), Range("B2:C3")], [Range("C1:D1"), Range("A3:A9"), Range("A3:A4")]));
        Assert.True(Rectangles.AnyOverlap([Range("A1:A9"), Range("A2:A3")], [Range("A8:A8")]));
        Assert.True(Rectangles.AnyOverlap([Range("C3:D4")], [Range("A1:XFD3")]));
    }

    [Fact]
    public void RangesThatTouchAreFound()
    {
        Assert.True(Rectangles.AreApart([]));
        Assert.True(Rectangles.AreApart([Range("A1:B2"), Range("C1:D9"), Range("A3:B9"), Range("E1:E1")]));
        Assert.False(Rectangles.AreApart([Range("C3:D4"), Range("A1:C3")]));
        Assert.False(Rectangles.AreApart([Range("A1:XFD1"), Range("F1:F1048576")]));
        Assert.False(Rectangles.AreApart([Range("B2:B9"), Range("A5:C5")]));
    }

    private static EditOutcome PasteHere(EditBook book, string cells, string to, PasteWhat what = PasteWhat.All, int toSheet = 0) =>
        book.Editor.Paste(Nth(toSheet), Range(to), Fragment(book, Range(cells)), what);

    // Changes the book before it is known how it was, so the shift is there already.
    private static EditOutcome PasteAfterAShift(EditBook book)
    {
        var writer = Bytes(book, Range("B2:B3"));

        // The number of the places stands behind the identifier.
        writer[CellFragment.Mark.Length + sizeof(int) + 16]++;
        Assert.True(CellFragment.TryRead(writer, out var fragment));
        return book.Editor.Paste(Nth(0), At("K2"), fragment, PasteWhat.All);
    }

    private static byte[] Bytes(EditBook book, CellRange cells) =>
        CellFragment.Write(book.Workbook, book.Calculator, Nth(0), cells) ?? throw new InvalidOperationException("The cells have no fragment.");

    /// <summary>Cells of a book through their bytes. <paramref name="part"/> is the part of them that is wanted.</summary>
    internal static CellFragment Fragment(EditBook book, CellRange cells, string? part = null)
    {
        Assert.True(CellFragment.TryRead(Bytes(book, part is null ? cells : Range(part)), out var fragment));
        return fragment;
    }

    private static EditBook Blank()
    {
        var workbook = new Workbook();
        workbook.AddSheet("Sheet1");
        workbook.MarkClean();
        return new EditBook(workbook);
    }

    // Colour rules and links are not in a fragment.
    private static EditBook WithoutRules()
    {
        var book = Sample();
        book.Sheet.ConditionalFormats.Clear();
        book.Sheet.Hyperlinks.Clear();
        return book;
    }

    private static void WithName(EditBook book, SheetId? sheet)
    {
        book.Workbook.Names.Add(new DefinedName("Rate", sheet, "10", false, []));
        book.Calculator.Reset();
    }

    private static int DateStyle(EditBook book) => book.Workbook.Styles.AddCellFormat(new CellFormat(14, 0, 0, 0, 0, "<xf/>"));

    private static int StyleWith(EditBook book, string? code = null, string? font = null, string? fill = null, string? border = null, string xml = "<xf/>")
    {
        var styles = book.Workbook.Styles;

        // The first entries are the usual ones.
        while (styles.Fonts.Count == 0)
        {
            styles.AddFont("<font><sz val=\"11\"/><name val=\"Calibri\"/></font>");
        }

        while (styles.Fills.Count < 2)
        {
            styles.AddFill($"<fill><patternFill patternType=\"{(styles.Fills.Count == 0 ? "none" : "gray125")}\"/></fill>");
        }

        while (styles.Borders.Count == 0)
        {
            styles.AddBorder("<border/>");
        }

        return styles.AddCellFormat(new CellFormat(
            code is null ? 0 : styles.AddNumberFormat(code), font is null ? 0 : styles.AddFont(font), fill is null ? 0 : styles.AddFill(fill), border is null ? 0 : styles.AddBorder(border), 0, xml));
    }

    private static (int, int, int, int, int, long) Counts(StyleTable styles) =>
        (styles.CellFormats.Count, styles.Fonts.Count, styles.Fills.Count, styles.Borders.Count, styles.NumberFormats.Count, styles.Revision);

    private static CellValue[] Values(EditBook book, params string[] cells) => Array.ConvertAll(cells, cell => book[cell]);

    // A list in K1:K6 of which a filter hides the rows 3, 4 and 6.
    private static EditBook Filtered() => With(book =>
    {
        for (var row = 1; row <= 6; row++)
        {
            Done(book.Set("K" + row, row));
        }

        Done(book.Editor.SetHidden(Nth(0), 2, 2, rows: true, hidden: true));
        Done(book.Editor.SetHidden(Nth(0), 5, 1, rows: true, hidden: true));
        book.Sheet.Unknown.Elements.Add(new UnknownElement("autoFilter",
            $"<autoFilter ref=\"K1:K6\" xmlns=\"{Main}\"><filterColumn colId=\"0\"><filters><filter val=\"2\"/><filter val=\"5\"/></filters></filterColumn></autoFilter>"));
        book.Run();
    });

    /// <summary>The start of a fragment up to its lists, with one style.</summary>
    private static FragmentWriter Header(CellRange? range = null, string styles = "<styles><parts/><codes/><formats><xf/></formats></styles>")
    {
        var writer = new FragmentWriter();
        writer.Raw(CellFragment.Mark);
        writer.Raw(new byte[sizeof(int) + 16]);
        writer.Number(0);
        writer.Number(1);
        writer.Text("Sheet1");
        writer.Number(0);
        writer.Number(0);
        writer.Number(0);
        writer.Range(range ?? Range("A1:J10"));
        writer.Text(styles);
        return writer;
    }

    /// <summary>A fragment whose lists are empty but for one.</summary>
    private static byte[] Lists(int place, int count, Action<FragmentWriter> write, CellRange? range = null)
    {
        var writer = Header(range);
        Lists(writer, place, count, write);
        return writer.Written.ToArray();
    }

    private static void Lists(FragmentWriter writer, int place, int count, Action<FragmentWriter> write)
    {
        for (var i = 0; i < 7; i++)
        {
            writer.Number(i == place ? count : 0);
            if (i == place)
            {
                write(writer);
            }
        }
    }

    private static byte[] WithLength(byte[] bytes)
    {
        if (bytes.Length >= CellFragment.Mark.Length + sizeof(int))
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(CellFragment.Mark.Length), bytes.Length);
        }

        return bytes;
    }

    private static void AssertNotRead(byte[] bytes)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var isRead = CellFragment.TryRead(bytes, out var fragment);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, MostBytes);
        Assert.Equal((false, null), (isRead, fragment));
    }
}
