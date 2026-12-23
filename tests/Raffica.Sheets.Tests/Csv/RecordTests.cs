using System.Text;
using Raffica.Sheets.Csv;
using Xunit;

namespace Raffica.Sheets.Tests.Csv;

public sealed class RecordTests
{
    private static (List<string[]> Records, int Position) Read(string text, bool isFinal = true)
    {
        var data = Encoding.UTF8.GetBytes(text);
        var parser = new CsvRecordParser(data, (byte)',', (byte)'"', isFinal);
        var fields = new CsvFieldList();
        var records = new List<string[]>();
        var buffer = Array.Empty<char>();
        while (true)
        {
            fields.Clear();
            if (!parser.TryRead(fields))
            {
                return (records, parser.Position);
            }

            var record = new string[fields.Count];
            for (var i = 0; i < record.Length; i++)
            {
                record[i] = CsvRecordParser.Decode(data, fields.Items[i], Encoding.UTF8, (byte)'"', ref buffer).ToString();
            }

            records.Add(record);
        }
    }

    [Theory]
    [InlineData("a,b\r\nc,d\r\n", "a|b/c|d")]
    [InlineData("a,b\nc,d", "a|b/c|d")]
    [InlineData("a,b\rc,d\r", "a|b/c|d")]
    [InlineData("a,,\n,", "a||/|")]
    [InlineData("a\n\nb\n", "a//b")]
    [InlineData(" a , b \n", " a | b ")]
    [InlineData("\"a,b\",\"c\r\nd\"\n", "a,b|c\r\nd")]
    [InlineData("\"a \"\"b\"\" c\",\"\",\"\"\"\"\n", "a \"b\" c||\"")]
    [InlineData("a\"b,c\"\n", "a\"b|c\"")]
    [InlineData("\"5\" pipe\",x\n", "5 pipe\"|x")]
    [InlineData("\"a\"\"b\"c\"\"d,x\n", "a\"bc\"\"d|x")]
    [InlineData("\"never closed,\nb\n", "never closed,\nb\n")]
    public void Splits(string text, string expected) =>
        Assert.Equal(expected, string.Join('/', Read(text).Records.Select(r => string.Join('|', r))));

    [Fact]
    public void NoTextGivesNoRecord() => Assert.Empty(Read("").Records);

    [Theory]
    [InlineData("a,b\nc,d", 4)]
    [InlineData("a,b\n\"c", 4)]
    [InlineData("a,b\n\"c\"", 4)]
    [InlineData("a,b\nc\r", 4)]
    [InlineData("a,b\nc,", 4)]
    [InlineData("a,b\n\"c\"d", 4)]
    [InlineData("a,b\nc\n", 6)]
    public void ARecordThatMayGoOnIsNotRead(string text, int position)
    {
        var (records, end) = Read(text, isFinal: false);

        Assert.Equal(["a", "b"], records[0]);
        Assert.Equal(position == 4 ? 1 : 2, records.Count);
        Assert.Equal(position, end);
    }
}
