using System.Diagnostics;
using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>A text written into the header of a table is the new name of its column, in the table and in every formula that reads it.</summary>
[Collection(WallClockGroup.Name)]
public sealed class HeaderRenameTests
{
    private const string TablePart = "xl/tables/table1.xml";

    private static readonly Dictionary<string, (EditRefusal Refusal, Func<EditBook> Make, string Name)> s_refused = new(StringComparer.Ordinal)
    {
        ["the name of another column"] = (EditRefusal.TableHeader, Plain, "ONE"),
        ["no name"] = (EditRefusal.TableHeader, Plain, ""),
        ["a long name"] = (EditRefusal.TableHeader, Plain, new string('x', 256)),
        ["a control character"] = (EditRefusal.TableHeader, Plain, "a\tb"),
        ["half a character"] = (EditRefusal.TableHeader, Plain, "a\ud83d"),
        ["no character"] = (EditRefusal.TableHeader, Plain, "a\uffff"),
        ["a merged header"] = (EditRefusal.TableHeader, () => With(Plain, book => book.Sheet.Merges.Add(Range("B1:C1"))), "other"),
        ["an at sign at the start in a formula"] = (EditRefusal.TableHeader, () => Read("SUM(Table1[two])"), "@a"),
        ["a line break at the end in a formula"] = (EditRefusal.TableHeader, () => Read("SUM(Table1[two])"), "a\n"),
        ["a formula within the table"] = (EditRefusal.TableHeader, () => Read("SUM([two])"), "other"),
        ["the row of a typed formula"] = (EditRefusal.TableHeader, () => Read("Table1[@two]"), "other"),
        ["a formula that cannot be read"] = (EditRefusal.TableHeader, () => Read("Table1[two"), "other"),
        ["a name that cannot be read"] = (EditRefusal.TableHeader, () => StructureTests.WithTableNamedBy(null, "Table1[two"), "other"),
        ["a colour rule"] = (EditRefusal.TableHeader, () => With(Plain, book => book.Sheet.Unknown.Elements.Add(new UnknownElement("extLst", "<extLst><f>Table1[two]</f></extLst>"))), "other"),
        ["another sheet not loaded"] = (EditRefusal.SheetNotLoaded, () => With(Plain, book => book.Workbook.Sheets[1].IsLoaded = false), "other"),
        ["lost formulas"] = (EditRefusal.LostFormulas, () => With(Plain, book => book.Workbook.Sheets[1].HasLostFormulas = true), "other"),
    };

    public static TheoryData<string> RefusedCases => [.. s_refused.Keys];

    [Theory]
    [InlineData("SUM(Table1[two])", "SUM(Table1[a new name])")]
    [InlineData("SUM(table1[TWO])", "SUM(table1[a new name])")]
    [InlineData("SUM(Table1[[one]:[two]])", "SUM(Table1[[one]:[a new name]])")]
    [InlineData("Table1[[#This Row],[two]]*2", "Table1[[#This Row],[a new name]]*2")]
    [InlineData("SUM(Table1[[#Headers],[#Data],[two]:[two]])+Table1[[#Totals],[two]]", "SUM(Table1[[#Headers],[#Data],[a new name]:[a new name]])+Table1[[#Totals],[a new name]]")]
    [InlineData("SUM(Table1[[#All], [two]])", "SUM(Table1[[#All], [a new name]])")]
    [InlineData("SUM(Table1[one])+two+\"Table1[two]\"", "SUM(Table1[one])+two+\"Table1[two]\"")]
    [InlineData("SUM(Table1)+SUM(Table1[])+ROWS(Table1[#All])", "SUM(Table1)+SUM(Table1[])+ROWS(Table1[#All])")]
    [InlineData("SUM(Table12[two])+SUM(OtherTable1[two])+[1]Sheet1!A1", "SUM(Table12[two])+SUM(OtherTable1[two])+[1]Sheet1!A1")]
    public void FormulasAndNamesReadTheColumnByItsNewName(string formula, string expected)
    {
        foreach (var make in (Func<EditBook>[])[() => Read(formula), () => StructureTests.WithTableNamedBy(null, formula)])
        {
            var (book, before) = (make(), make().Workbook);
            var revision = book.Workbook.Sheets[1].Revision;

            Done(book.Set("B1", "a new name"));

            Assert.Equal(["one", "a new name"], book.Sheet.Tables[0].Columns);
            Assert.Contains("<tableColumn id=\"2\" name=\"a new name\"", book.Sheet.Tables[0].Xml, StringComparison.Ordinal);
            Assert.Equal(expected, book.Workbook.Names.FirstOrDefault()?.Formula ?? book.Workbook.Sheets[1].FormulaText(At("A1")));
            Assert.Equal(expected != formula && book.Workbook.Names.Count == 0, book.Workbook.Sheets[1].Revision != revision);

            Done(book.Editor.Undo());
            AssertSame(before, book.Workbook);
            Done(book.Editor.Redo());
            Assert.Equal(CellValue.Str("a new name"), book["B1"]);
            Assert.Equal(["one", "a new name"], book.Sheet.Tables[0].Columns);
        }
    }

