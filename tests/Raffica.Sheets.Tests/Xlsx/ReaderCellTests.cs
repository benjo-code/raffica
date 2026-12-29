using System.Globalization;
using System.Text;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

public sealed class ReaderCellTests
{
    private const string Main = XlsxBuilder.Main;

    private static CellRef At(string a1) => CellRef.TryParse(a1, out var cell) ? cell : throw new ArgumentException(a1);

    private static CellValue Value(Worksheet sheet, string a1) => sheet.Cells.Get(At(a1).Row, At(a1).Col);

    private static PooledText Text(XlsxFile file, string a1) => file.Workbook.Strings[file.Workbook.Sheets[0].Cells.TextId(At(a1).Row, At(a1).Col)];

    private static XlsxFile ReadAll(XlsxBuilder builder)
    {
        var file = XlsxFile.Open(builder.Build());
        file.ReadAll(TestContext.Current.CancellationToken);
        return file;
    }

    private static XlsxFile Rows(string rows) => ReadAll(new XlsxBuilder().Sheet(rows));

    private static XlsxBuilder WithStrings(XlsxBuilder builder, string items) =>
        builder.SharedStrings().Part("xl/sharedStrings.xml", $"<sst xmlns=\"{Main}\" count=\"1\" uniqueCount=\"1\">{items}</sst>");

    [Fact]
    public void EveryCellTypeIsRead()
    {
        using var file = ReadAll(new XlsxBuilder().SharedStrings("shared").Sheet(
            "<row r=\"1\"><c r=\"A1\"><v>1.5</v></c><c r=\"B1\" t=\"n\"><v>-2E-3</v></c><c r=\"C1\" t=\"s\"><v>0</v></c>"
            + "<c r=\"D1\" t=\"str\"><f>A2</f><v>result</v></c><c r=\"E1\" t=\"str\"><f>A2</f><v/></c><c r=\"F1\" t=\"str\"><f>A2</f><v></v></c>"
            + "<c r=\"G1\" t=\"inlineStr\"><is><t>inline</t></is></c><c r=\"H1\" t=\"b\"><v>1</v></c><c r=\"I1\" t=\"b\"><v>0</v></c>"
            + "<c r=\"J1\" t=\"b\"><v>true</v></c><c r=\"K1\"/><c r=\"L1\"><v/></c><c r=\"M1\" s=\"0\"><v><![CDATA[7]]><!-- no -->8</v></c></row>"
            + "<row r=\"2\"><c r=\"A2\" t=\"e\"><v>#NULL!</v></c><c r=\"B2\" t=\"e\"><v>#DIV/0!</v></c><c r=\"C2\" t=\"e\"><v>#VALUE!</v></c>"
            + "<c r=\"D2\" t=\"e\"><v>#REF!</v></c><c r=\"E2\" t=\"e\"><v>#NAME?</v></c><c r=\"F2\" t=\"e\"><v>#NUM!</v></c>"
            + "<c r=\"G2\" t=\"e\"><v>#N/A</v></c><c r=\"H2\" t=\"e\"><v>#SPILL!</v></c><c r=\"I2\" t=\"e\"><v>#CALC!</v></c></row>"));
        var sheet = file.Workbook.Sheets[0];

        Assert.Equal(CellValue.Num(1.5), Value(sheet, "A1"));
        Assert.Equal(CellValue.Num(-0.002), Value(sheet, "B1"));
        Assert.Equal(CellValue.Str("shared"), Value(sheet, "C1"));
        Assert.Equal(CellValue.Str("result"), Value(sheet, "D1"));
        Assert.Equal(CellValue.Str(string.Empty), Value(sheet, "E1"));
        Assert.Equal(CellValue.Str(string.Empty), Value(sheet, "F1"));
        Assert.Equal(CellValue.Str("inline"), Value(sheet, "G1"));
        Assert.Equal(CellValue.Bool(true), Value(sheet, "H1"));
        Assert.Equal(CellValue.Bool(false), Value(sheet, "I1"));
        Assert.Equal(CellValue.Bool(true), Value(sheet, "J1"));
        Assert.Equal(default, Value(sheet, "K1"));
        Assert.Equal(default, Value(sheet, "L1"));
        Assert.Equal(CellValue.Num(78), Value(sheet, "M1"));
        CellError[] errors = [CellError.Null, CellError.Div0, CellError.Value, CellError.Ref, CellError.Name, CellError.Num, CellError.NA, CellError.Spill, CellError.Calc];
        Assert.Equal(errors.Select(CellValue.Err), Enumerable.Range(0, errors.Length).Select(col => sheet.Cells.Get(1, col)));
        Assert.Empty(sheet.Extras);
        Assert.True(sheet.IsLoaded);
        Assert.False(sheet.IsDirty);
        Assert.False(sheet.FormulasChanged);
        Assert.False(file.Workbook.IsDirty);
        Assert.False(file.Workbook.Styles.IsDirty);
        Assert.True(file.IsComplete);
    }

