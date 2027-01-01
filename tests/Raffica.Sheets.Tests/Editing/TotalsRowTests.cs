using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>
/// What is written into the row of totals of a table is said by the table too, in the way in which Excel does (probed 2026-12-29): it does not open the file otherwise.
/// </summary>
public sealed class TotalsRowTests
{
    private const string Sum = "<tableColumn id=\"2\" name=\"two\" totalsRowFunction=\"sum\" />";
    private const string Nothing = "<tableColumn id=\"2\" name=\"two\" />";

    private static readonly Dictionary<string, (Func<EditBook, EditOutcome> Edit, string Second)> s_edits = new(StringComparer.Ordinal)
    {
        ["a text"] = (book => book.Set("B5", "other"), Label("other")),
        ["a text with signs"] = (book => book.Set("B5", " a\nb_x0041_ "), Label(" a_x000a_b_x005f_x0041_ ")),
        ["a long text"] = (book => book.Set("B5", new string('x', 8192)), Label(new string('x', 8192))),
        ["a longer text than the table can say"] = (book => book.Set("B5", new string('x', 32_000)), Nothing),
        ["a typed text"] = (book => book.Editor.Enter(Nth(0), At("B5"), "typed", CultureInfo.InvariantCulture), Label("typed")),
        ["a pasted text"] = (book => book.Editor.PasteText(Nth(0), At("A5"), "x\ty", CultureInfo.InvariantCulture), Label("y")),
        ["nothing"] = (book => book.Clear("B5"), Nothing),
        ["a typed nothing"] = (book => book.Editor.Enter(Nth(0), At("B5"), "", CultureInfo.InvariantCulture), Nothing),
        ["a formula"] = (book => book.Formula("B5", "1+D1"), Custom("1+D1")),
        ["a typed formula"] = (book => book.Editor.Enter(Nth(0), At("B5"), "=1+D1", CultureInfo.InvariantCulture), Custom("1+D1")),
        ["a formula with signs that XML cannot hold"] = (book => book.Formula("B5", "\"a\u0001_x0041_\uffff\""), Custom("\"a_x0001__x005F_x0041__xFFFF_\"")),
        ["a copied formula with such signs"] = (book => Copy(book, "F1", "B5"), Custom("\"b_x0002_\"")),
        ["a formula with such signs moved there"] = (book => Move(book, "F1", "B5"), Custom("\"b_x0002_\"")),
        ["a function"] = (book => book.Formula("B5", "SUBTOTAL(103,Table1[two])"), "<tableColumn id=\"2\" name=\"two\" totalsRowFunction=\"count\" />"),
        ["a function of other rows"] = (book => book.Formula("B5", "SUBTOTAL(103,B2:B4)"), Custom("SUBTOTAL(103,B2:B4)")),
        ["a function of another column"] = (book => book.Formula("B5", "SUBTOTAL(109,Table1[one])"), Custom("SUBTOTAL(109,Table1[one])")),
        ["a copied text"] = (book => Copy(book, "A5", "B5"), Label("Total")),
        ["a copied array"] = (book => Copy(book, "E1", "B5"), Custom("SUM($B$2:$B$4*2)").Replace("Formula>SUM", "Formula array=\"1\">SUM", StringComparison.Ordinal)),
        ["the text itself moved away"] = (book => Move(book, "B5", "F9"), Nothing),
        ["another cell moved there"] = (book => Move(book, "A5", "B5"), Label("Total")),
        ["a number where a function is"] = (book => book.Set("B5", 7), Sum),
    };

    public static TheoryData<string> Edits => [.. s_edits.Keys];

    [Theory]
    [MemberData(nameof(Edits))]
    public async Task TheTableSaysWhatIsInItsTotals(string name)
    {
        var file = Open();
        var (book, before) = (new EditBook(file.Workbook), Open().Workbook);

        Done(s_edits[name].Edit(book));

        var xml = book.Sheet.Tables[0].Xml;
        Assert.Contains(s_edits[name].Second, xml, StringComparison.Ordinal);
        book.Run();
        KeepForExcel("totals-" + name, (await SavedPackage.SaveAsync(file)).Bytes);

        Done(book.Editor.Undo());
        StructureTests.AssertRestored(before, book.Workbook);
        Done(book.Editor.Redo());
        Assert.Equal(xml, book.Sheet.Tables[0].Xml);
    }

    [Fact]
    public void ANumberWhereNoFunctionIsIsRefused()
    {
        foreach (var edit in (Func<EditBook, EditOutcome>[])
        [
            book => book.Set("A5", 5),
            book => book.Set("A5", true),
            book => book.Set("A5", CellValue.Err(CellError.NA)),
            book => book.Editor.Enter(Nth(0), At("A5"), "5", CultureInfo.InvariantCulture),
            book => book.Editor.PasteText(Nth(0), At("A5"), "5", CultureInfo.InvariantCulture),
            book => Copy(book, "B2", "A5"),
            book => Move(book, "B6", "A5"),
        ])
        {
            var (book, before) = (new EditBook(Open().Workbook), Open().Workbook);
            var marks = book.Marks();

            Assert.Equal(EditRefusal.TableTotals, edit(book).Refusal);

            AssertSame(before, book.Workbook);
            Assert.Equal(marks, book.Marks());
        }
    }

    [Fact]
    public void WhatDidNotFitBeforeRefusesNoOtherEdit()
    {
        var book = new EditBook(Open("<c r=\"A5\"><v>5</v></c>").Workbook);

        Done(book.Set("B5", "text"));
        Done(book.Set("A5", 6));
        Done(book.Editor.Insert(Nth(0), Range("A3"), ShiftKind.InsertRows));

        Assert.Contains(Label("text"), book.Sheet.Tables[0].Xml, StringComparison.Ordinal);
    }