    [Theory]
    [MemberData(nameof(RefusedCases))]
    public void ARefusedNameChangesNothing(string name)
    {
        var (refusal, make, text) = s_refused[name];
        var (book, before) = (make(), make().Workbook);
        var marks = book.Marks();

        Assert.Equal(refusal, book.Set("B1", text).Refusal);

        Assert.Equal(marks, book.Marks());
        AssertUntouched(before, book.Workbook);
    }

    // The texts Excel writes for these names (Docs/sheets-excel-check.md, "Names of columns in formulas").
    [Theory]
    [InlineData("a[b", "SUM(Table1[a'[b])", "Table1[[#This Row],[a'[b]]*2")]
    [InlineData("a]b", "SUM(Table1[a']b])", "Table1[[#This Row],[a']b]]*2")]
    [InlineData("a'b", "SUM(Table1[a''b])", "Table1[[#This Row],[a''b]]*2")]
    [InlineData("#All", "SUM(Table1['#All])", "Table1[[#This Row],['#All]]*2")]
    [InlineData("'", "SUM(Table1[''])", "Table1[[#This Row],['']]*2")]
    [InlineData("a@b,c:d.e\"f{g}(h)$i^j&k*l+m=n-o>p<q/r!s%t;u|v\\w~x?y", "SUM(Table1[a@b,c:d.e\"f{g}(h)$i^j&k*l+m=n-o>p<q/r!s%t;u|v\\w~x?y])", "Table1[[#This Row],[a@b,c:d.e\"f{g}(h)$i^j&k*l+m=n-o>p<q/r!s%t;u|v\\w~x?y]]*2")]
    [InlineData("a\nb", "SUM(Table1[a\nb])", "Table1[[#This Row],[a\nb]]*2")]
    [InlineData(" ab", "SUM(Table1[[ ab]])", "Table1[[#This Row],[ ab]]*2")]
    [InlineData("ab ", "SUM(Table1[[ab ]])", "Table1[[#This Row],[ab ]]*2")]
    [InlineData("2026", "SUM(Table1[2026])", "Table1[[#This Row],[2026]]*2")]
    [InlineData("\ud83d\ude00", "SUM(Table1[\ud83d\ude00])", "Table1[[#This Row],[\ud83d\ude00]]*2")]
    public void FormulasHaveANameWithSignsAsExcelWritesIt(string name, string alone, string inBrackets)
    {
        foreach (var (formula, expected) in new[] { ("SUM(Table1[two])", alone), ("Table1[[#This Row],[two]]*2", inBrackets) })
        {
            var book = Read(formula);
            Done(book.Set("B1", name));
            Assert.Equal(expected, book.Workbook.Sheets[1].FormulaText(At("A1")));

            // And it is found again by that text.
            Done(book.Set("B1", "two"));
            Assert.Equal(name.StartsWith(' ') || name.EndsWith(' ') ? formula.Replace("Table1[two]", "Table1[[two]]", StringComparison.Ordinal) : formula, book.Workbook.Sheets[1].FormulaText(At("A1")));
        }
    }

    // Without a formula there is nothing to say.
    [Theory]
    [InlineData("a]b #1")]
    [InlineData("two\nlines")]
    [InlineData("Größe \ud83d\ude00")]
    [InlineData("TWO")]
    [InlineData("2027")]
    public void AColumnThatNoFormulaReadsTakesAnyText(string name)
    {
        var book = Plain();

        Done(book.Set("B1", name));

        Assert.Equal((name, CellValue.Str(name)), (book.Sheet.Tables[0].Columns[1], book["B1"]));
        Assert.Equal(EditRefusal.Nothing, book.Set("B1", name).Refusal);
    }