    [Theory]
    [InlineData("123456789012345", 123456789012345d)]
    [InlineData("1234567890123456789", 1234567890123456789d)]
    [InlineData("0.1", 0.1)]
    [InlineData("-7", -7d)]
    [InlineData("-0", -0d)]
    [InlineData("+3", 3d)]
    [InlineData("007", 7d)]
    [InlineData("1.7976931348623157E+308", double.MaxValue)]
    [InlineData("4.94065645841247E-324", double.Epsilon)]
    [InlineData(" 5\n", 5d)]
    public void NumbersAreReadToTheLastBit(string text, double expected)
    {
        using var file = Rows($"<row r=\"1\"><c r=\"A1\"><v>{text}</v></c></row>");

        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(Value(file.Workbook.Sheets[0], "A1").Number));
        Assert.Empty(file.Workbook.Sheets[0].Extras);
    }

    [Fact]
    public void AValueTheModelHasNoFormForIsKeptAsItIs()
    {
        using var file = Rows(
            "<row r=\"1\"><c r=\"A1\" t=\"d\"><v>2024-02-29</v></c><c r=\"B1\" t=\"d\"><v>2024-02-29T12:00:00</v></c><c r=\"C1\" t=\"d\"><v>soon</v></c>"
            + "<c r=\"D1\" t=\"e\"><v>#BLOCKED!</v></c><c r=\"E1\"><v>1,5</v></c><c r=\"F1\" t=\"n\"><v>1E999</v></c><c r=\"G1\"><v>NaN</v></c>"
            + "<c r=\"H1\" t=\"b\"><v>2</v></c><c r=\"I1\" t=\"new\"><v>x_x0041_</v></c><c r=\"J1\" t=\"d\"><v>1900-02-28</v></c></row>");
        var sheet = file.Workbook.Sheets[0];

        (string Cell, CellValue Value, string Type, string Raw)[] expected =
        [
            ("A1", CellValue.Num(45351), "d", "2024-02-29"),
            ("B1", CellValue.Num(45351.5), "d", "2024-02-29T12:00:00"),
            ("C1", CellValue.Str("soon"), "d", "soon"),
            ("D1", CellValue.Str("#BLOCKED!"), "e", "#BLOCKED!"),
            ("E1", CellValue.Str("1,5"), "n", "1,5"),
            ("F1", CellValue.Str("1E999"), "n", "1E999"),
            ("G1", CellValue.Str("NaN"), "n", "NaN"),
            ("H1", CellValue.Str("2"), "b", "2"),
            ("I1", CellValue.Str("x_x0041_"), "new", "x_x0041_"),
            ("J1", CellValue.Num(59), "d", "1900-02-28"),
        ];
        Assert.All(expected, e =>
        {
            Assert.Equal(e.Value, Value(sheet, e.Cell));
            Assert.Equal(new CellExtra(null, null, false, e.Type, e.Raw, null), sheet.Extras[At(e.Cell)]);
        });
        Assert.Equal(expected.Length, sheet.Extras.Count);
    }

    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(5000)]
    public void AnAttributeOfAnyLengthIsReadWhole(int length)
    {
        var type = new string('x', length - 1) + "y";
        using var file = ReadAll(new XlsxBuilder().Formats(3).Sheet($"<row r=\"1\"><c r=\"A{new string('0', length)}1\" s=\"{new string('0', length)}2\" t=\"{type}\"><v>1</v></c><c><v>2</v></c></row>"));
        var sheet = file.Workbook.Sheets[0];

        Assert.Equal(type, sheet.Extras[At("A1")].RawType);
        Assert.Equal(2, sheet.Cells.Style(0, 0));
        Assert.Equal(CellValue.Num(2), Value(sheet, "B1"));
    }

    [Fact]
    public void ADateOfA1904WorkbookCountsFromThere()
    {
        using var file = ReadAll(new XlsxBuilder().Workbook("<workbookPr date1904=\"1\"/>").Sheet("<row><c t=\"d\"><v>1904-01-02</v></c></row>"));

        Assert.Equal(CellValue.Num(1), Value(file.Workbook.Sheets[0], "A1"));
    }

    [Fact]
    public void MetadataPhoneticFlagAndUnknownChildrenAreExtras()
    {
        using var file = Rows(
            "<row r=\"1\"><c r=\"A1\" cm=\"1\" vm=\"2\" ph=\"1\"><v>1</v><extLst><ext uri=\"u\"><x:a xmlns:x=\"urn:x\">t</x:a></ext></extLst></c><c r=\"B1\" vm=\"3\"/></row>");
        var sheet = file.Workbook.Sheets[0];

        var child = $"<extLst xmlns=\"{Main}\"><ext uri=\"u\"><x:a xmlns:x=\"urn:x\">t</x:a></ext></extLst>";
        Assert.Equal(new CellExtra("1", "2", true, null, null, child), sheet.Extras[At("A1")]);
        Assert.Equal(new CellExtra(null, "3", false, null, null, null), sheet.Extras[At("B1")]);
        Assert.Equal(CellValue.Num(1), Value(sheet, "A1"));
    }

    [Fact]
    public void RichSharedStringsKeepTheirRunsAndPhoneticTextIsNotPartOfTheText()
    {
        const string Runs = "<r><rPr><b/></rPr><t xml:space=\"preserve\">bold </t></r><r><t>plain_x000D_</t></r>";
        const string Phonetic = "<t>東京</t><rPh sb=\"0\" eb=\"2\"><t>トウキョウ</t></rPh><phoneticPr fontId=\"1\"/>";
        using var file = ReadAll(WithStrings(new XlsxBuilder(), $"<si>{Runs}</si><si>{Phonetic}</si><si/><si><t/></si><si><t>one</t></si>").Sheet(
            "<row><c t=\"s\"><v>0</v></c><c t=\"s\"><v>1</v></c><c t=\"s\"><v>2</v></c><c t=\"s\"><v>3</v></c><c t=\"s\"><v>4</v></c>"
            + $"<c t=\"inlineStr\"><is>{Runs}</is></c></row>"));

        // The inner XML of the si or is element, each child with the namespace declarations it needs.
        const string Ns = $" xmlns=\"{Main}\"";
        const string RichRuns = $"<r{Ns}><rPr><b /></rPr><t xml:space=\"preserve\">bold </t></r><r{Ns}><t>plain_x000D_</t></r>";
        Assert.Equal(new PooledText("bold plain\r", RichRuns, 0), Text(file, "A1"));
        Assert.Equal(new PooledText("東京", $"<t{Ns}>東京</t><rPh sb=\"0\" eb=\"2\"{Ns}><t>トウキョウ</t></rPh><phoneticPr fontId=\"1\"{Ns} />", 1), Text(file, "B1"));
        Assert.Equal(new PooledText(string.Empty, null, 2), Text(file, "C1"));
        Assert.Equal(new PooledText(string.Empty, null, 3), Text(file, "D1"));
        Assert.Equal(new PooledText("one", null, 4), Text(file, "E1"));
        Assert.Equal(new PooledText("bold plain\r", RichRuns, -1), Text(file, "F1"));
    }

    [Fact]
    public void EscapedCharactersAreDecoded()
    {
        using var file = ReadAll(new XlsxBuilder().SharedStrings("a_x000D_\nb", "_x005F_x000D_", "_x000d_", "_x00D_", " x ").Sheet(
            "<row><c t=\"s\"><v>0</v></c><c t=\"s\"><v>1</v></c><c t=\"s\"><v>2</v></c><c t=\"s\"><v>3</v></c><c t=\"s\"><v>4</v></c>"
            + "<c t=\"str\"><v>_x0001_</v></c><c t=\"inlineStr\"><is><t>_xD83D__xDE00_</t></is></c><c t=\"str\"><v>&lt;&amp;&#13;&gt;</v></c></row>"));

        string[] expected = ["a\r\nb", "_x000D_", "\r", "_x00D_", " x ", "\u0001", "\U0001F600", "<&\r>"];
        Assert.Equal(expected, Enumerable.Range(0, expected.Length).Select(col => file.Workbook.Sheets[0].Cells.Get(0, col).Text));
    }

    // Every line is what Excel shows (probed 2026-12-23): the white space of XML around the whole text goes, unless xml:space="preserve" is in force there.
    // It goes before the escapes are decoded; a no-break space stays.
    [Theory]
    [InlineData("<t> a </t>", "a", " a ")]
    [InlineData("<t xml:space=\"preserve\"> a </t>", " a ", " a ")]
    [InlineData("<t xml:space=\"default\"> a </t>", "a", "a")]
    [InlineData("<r><t> a </t></r><r><t> b </t></r>", "ab", " a  b ")]
    [InlineData("<r><t xml:space=\"preserve\"> a </t></r><r><t> b </t></r>", " a b", " a  b ")]
    [InlineData("<r xml:space=\"preserve\"><t> a </t></r>", " a ", " a ")]
    [InlineData("<r><t>x</t></r><r><t> </t></r><r><t>y</t></r>", "xy", "x y")]
    [InlineData("<t>&#9;a&#13;&#10;</t>", "a", "\ta\r\n")]
    [InlineData("<t>\u00A0a\u3000</t>", "\u00A0a\u3000", "\u00A0a\u3000")]
    [InlineData("<t> <!-- c --> <![CDATA[ a  b ]]></t>", "a  b", "   a  b ")]
    [InlineData("<t>   </t>", "", "   ")]
    [InlineData("<t> _x000a_a_x0020_</t>", "\na ", " \na ")]
    public void OuterWhiteSpaceGoesUnlessItIsPreserved(string item, string expected, string preserved)
    {
        const string Preserve = " xml:space=\"preserve\"";
        const string Row = "<row><c t=\"s\"><v>0</v></c><c t=\"inlineStr\"><is>{0}</is></c></row>";
        XlsxBuilder Book(string space, string itemSpace, string sheet) => new XlsxBuilder().Sheet().SharedStrings()
            .Part("xl/sharedStrings.xml", $"<sst xmlns=\"{Main}\"{space}><si{itemSpace}>{item}</si></sst>")
            .Part("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{Main}\"{space}><sheetData>{sheet}</sheetData></worksheet>");

        using var plain = ReadAll(Book("", "", Row.Replace("{0}", item, StringComparison.Ordinal)));
        Assert.Equal((expected, expected), (Text(plain, "A1").Text, Text(plain, "B1").Text));

        foreach (var (space, itemSpace) in new[] { (Preserve, ""), ("", Preserve) })
        {
            using var inherited = ReadAll(Book(space, itemSpace, Row.Replace("<is>{0}", $"<is{itemSpace}>{item}", StringComparison.Ordinal)));
            Assert.Equal((preserved, preserved), (Text(inherited, "A1").Text, Text(inherited, "B1").Text));

            // What is kept of a formatted text says itself what was in force around it.
            if (Text(inherited, "B1").RichXml is { } xml)
            {
                using var again = ReadAll(Book("", "", Row.Replace("{0}", xml, StringComparison.Ordinal)));
                Assert.Equal(Text(inherited, "B1"), Text(again, "B1"));
            }
        }
    }

    [Fact]
    public void ValuesAndFormulasLoseTheirOuterWhiteSpaceToo()
    {
        using var file = Rows("<row><c t=\"str\"><v> a </v></c><c t=\"str\"><v xml:space=\"preserve\"> a </v></c><c><v> 1.5 </v></c><c t=\"b\"><v>\n1 </v></c><c t=\"e\"><v> #N/A </v></c>"
            + "<c><f>\n 1+1 </f></c><c><f xml:space=\"preserve\"> 1+1</f></c><c><f> </f><v>3</v></c><c t=\"d\"><v> 2024-01-01 </v></c></row>");
        var sheet = file.Workbook.Sheets[0];

        CellValue[] expected = [CellValue.Str("a"), CellValue.Str(" a "), CellValue.Num(1.5), CellValue.Bool(true), CellValue.Err(CellError.NA), default, default, CellValue.Num(3), CellValue.Num(45292)];
        Assert.Equal(expected, Enumerable.Range(0, expected.Length).Select(col => sheet.Cells.Get(0, col)));
        Assert.Equal(("1+1", " 1+1", null), (sheet.FormulaText(At("F1")), sheet.FormulaText(At("G1")), sheet.FormulaText(At("H1"))));
    }

    [Fact]
    public void EscapesInAFormulaAreDecoded()
    {
        using var file = Rows("<row><c><f>\"a_x0041_b\"&amp;\"_x005F_x0041_\"</f></c><c><f>S_x0055_M(1)</f></c><c><f t=\"shared\" si=\"0\" ref=\"C1:D1\">\"_x0041_\"&amp;A1</f></c><c><f t=\"shared\" si=\"0\"/></c></row>");
        var sheet = file.Workbook.Sheets[0];

        Assert.Equal(["\"aAb\"&\"_x0041_\"", "SUM(1)", "\"A\"&A1", "\"A\"&B1"], Enumerable.Range(0, 4).Select(col => sheet.FormulaText(new CellRef(0, col))));
    }

    // Excel shows such a cell without the fill of its row or column, and with it when the cell is not in the file (probed 2026-12-23).
    [Fact]
    public void ABlankCellOfAStyledRowOrColumnIsKept()
    {
        using var file = ReadAll(new XlsxBuilder().Formats(2).Sheet(
            "<row r=\"1\" s=\"1\" customFormat=\"1\"><c r=\"A1\"/><c r=\"B1\" s=\"0\"><v/></c><c r=\"C1\"/></row><row r=\"2\"><c r=\"A2\"/><c r=\"B2\"/><c r=\"C2\"/></row>"
            + "<row r=\"3\" s=\"0\" customFormat=\"1\"><c r=\"B3\"/></row>",
            "<cols><col min=\"2\" max=\"2\" style=\"1\"/></cols>"));
        var cells = file.Workbook.Sheets[0].Cells;

        Assert.Equal([At("A1"), At("B1"), At("C1"), At("B2")], cells.CellsInRowOrder());
        Assert.True(cells.Contains(1, 1));
        Assert.False(cells.Contains(1, 0));
        Assert.Equal((default, 0, -1), (cells.Get(1, 1), cells.Style(1, 1), cells.Formula(1, 1)));
        Assert.True(cells.Snapshot().Contains(1, 1));
        Assert.Equal(0, cells.Snapshot().Style(1, 1));
    }

    [Fact]
    public void EveryTextSurvivesEscapeAndUnescape()
    {
        const string Alphabet = "_x0041D5F\r\n\t\u0001 \uD83D\uDE00\uFFFE<";
        var random = new Random(4242);
        for (var i = 0; i < 20_000; i++)
        {
            var text = string.Create(random.Next(24), random, static (span, r) =>
            {
                foreach (ref var c in span)
                {
                    c = Alphabet[r.Next(Alphabet.Length)];
                }
            });

            foreach (var escaped in (string[])[EscapedText.Escape(text), EscapedText.EscapeInTable(text)])
            {
                Assert.Equal(text, EscapedText.Unescape(escaped));
                Assert.Equal(Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(escaped)), escaped);
                Assert.DoesNotContain(escaped, c => c is '\r' or '\u0001' or '\uFFFE');
            }

            Assert.DoesNotContain(EscapedText.EscapeInTable(text), c => c is '\n' or '\t');
        }

        Assert.Same("plain text", EscapedText.Escape("plain text"));
        Assert.Same("plain text", EscapedText.Unescape("plain text"));
    }

    [Fact]
    public void SharedArrayAndDynamicFormulasAreRead()
    {
        using var file = Rows(
            "<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><f t=\"shared\" ref=\"B1:B3\" si=\"0\" ca=\"1\">A1*2</f><v>2</v></c>"
            + "<c r=\"C1\" cm=\"1\"><f t=\"array\" ref=\"C1:C3\" aca=\"1\">_xlfn._xlws.SORT(A1:A3)</f><v>1</v></c><c r=\"D1\"><f xml:space=\"preserve\"> A1 &amp; \"_x000D_\"</f></c>"
            + "<c r=\"E1\"><f t=\"dataTable\" ref=\"E1:E2\" dt2D=\"1\" dtr=\"1\" r1=\"A1\" r2=\"A2\"/><v>5</v></c></row>"
            + "<row r=\"2\"><c r=\"B2\"><f t=\"shared\" si=\"0\"/><v>4</v></c><c r=\"C2\"><v>2</v></c><c r=\"D2\"><f t=\"shared\" si=\"9\"/><v>8</v></c><c r=\"E2\"><f/><v>6</v></c></row>"
            + "<row r=\"3\"><c r=\"B3\"><f t=\"shared\" si=\"0\"></f><v>6</v></c><c r=\"C3\"><v>3</v></c><c r=\"D3\"><f t=\"shared\" si=\"0\">A3+1</f></c></row>");
        var sheet = file.Workbook.Sheets[0];

        Assert.Equal("A1*2", sheet.FormulaText(At("B1")));
        Assert.Equal("A2*2", sheet.FormulaText(At("B2")));
        Assert.Equal("A3*2", sheet.FormulaText(At("B3")));
        Assert.Equal(sheet.Cells.Formula(0, 1), sheet.Cells.Formula(2, 1));
        var shared = sheet.Formulas[sheet.Cells.Formula(0, 1)];
        Assert.Equal((FormulaKind.Shared, At("B1"), new CellRange(At("B1"), At("B3"))), (shared.Kind, shared.Anchor, shared.Range));
        Assert.Equal([new RawAttr("", "ca", "", "1")], shared.OtherAttributes);

        var array = sheet.Formulas[sheet.Cells.Formula(0, 2)];
        Assert.Equal((FormulaKind.Array, "_xlfn._xlws.SORT(A1:A3)", new CellRange(At("C1"), At("C3"))), (array.Kind, array.Text, array.Range));
        Assert.Equal([new RawAttr("", "aca", "", "1")], array.OtherAttributes);
        Assert.Equal("1", sheet.Extras[At("C1")].CellMetadata);
        Assert.Null(sheet.FormulaText(At("C2")));

        // Its space attribute says how the text is written, not what it is.
        var normal = sheet.Formulas[sheet.Cells.Formula(0, 3)];
        Assert.Equal((FormulaKind.Normal, " A1 & \"\r\"", null), (normal.Kind, normal.Text, normal.Range));
        Assert.Empty(normal.OtherAttributes);
        Assert.Equal(default, Value(sheet, "D1"));

        var table = sheet.Formulas[sheet.Cells.Formula(0, 4)];
        Assert.Equal((FormulaKind.DataTable, string.Empty, new CellRange(At("E1"), At("E2"))), (table.Kind, table.Text, table.Range));
        Assert.Equal(["dt2D", "dtr", "r1", "r2"], table.OtherAttributes.Select(a => a.LocalName));

        // A follower without its first cell and an empty formula keep the value alone; a text without a range does not replace the group.
        Assert.Equal((CellValue.Num(8), -1), (Value(sheet, "D2"), sheet.Cells.Formula(1, 3)));
        Assert.Equal((CellValue.Num(6), -1), (Value(sheet, "E2"), sheet.Cells.Formula(1, 4)));
        Assert.Equal((FormulaKind.Normal, "A3+1"), (sheet.Formulas[sheet.Cells.Formula(2, 3)].Kind, sheet.FormulaText(At("D3"))));
        Assert.False(sheet.FormulasChanged);
        Assert.False(file.Workbook.ChangedCells);
    }

    [Fact]
    public void RowsAndCellsWithoutReferencesCountOn()
    {
        using var file = Rows("<row><c><v>1</v></c><c r=\"d1\"><v>2</v></c><c><v>3</v></c></row><row/><row><c><v>4</v></c></row><row r=\"10\"/><row><c s=\"0\"><v>5</v></c></row>");
        var sheet = file.Workbook.Sheets[0];

        Assert.Equal([new CellRef(0, 0), new CellRef(0, 3), new CellRef(0, 4), new CellRef(2, 0), new CellRef(10, 0)], sheet.Cells.CellsInRowOrder());
        Assert.Equal(CellValue.Num(5), Value(sheet, "A11"));
    }

    [Fact]
    public void ACellThatComesTwiceIsTheSecondOne()
    {
        using var file = ReadAll(new XlsxBuilder().Formats(2).Sheet(
            "<row r=\"2\"><c r=\"A2\" s=\"1\" cm=\"1\"><f>1</f><v>1</v></c><c r=\"A2\"><v>2</v></c></row>"
            + "<row r=\"1\"><c r=\"A1\"><v>3</v></c></row><row r=\"2\"><c r=\"B2\" cm=\"1\"><v>1</v></c><c r=\"A2\"/></row>"));
        var sheet = file.Workbook.Sheets[0];

        Assert.Equal([At("A1"), At("B2")], sheet.Cells.CellsInRowOrder());
        Assert.Equal([At("B2")], sheet.Extras.Keys);
    }

    [Fact]
    public void TheFirstRowsAreReadAloneAndTheRestLater()
    {
        var rows = new StringBuilder();
        for (var row = 1; row <= 3000; row++)
        {
            rows.Append(CultureInfo.InvariantCulture, $"<row r=\"{row}\" ht=\"20\"><c r=\"A{row}\" t=\"s\"><v>{row - 1}</v></c><c r=\"B{row}\"><v>{row}</v></c></row>");
        }

        using var file = XlsxFile.Open(new XlsxBuilder()
            .SharedStrings([.. Enumerable.Range(0, 3001).Select(i => "text " + i.ToString(CultureInfo.InvariantCulture))])
            .Sheet(rows.ToString(), "<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" state=\"frozen\"/></sheetView></sheetViews><cols><col min=\"1\" max=\"1\" width=\"9\"/></cols>", "<mergeCells><mergeCell ref=\"A1:B1\"/></mergeCells>")
            .Sheet()
            .Build());
        var sheet = file.Workbook.Sheets[0];
        Assert.False(sheet.IsLoaded);
        Assert.Equal((0, 0), (sheet.Cells.RowCount, file.Workbook.Strings.Count));

        file.ReadRows(sheet, 101, TestContext.Current.CancellationToken);

        Assert.False(sheet.IsLoaded);
        Assert.False(file.IsComplete);
        Assert.Equal((101, 101), (sheet.Cells.RowCount, file.Workbook.Strings.Count));
        Assert.Equal(101, sheet.RowInfos.Count);
        Assert.Equal("text 100", Value(sheet, "A101").Text);
        Assert.Equal(1, sheet.View.FrozenRows);
        Assert.Single(sheet.Columns);
        Assert.Empty(sheet.Merges);
        Assert.Throws<InvalidOperationException>(() => sheet.SetValue(default, default));

        // A snapshot taken between two reads must not see the rows of the second one.
        var snapshot = sheet.Cells.Snapshot();
        file.ReadRows(sheet, 50, TestContext.Current.CancellationToken);
        file.ReadRows(sheet, 200, TestContext.Current.CancellationToken);
        Assert.Equal(default, snapshot.Get(150, 1));
        Assert.Equal((CellValue.Num(151), 200), (sheet.Cells.Get(150, 1), sheet.Cells.RowCount));

        file.ReadSheet(sheet, TestContext.Current.CancellationToken);

        Assert.True(sheet.IsLoaded);
        Assert.False(sheet.IsDirty);
        Assert.Single(sheet.Merges);
        Assert.Equal((3000, 3000), (sheet.Cells.RowCount, file.Workbook.Strings.Count));
        Assert.Equal("text 2999", Value(sheet, "A3000").Text);
        Assert.False(file.IsComplete);

        // Reading once more changes nothing, an edit included.
        sheet.SetValue(default, CellValue.Num(7));
        file.ReadAll(TestContext.Current.CancellationToken);
        Assert.True(file.IsComplete);
        Assert.True(sheet.IsDirty);
        Assert.Equal(CellValue.Num(7), Value(sheet, "A1"));
        Assert.Equal(3001, file.Workbook.Strings.Count);
    }

    [Fact]
    public void ACancelledReadGoesOnLater()
    {
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet("<row><c><v>1</v></c></row><row><c><v>2</v></c></row>", after: "<mergeCells><mergeCell ref=\"A1:B1\"/></mergeCells>").Build());
        var sheet = file.Workbook.Sheets[0];
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() => file.ReadSheet(sheet, cancelled.Token));
        Assert.Throws<OperationCanceledException>(() => file.ReadAll(cancelled.Token));
        Assert.False(sheet.IsLoaded);

        file.ReadAll(TestContext.Current.CancellationToken);
        Assert.True(sheet.IsLoaded);
        Assert.Equal((CellValue.Num(1), CellValue.Num(2)), (Value(sheet, "A1"), Value(sheet, "A2")));
        Assert.Single(sheet.Merges);
    }

    [Fact]
    public void ACancelledReadOfSomeRowsGoesOnLater()
    {
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet("<row><c><v>1</v></c></row><row><c><v>2</v></c></row><row><c><v>3</v></c></row>").Build());
        var sheet = file.Workbook.Sheets[0];
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        file.ReadRows(sheet, 1, CancellationToken.None);

        Assert.Throws<OperationCanceledException>(() => file.ReadRows(sheet, 2, cancelled.Token));
        Assert.Equal((false, 1), (sheet.IsLoaded, sheet.Cells.RowCount));

        file.ReadRows(sheet, 2, TestContext.Current.CancellationToken);
        Assert.Equal((false, 2), (sheet.IsLoaded, sheet.Cells.RowCount));
        Assert.Equal((CellValue.Num(1), CellValue.Num(2)), (Value(sheet, "A1"), Value(sheet, "A2")));
    }

    [Fact]
    public void AFileIsReadFromItsPathWhileAnotherProgramHasItOpen()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "a.xlsx");
        File.WriteAllBytes(path, new XlsxBuilder().Sheet("<row><c><v>1</v></c></row>").Build());

        using (var other = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        using (var file = XlsxFile.Open(path))
        {
            file.ReadAll(TestContext.Current.CancellationToken);
            Assert.Equal(path, file.Path);
            Assert.Equal(new FileInfo(path).Length, file.Stamp?.Length);
            Assert.Equal(CellValue.Num(1), Value(file.Workbook.Sheets[0], "A1"));
        }

        using var memory = XlsxFile.Open(new XlsxBuilder().Build());
        Assert.Null(memory.Path);
        Assert.Null(memory.Stamp);
        Assert.Throws<FileNotFoundException>(() => XlsxFile.Open(Path.Combine(folder.Path, "b.xlsx")));
    }

    [Fact]
    public void OnlyItsOwnSheetsAreReadAndOnlyWhileTheFileIsOpen()
    {
        var file = XlsxFile.Open(new XlsxBuilder().Build());
        using var other = XlsxFile.Open(new XlsxBuilder().Build());

        Assert.Throws<ArgumentException>(() => file.ReadRows(other.Workbook.Sheets[0], 1, TestContext.Current.CancellationToken));
        file.Dispose();
        file.Dispose();
        Assert.Throws<ObjectDisposedException>(() => file.ReadRows(file.Workbook.Sheets[0], 1, TestContext.Current.CancellationToken));
        Assert.Throws<ObjectDisposedException>(() => file.ReadAll(TestContext.Current.CancellationToken));
    }
}