    [Fact]
    public void ANewNameOfTheColumnAndNewRowsKeepTheFunction()
    {
        var book = new EditBook(Open().Workbook);

        Done(book.Set("B1", "a [new] name"));
        Done(book.Editor.Insert(Nth(0), Range("A3"), ShiftKind.InsertRows));

        Assert.Equal("SUBTOTAL(109,Table1[a '[new'] name])", book.FormulaOf("B6"));
        Assert.Contains("name=\"a [new] name\" totalsRowFunction=\"sum\" />", book.Sheet.Tables[0].Xml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AColumnNamedLikeAnEscapeKeepsItsNameInTheFormulasOfTheTable()
    {
        var file = Open(formulas: true);
        var book = new EditBook(file.Workbook);

        Done(book.Set("A1", "_x0041_"));
        Done(book.Editor.Insert(Nth(0), Range("A3"), ShiftKind.InsertRows));
        Done(book.Formula("B6", "SUM(Table1[_x0041_])+1"));

        // In the cells it is as it is read; in the file, and so in the XML of the table, the first "_" is an escape.
        Assert.Equal("Table1[[#This Row],[_x0041_]]*10", book.FormulaOf("B3"));
        var xml = book.Sheet.Tables[0].Xml;
        Assert.Contains("name=\"_x005f_x0041_\"", xml, StringComparison.Ordinal);
        Assert.Contains("<calculatedColumnFormula>Table1[[#This Row],[_x005F_x0041_]]*10</calculatedColumnFormula><totalsRowFormula>SUM(Table1[_x005F_x0041_])+1</totalsRowFormula>", xml, StringComparison.Ordinal);
        book.Run();
        var saved = await SavedPackage.SaveAsync(file);
        KeepForExcel("totals-column-like-an-escape", saved.Bytes);

        // It is found by its name again.
        Done(book.Set("A1", "one"));
        Assert.Contains("<calculatedColumnFormula>Table1[[#This Row],[one]]*10</calculatedColumnFormula><totalsRowFormula>SUM(Table1[one])+1</totalsRowFormula>", book.Sheet.Tables[0].Xml, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<table")]
    [InlineData("<table xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><tableColumns><tableColumn id=\"1\" name=\"one\"/></tableColumns></table>")]
    public void WhatCannotBeSaidInATableThatCannotBeReadIsRefused(string xml)
    {
        var book = new EditBook(Open().Workbook);
        book.Sheet.Tables[0] = book.Sheet.Tables[0] with { Xml = xml };
        var marks = book.Marks();

        Assert.Equal(EditRefusal.TableTotals, book.Set("B5", "text").Refusal);
        Assert.Equal(EditRefusal.TableTotals, Copy(book, "A2", "B5").Refusal);
        Assert.Equal(marks, book.Marks());

        // Other cells have nothing to do with it.
        Done(book.Set("B3", 7));
        Done(Move(book, "B6", "F9"));
    }

    private static string Label(string text) => $"<tableColumn id=\"2\" name=\"two\" totalsRowLabel=\"{text}\" />";

    private static string Custom(string formula) => $"<tableColumn id=\"2\" name=\"two\" totalsRowFunction=\"custom\"><totalsRowFormula>{formula}</totalsRowFormula></tableColumn>";

    private static EditOutcome Copy(EditBook book, string cells, string to) => book.Editor.Copy(Nth(0), Range(cells), Nth(0), Range(to), PasteWhat.All);

    private static EditOutcome Move(EditBook book, string cells, string to) => book.Editor.Move(Nth(0), Range(cells), Nth(0), At(to));

    // A1:B5 is a table with a label and a sum at its end.
    internal static XlsxFile Open(string first = "<c r=\"A5\" t=\"inlineStr\"><is><t>Total</t></is></c>", bool formulas = false) => StructureTests.Open(new XlsxBuilder()
        .Sheet(
            "<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>one</t></is></c><c r=\"B1\" t=\"inlineStr\"><is><t>two</t></is></c><c r=\"D1\"><v>1</v></c><c r=\"E1\"><f t=\"array\" ref=\"E1\">SUM($B$2:$B$4*2)</f><v>120</v></c><c r=\"F1\" t=\"str\"><f>\"b_x0002_\"</f><v>b_x0002_</v></c></row>"
            + string.Concat(Enumerable.Range(2, 3).Select(row => $"<row r=\"{row}\"><c r=\"A{row}\"><v>{row}</v></c><c r=\"B{row}\">{(formulas ? "<f>Table1[[#This Row],[one]]*10</f>" : "")}<v>{(row - 1) * 10}</v></c></row>"))
            + $"<row r=\"5\">{first}<c r=\"B5\"><f>SUBTOTAL(109,Table1[two])</f><v>60</v></c></row><row r=\"6\"><c r=\"B6\"><v>1</v></c></row>",
            after: "<tableParts count=\"1\"><tablePart r:id=\"rId1\"/></tableParts>")
        .Part(
            "xl/tables/table1.xml",
            $"<table xmlns=\"{XlsxBuilder.Main}\" id=\"1\" name=\"Table1\" displayName=\"Table1\" ref=\"A1:B5\" totalsRowCount=\"1\"><autoFilter ref=\"A1:B4\" />"
            + $"<tableColumns count=\"2\"><tableColumn id=\"1\" name=\"one\" totalsRowLabel=\"Total\"/>{(formulas ? Sum.Replace(" />", "><calculatedColumnFormula>Table1[[#This Row],[one]]*10</calculatedColumnFormula></tableColumn>", StringComparison.Ordinal) : Sum)}</tableColumns></table>",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml",
            "xl/worksheets/sheet1.xml",
            XlsxBuilder.Rel + "/table")
        .Build());
}