    [Fact]
    public void TheFormulasOfTheTableAndSharedOnesFollow()
    {
        var workbook = StructureTests.Open(StructureTests.TableFile().Build()).Workbook;
        var sheet = workbook.Sheets[0];
        sheet.Tables[0] = sheet.Tables[0] with { Xml = sheet.Tables[0].Xml.Replace("name=\"one\" />", "name=\"one\"><calculatedColumnFormula>Table1[[#This Row],[two]]</calculatedColumnFormula></tableColumn>", StringComparison.Ordinal) };
        var shared = sheet.Formulas.Add(new CellFormula(FormulaKind.Shared, "Table1[[#This Row],[two]]+B2", At("E2"), Range("E2:E4"), []));
        for (var row = 1; row < 4; row++)
        {
            sheet.Cells.SetFormula(row, 4, shared);
        }

        var book = new EditBook(workbook);
        Done(book.Set("B1", "new"));

        Assert.Contains("<calculatedColumnFormula>Table1[[#This Row],[new]]</calculatedColumnFormula>", sheet.Tables[0].Xml, StringComparison.Ordinal);
        Assert.Equal(("Table1[[#This Row],[new]]+B2", "Table1[[#This Row],[new]]+B4", "SUM(Table1[new])"), (book.FormulaOf("E2"), book.FormulaOf("E4"), book.FormulaOf("D1")));
        Assert.Single(Enumerable.Range(1, 3).Select(row => sheet.Cells.Formula(row, 4)).Distinct());
        Done(book.Editor.Undo());
        Assert.Equal("Table1[[#This Row],[two]]+B4", book.FormulaOf("E4"));
    }

    [Fact]
    public void OnlyOneTextIsAName()
    {
        var book = Plain();

        Assert.Equal(EditRefusal.TableHeader, book.Set("B1", 5).Refusal);
        Assert.Equal(EditRefusal.TableHeader, book.Set("B1", (object?)null).Refusal);
        Assert.Equal(EditRefusal.TableHeader, book.Set("A1", "x", "y").Refusal);
        Assert.Equal(EditRefusal.TableHeader, book.Clear("B1").Refusal);
        Assert.Equal(EditRefusal.TableHeader, book.Formula("B1", "\"x\"").Refusal);
    }

    [Fact]
    public void ATypedTextIsANameAndATypedNumberIsNot()
    {
        var book = Read("SUM(Table1[two])");

        Done(book.Editor.Enter(Nth(0), At("B1"), "Hits", CultureInfo.InvariantCulture));
        Assert.Equal(("Hits", "SUM(Table1[Hits])"), (book.Sheet.Tables[0].Columns[1], book.Workbook.Sheets[1].FormulaText(At("A1"))));
        Assert.Equal(EditRefusal.TableHeader, book.Editor.Enter(Nth(0), At("B1"), "5", CultureInfo.InvariantCulture).Refusal);
        Assert.Equal(EditRefusal.TableHeader, book.Editor.Enter(Nth(0), At("B1"), "", CultureInfo.InvariantCulture).Refusal);
    }

    // The value of a formula that Sheets does not calculate stays, and one that reads the header is calculated again.
    [Fact]
    public void TheCalculatorKnowsOfTheNewName()
    {
        var book = Read("SUM(Table1[two])");
        Done(book.Formula("F1", "B1&\"!\""));
        book.Run();
        Done(book.Set("B1", "new"));
        book.Run();

        Assert.Equal(CellValue.Str("new!"), book["F1"]);
        Done(book.Editor.Undo());
        book.Run();
        Assert.Equal(CellValue.Str("two!"), book["F1"]);
        Assert.Equal(0, book.Calculator.Failures);
    }

    [Fact]
    public void ManyFormulasAreRenamedInOnePass()
    {
        var workbook = StructureTests.Open(StructureTests.TableFile().Build()).Workbook;
        var other = workbook.AddSheet("Other");
        for (var row = 0; row < 50_000; row++)
        {
            other.SetFormula(new CellRef(row, row % 3), "SUM(Table1[two])+" + row);
        }

        var book = new EditBook(workbook);
        var clock = Stopwatch.StartNew();
        Done(book.Set("B1", "new"));
        clock.Stop();

        Assert.Equal("SUM(Table1[new])+49999", other.FormulaText(new CellRef(49_999, 49_999 % 3)));
        Assert.True(clock.ElapsedMilliseconds < 5_000, $"It took {clock.ElapsedMilliseconds} ms.");
    }

    private static EditBook Plain() => StructureTests.WithTableNamedBy(null);

    private static EditBook Read(string formula) => StructureTests.WithTableNamedBy(formula);

    private static EditBook With(Func<EditBook> make, Action<EditBook> change)
    {
        var book = make();
        change(book);
        return book;
    }
}
