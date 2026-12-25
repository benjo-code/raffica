using System.Text;
using Raffica.Sheets.Csv;
using Xunit;

namespace Raffica.Sheets.Tests.Csv;

public sealed class SnifferTests
{
    private static readonly Encoding s_1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    private static CsvFormat Detect(string text, CsvOptions? options = null) => CsvSniffer.Detect(Encoding.UTF8.GetBytes(text), isWholeFile: true, options);

    private static CsvProblem ProblemOf(byte[] head) =>
        Assert.Throws<CsvFormatException>(() => CsvSniffer.Detect(head, isWholeFile: true)).Problem;

    [Fact]
    public void Utf8WithACommaAndAPoint()
    {
        var format = Detect("id,name,rate\r\n1,Büro,1.5\r\n2,Lager,3\r\n");

        Assert.Equal((CsvEncodingKind.Utf8, 65001, 0, false), (format.Kind, format.Encoding.CodePage, format.BomLength, format.Provisional));
        Assert.Equal((',', '"', '.'), (format.Separator, format.Quote, format.DecimalMark));
    }

    [Fact]
    public void Windows1252WithASemicolonAndADecimalComma()
    {
        var format = CsvSniffer.Detect(s_1252.GetBytes("Nr;Name;Rate\r\n1;Büro;1,5\r\n2;Lager;3\r\n"), isWholeFile: true);

        Assert.Equal((CsvEncodingKind.Windows1252, 1252, 0, false), (format.Kind, format.Encoding.CodePage, format.BomLength, format.Provisional));
        Assert.Equal((';', '"', ','), (format.Separator, format.Quote, format.DecimalMark));
    }

    [Fact]
    public void Utf8WithAByteOrderMark()
    {
        var format = Detect("\uFEFFNr;Name;Rate\r\n1;Büro;1,5\r\n");

        Assert.Equal((CsvEncodingKind.Utf8Bom, 65001, 3, false), (format.Kind, format.Encoding.CodePage, format.BomLength, format.Provisional));
        Assert.Equal((';', ','), (format.Separator, format.DecimalMark));
    }

    [Fact]
    public void AnAsciiHeadIsProvisional()
    {
        var format = Detect("a;b;c\r\n1,5;x;2\r\n3;y;4,25\r\n");

        Assert.Equal((CsvEncodingKind.Utf8, true, ';', ','), (format.Kind, format.Provisional, format.Separator, format.DecimalMark));
    }

    [Fact]
    public void ACharacterCutAtTheEndOfTheHeadIsStillUtf8()
    {
        var bytes = Encoding.UTF8.GetBytes("name\nBüro 😀");
        for (var cut = 0; cut <= 3; cut++)
        {
            Assert.Equal(CsvEncodingKind.Utf8, CsvSniffer.Detect(bytes.AsSpan(0, bytes.Length - cut), isWholeFile: false).Kind);
        }
    }

    [Theory]
    [InlineData("a\tb\r\n1.5\tx\r\n", '\t', '.')]
    [InlineData("a|b\r\n1.5|x\r\n", '|', '.')]
    [InlineData("a;b;c", ';', ',')]
    [InlineData("a;b\n1,2;3", ';', ',')]
    [InlineData("name\nx\n", ',', '.')]
    [InlineData("", ',', '.')]
    [InlineData("a;b\n\"x,y,z\";\"p,q,r\"\n\"1,2,3\";\"4,5,6\"\n", ';', ',')]
    [InlineData("a,b\n\"1,5\",x\n\"2,25\",y\n", ',', ',')]
    [InlineData("a;b\n1.5;x\n2.25;y\n", ';', '.')]
    [InlineData("10,5;20,5\n1,5;2,5\n", ';', ',')]
    [InlineData("a,b\n\"1,234\",x\n\"22,500\",y\n", ',', '.')]
    [InlineData("a;b\n1.234;x\n-22.500;y\n", ';', ',')]
    [InlineData("a;b\n1,234;x\n2,5;y\n", ';', ',')]
    [InlineData("a;b\n1.234;x\n2.5;y\n", ';', '.')]
    [InlineData("a,b\n\"0,125\",x\n", ',', ',')]
    [InlineData("a,b\n\"1234,125\",x\n", ',', ',')]
    [InlineData("a;b\n1.234;0,5\n", ';', ',')]
    [InlineData("a;b\n24\" screen;x\n17\" screen;y\n19\" screen;z\n", ';', ',')]
    public void SeparatorAndDecimalMark(string text, char separator, char mark)
    {
        var format = Detect(text);

        Assert.Equal((separator, mark), (format.Separator, format.DecimalMark));
    }

    [Fact]
    public void AGivenSeparatorIsUsed()
    {
        // By itself the file would be read with a semicolon.
        const string Text = "a;b|c\n1;2|3\n";
        Assert.Equal(';', Detect(Text).Separator);
        foreach (var separator in ";,\t|")
        {
            Assert.Equal(separator, Detect(Text, new CsvOptions { Separator = separator }).Separator);
        }

        using var files = new CsvFixture();
        var import = files.ReadText(Text, new CsvOptions { Separator = '|' });
        Assert.Equal(["1;2", "3"], CsvFixture.Row(import, 1));
        Assert.Equal('|', import.Format.Separator);
    }

