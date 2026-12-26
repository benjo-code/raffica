using System.Globalization;
using System.Text;
using Raffica.Sheets.Csv;
using Xunit;

namespace Raffica.Sheets.Tests.Csv;

public sealed class TyperTests
{
    private static CsvColumn TypeOf(string text, char mark = '.', double? value = null)
    {
        var column = ColumnTyper.Detect(Encoding.UTF8.GetBytes(text), (byte)mark, out var number);
        if (column.Type != ColumnType.Text)
        {
            Assert.Equal(text, ColumnTyper.Show(column, number, mark));
        }

        if (value is { } expected)
        {
            Assert.Equal(expected, number);
        }

        return column;
    }

    [Theory]
    [InlineData("0443")]
    [InlineData("1.10")]
    [InlineData("1-2")]
    [InlineData("3.4.10")]
    [InlineData("+5")]
    [InlineData("1e3")]
    [InlineData("1234567890123456")]
    [InlineData("-1234567890123456")]
    [InlineData("100000000000000000000")]
    [InlineData("0.1234567890123456")]
    [InlineData("12,5 ")]
    [InlineData("12,5")]
    [InlineData("1E400")]
    [InlineData("1E3")]
    [InlineData("31.02.2026")]
    [InlineData("1.2.2026")]
    [InlineData("2026-13-01")]
    [InlineData("2026-3-14")]
    [InlineData("1900-02-01")]
    [InlineData("1900-02-28")]
    [InlineData("true")]
    [InlineData("-0")]
    [InlineData("-")]
    [InlineData("-05")]
    [InlineData("5.")]
    [InlineData(".5")]
    [InlineData(" 5")]
    [InlineData("=1+1")]
    [InlineData("@5")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("٣")]
    public void StaysText(string v) => Assert.Equal(ColumnType.Text, TypeOf(v).Type);

    [Theory]
    [InlineData("-5", ColumnType.Number, -5)]
    [InlineData("0", ColumnType.Number, 0)]
    [InlineData("123456789012345", ColumnType.Number, 123456789012345)]
    [InlineData("-0.25", ColumnType.Number, -0.25)]
    [InlineData("1E+20", ColumnType.Number, 1E20)]
    [InlineData("1900-03-01", ColumnType.Date, 61)]
    [InlineData("2026-03-14", ColumnType.Date, 46095)]
    [InlineData("21.12.2026", ColumnType.Date, 46377)]
    [InlineData("29.02.2024", ColumnType.Date, 45351)]
    [InlineData("TRUE", ColumnType.Bool, 1)]
    [InlineData("FALSE", ColumnType.Bool, 0)]
    public void Types(string v, ColumnType t, double value) => Assert.Equal(t, TypeOf(v, value: value).Type);

    [Theory]
    [InlineData('.')]
    [InlineData(',')]
    public void ATextOfTheWorkbookIsReadAsItsBytesInTheFile(char mark)
    {
        string[] written =
        [
            "", " ", "0", "-0", "5", "-5", "+5", " 5", "5 ", "0443", "007", "-05", "1.5", "1,5", "1.50", "1,50", "-0.25", "-0,25", ".5", ",5", "5.", "5,",
            "1,234.5", "1.234,5", "1E+20", "1e3", "123456789012345", "1234567890123456", "0.1234567890123456", "1111111111111111111111111111111111111111",
            "2026-03-14", "14.03.2026", "1900-02-28", "1900-03-01", "31.02.2026", "2026-3-14", "TRUE", "FALSE", "true", "x", "12\u00a0", "\u0663", "\u00e4",
        ];
        CsvColumn[] columns =
        [
            ColumnTyper.Text, ColumnTyper.Empty, new(ColumnType.Number, DateStyle.None), new(ColumnType.Date, DateStyle.Iso),
            new(ColumnType.Date, DateStyle.German), new(ColumnType.Bool, DateStyle.None),
        ];
        var values = 0;
        foreach (var text in written)
        {
            foreach (var column in columns)
            {
                var fromFile = ColumnTyper.TryParse(Encoding.UTF8.GetBytes(text), column, (byte)mark, out var first);
                var fromCell = ColumnTyper.TryParse(text, column, mark, out var second);

                Assert.Equal((text, column, fromFile), (text, column, fromCell));
                if (fromCell)
                {
                    values++;
                    Assert.Equal(first, second);
                    Assert.Equal(text, ColumnTyper.Show(column, second, mark));
                }
            }
        }

        Assert.NotEqual(0, values);
    }

    [Fact]
    public void ADateHasTheStyleItIsWrittenIn()
    {
        Assert.Equal(DateStyle.Iso, TypeOf("2026-03-14").Style);
        Assert.Equal(DateStyle.German, TypeOf("21.12.2026").Style);
    }

    [Fact]
    public void OnlyTheMarkOfTheFileIsADecimalMark()
    {
        Assert.Equal(ColumnType.Number, TypeOf("12,5", ',', 12.5).Type);
        Assert.Equal(ColumnType.Text, TypeOf("12.5", ',').Type);
        Assert.Equal(ColumnType.Text, TypeOf("1,10", ',').Type);
    }

    // Whatever is typed prints back as it was written (TypeOf checks it), and a plain number of up to 15 digits is typed.
    [Fact]
    public void ATypedNumberPrintsBack()
    {
        var random = new Random(4242);
        for (var i = 0; i < 20_000; i++)
        {
            var digits = random.NextInt64(1, 1_000_000_000_000_000).ToString(CultureInfo.InvariantCulture)[..random.Next(1, 7)];
            var text = (random.Next(2) == 0 ? "-" : "") + digits;
            Assert.Equal(ColumnType.Number, TypeOf(text).Type);
            _ = TypeOf(text + "." + random.Next(100_000).ToString("00000", CultureInfo.InvariantCulture));
            _ = TypeOf(random.NextDouble().ToString("R", CultureInfo.InvariantCulture));
        }
    }
}