    [Theory]
    [InlineData("1,5;2", ',', '.')]
    [InlineData("a;b\n1,5;2\n", ';', ',')]
    [InlineData("a;b\n1.5;2\n", ';', '.')]
    [InlineData("a|b;c\n1,5|2\n", '|', ',')]
    [InlineData("a,b\n\"1,5\",x\n", ',', ',')]
    public void TheDecimalMarkFollowsAGivenSeparator(string text, char separator, char mark)
    {
        var format = Detect(text, new CsvOptions { Separator = separator });

        Assert.Equal((separator, mark), (format.Separator, format.DecimalMark));
    }

    [Fact]
    public void AGivenDecimalMarkIsUsed()
    {
        const string Text = "a;b\n1.234;1,5\n2.5;x\n";
        using var files = new CsvFixture();

        Assert.Equal([ColumnType.Number, ColumnType.Text], files.ReadText(Text, new CsvOptions { DecimalMark = '.' }).Columns.Select(c => c.Type));
        Assert.Equal((';', ','), (Detect(Text, new CsvOptions { DecimalMark = ',' }).Separator, Detect(Text, new CsvOptions { DecimalMark = ',' }).DecimalMark));
    }

    [Fact]
    public void EqualSeparatorAndDecimalMarkAreRefused()
    {
        using var files = new CsvFixture();
        var path = files.Write("a,b\n1,2\n");

        Assert.Throws<ArgumentException>(() => CsvFile.Open(path, new CsvOptions { Separator = ',', DecimalMark = ',' }));
        Assert.Throws<ArgumentException>(() => CsvFile.Open(path, new CsvOptions { Separator = ':' }));
        Assert.Throws<ArgumentException>(() => CsvFile.Open(path, new CsvOptions { DecimalMark = ';' }));
        CsvFile.Open(path, new CsvOptions { Separator = ',', DecimalMark = '.' }).Dispose();
    }

    [Theory]
    [InlineData("'a','b'\n'1','x, y'\n", '\'')]
    [InlineData("'a',\"b\"\n", '"')]
    [InlineData("a,b\nit's,x\n", '"')]
    [InlineData("id,city\n1,'s-Hertogenbosch\n2,Breda\n", '"')]
    [InlineData("id,city\n1,'t Harde\n2,'s-Hertogenbosch\n", '"')]
    [InlineData("id,port\n1,'0443\n2,'80\n", '"')]
    [InlineData("'a','b'\n'1','0443\n", '"')]
    [InlineData("id,city\n1,'t Harde\n2,the dogs'\n", '"')]
    [InlineData("'it''s','b'", '\'')]
    public void Quote(string text, char quote) => Assert.Equal(quote, Detect(text).Quote);

    [Fact]
    public void BinaryDataIsRefused()
    {
        Assert.Equal(CsvProblem.Binary, ProblemOf([0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00, 0x08, 0x00, 0x21, 0x00, 0xFF, 0x00]));
        Assert.Equal(CsvProblem.Binary, ProblemOf([1, 0, 0, 0, 2, 0, 0, 0, 200, 0, 0, 0]));
        Assert.Equal(CsvProblem.Binary, ProblemOf([0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Equal(CsvProblem.Binary, ProblemOf([.. Enumerable.Range(0, 2000).Select(i => i % 3 == 0 ? (byte)1 : (byte)'a')]));
    }

    [Fact]
    public void Utf16AndUtf32AreRefusedByName()
    {
        Assert.Equal(CsvProblem.Utf16, ProblemOf([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("a,b\r\n")]));
        Assert.Equal(CsvProblem.Utf16, ProblemOf([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("a,b\r\n")]));
        Assert.Equal(CsvProblem.Utf16, ProblemOf(Encoding.Unicode.GetBytes("a,b\r\n1,2\r\n")));
        Assert.Equal(CsvProblem.Utf16, ProblemOf(Encoding.BigEndianUnicode.GetBytes("a,b\r\n1,2\r\n")));
        foreach (var text in new[] { "a", "a,", "a,b", "a,b\n" })
        {
            Assert.Equal(CsvProblem.Utf16, ProblemOf(Encoding.Unicode.GetBytes(text)));
            Assert.Equal(CsvProblem.Utf16, ProblemOf(Encoding.BigEndianUnicode.GetBytes(text)));
            Assert.Equal(CsvProblem.Utf32, ProblemOf(Encoding.UTF32.GetBytes(text)));
        }

        Assert.Equal(CsvProblem.Utf32, ProblemOf([0xFF, 0xFE, 0, 0, .. Encoding.UTF32.GetBytes("a,b\r\n")]));
        Assert.Equal(CsvProblem.Utf32, ProblemOf([0, 0, 0xFE, 0xFF, 0, 0, 0, (byte)'a']));
        Assert.Equal(CsvProblem.Utf32, ProblemOf(Encoding.UTF32.GetBytes("a,b\r\n1,2\r\n")));
        Assert.Equal(CsvProblem.Utf32, ProblemOf(new UTF32Encoding(bigEndian: true, byteOrderMark: false).GetBytes("Größe,b\r\n1,€\r\n")));
        Assert.Equal(CsvProblem.Utf32, ProblemOf(new UTF32Encoding(bigEndian: true, byteOrderMark: false).GetBytes("a,b\r\n")[..18]));
    }
}
