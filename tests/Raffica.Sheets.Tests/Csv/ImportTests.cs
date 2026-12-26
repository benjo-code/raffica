using System.Globalization;
using System.Text;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Csv;

public sealed class ImportTests : IDisposable
{
    private static readonly CsvOptions s_small = new(ChunkBytes: 4096);

    private static readonly string[] s_header = ["id", "name", "port", "version", "hits", "last", "created", "active", "comment", "late", ""];

    // One value and another that is not of its type.
    private static readonly (string Typed, string Other)[] s_mixed =
        [("7", "0443"), ("2026-03-14", "14.03.2026"), ("14.03.2026", "5"), ("TRUE", "true"), ("1.5", "\"1\"\"\""), ("3", " ")];

    private readonly CsvFixture _files = new();

    public void Dispose() => _files.Dispose();

    private static ColumnType[] Types(CsvImport import) => [.. import.Columns.Select(c => c.Type)];

    private CsvProblem ProblemOf(string text) => Assert.Throws<CsvFormatException>(() => _files.ReadText(text)).Problem;

    // Columns: id, name, port, version, hits, last hit, created (two date styles), active, comment, a column that is typed until its last row, nothing.
    private static List<string[]> Rules(int rows, char mark)
    {
        var random = new Random(4242);
        string[] names = ["Büro-Zugang", "Print; shared", "Block \"test\"", "Web, DMZ", "größer 😀", "=SUM(A1)", "+49 30", "-x", "@home", " space "];
        string[] ports = ["0443", "80", "1-1024", "1-2"];
        string[] versions = ["1.10", "3.4.10", "2.0", ""];
        var table = new List<string[]> { s_header };
        for (var i = 1; i < rows; i++)
        {
            var date = new DateOnly(2020, 1, 1).AddDays(random.Next(2000));
            var iso = date.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture);
            table.Add([
                i.ToString(CultureInfo.InvariantCulture),
                names[random.Next(names.Length)],
                ports[random.Next(ports.Length)],
                versions[random.Next(versions.Length)],
                random.Next(4) == 0 ? "" : (random.Next(100_000) / 4.0).ToString(CultureInfo.InvariantCulture).Replace('.', mark),
                random.Next(5) == 0 ? "" : iso,
                random.Next(2) == 0 ? iso : date.ToString("dd'.'MM'.'yyyy", CultureInfo.InvariantCulture),
                random.Next(2) == 0 ? "TRUE" : "FALSE",
                random.Next(3) == 0 ? "Ticket " + i.ToString(CultureInfo.InvariantCulture) + "\r\nApproved, \"ok\"\nReview" : "",
                i == rows - 1 ? "n/a" : iso,
                "",
            ]);
        }

        return table;
    }

    private static void AssertShows(List<string[]> expected, CsvImport import)
    {
        Assert.Equal(expected[0].Length, import.Columns.Count);
        for (var row = 0; row < expected.Count; row++)
        {
            Assert.Equal(expected[row], CsvFixture.Row(import, row));
        }

        Assert.Equal(expected.Count, import.Workbook.Sheets[0].Cells.RowCount);
    }

    [Theory]
    [InlineData(',', '.', "\r\n")]
    [InlineData(';', ',', "\n")]
    [InlineData('\t', '.', "\r")]
    public void EveryCellPrintsBackAsWritten(char separator, char mark, string lineEnd)
    {
        var rules = Rules(5000, mark);
        var path = _files.Write(string.Concat(rules.Select(r => CsvFixture.Line(r, separator, lineEnd))));

        var normal = CsvFixture.Read(path);
        var small = CsvFixture.Read(path, s_small);

        AssertShows(rules, normal);
        Assert.Equal(
            [ColumnType.Number, ColumnType.Text, ColumnType.Text, ColumnType.Text, ColumnType.Number, ColumnType.Date, ColumnType.Text, ColumnType.Bool, ColumnType.Text, ColumnType.Text, ColumnType.Empty],
            Types(normal));
        Assert.Equal((separator, mark, CsvEncodingKind.Utf8, false), (normal.Format.Separator, normal.Format.DecimalMark, normal.Format.Kind, normal.Format.Provisional));
        Assert.True(normal.Complete);
        Assert.Equal(normal.Columns, small.Columns);
        AssertShows(rules, small);
        Assert.Empty(WorkbookComparer.Differences(normal.Workbook, small.Workbook));

        // Quoted line breaks at the ends of chunks do not make the parallel read give up; lone carriage returns do.
        Assert.Equal(lineEnd == "\r", small.IsSequential);
    }

    [Fact]
    public void TheSheetIsLoadedCleanAndNamedAfterNothingInTheFile()
    {
        var import = _files.ReadText("a,b\n1,2026-03-14\n");
        var workbook = import.Workbook;
        var sheet = Assert.Single(workbook.Sheets);

        Assert.Equal("Sheet1", sheet.Name);
        Assert.True(sheet.IsLoaded);
        Assert.False(sheet.IsDirty || sheet.FormulasChanged || workbook.IsDirty || workbook.Styles.IsDirty || workbook.IsTruncated || workbook.ChangedCells);
        Assert.True(sheet.Cells.Revision > 0);
        Assert.Equal((2, 2), (sheet.Cells.RowCount, sheet.Cells.ColumnCount));
        Assert.Equal(0, import.RowsNotLoaded);
        Assert.False(import.FellBackToWindows1252 || import.HasInvalidBytes);

        // It can be edited like any other.
        var snapshot = sheet.Cells.Snapshot();
        sheet.SetValue(new CellRef(1, 0), CellValue.Str("x"));
        Assert.Equal((1, "x"), (snapshot.Get(1, 0).Number, sheet.Cells.Get(1, 0).Text));
        Assert.True(sheet.IsDirty);
    }

    [Fact]
    public void ADateColumnHasADateStyleAndANumberColumnNone()
    {
        var import = _files.ReadText("n;iso;de\n1;2026-03-14;21.12.2026\n;;\n2;2026-03-15;22.12.2026\n");
        var sheet = import.Workbook.Sheets[0];
        var styles = import.Workbook.Styles;
        string? CodeOf(int style) => styles.NumberFormats.GetValueOrDefault(styles.CellFormats[style].NumberFormatId);

        Assert.Equal([new CsvColumn(ColumnType.Number, DateStyle.None), new CsvColumn(ColumnType.Date, DateStyle.Iso), new CsvColumn(ColumnType.Date, DateStyle.German)], import.Columns);
        Assert.Equal([0, 1, 2], Enumerable.Range(0, 3).Select(sheet.ColumnStyle).Select(s => CodeOf(s) switch { "yyyy-mm-dd" => 1, "dd.mm.yyyy" => 2, _ => 0 }));
        for (var col = 0; col < 3; col++)
        {
            Assert.Equal(0, sheet.Cells.Style(0, col));
            Assert.Equal(sheet.ColumnStyle(col), sheet.Cells.Style(1, col));
            Assert.False(sheet.Cells.Contains(2, col));
            Assert.Equal(CellKind.Number, sheet.Cells.Get(3, col).Kind);
        }

        Assert.Equal(46095, sheet.Cells.Get(1, 1).Number);
    }

    [Fact]
    public void TextsAreSharedWithinAColumnAndNotAcrossColumns()
    {
        var import = _files.ReadText("h,i\na,a\na,b\n");
        var (strings, cells) = (import.Workbook.Strings, import.Workbook.Sheets[0].Cells);

        Assert.Equal(5, strings.Count);
        Assert.Equal(cells.TextId(1, 0), cells.TextId(2, 0));
        Assert.NotEqual(cells.TextId(1, 0), cells.TextId(1, 1));

        // The ids are those of one column after the other, in the order of the first cell of each text.
        Assert.Equal([0, 1, 1], Enumerable.Range(0, 3).Select(row => cells.TextId(row, 0)));
        Assert.Equal([2, 3, 4], Enumerable.Range(0, 3).Select(row => cells.TextId(row, 1)));
        Assert.Equal(["h", "a", "i", "a", "b"], Enumerable.Range(0, strings.Count).Select(strings.TextOf));
    }

    // A column that becomes one of dates later adds no style, because others read the table by then.
    [Theory]
    [InlineData("")]
    [InlineData("a,b\n1,x\n")]
    [InlineData("a,b\n2026-03-14,14.03.2026\n")]
    public void EveryImportHasBothDateFormats(string text)
    {
        var styles = _files.ReadText(text).Workbook.Styles;

        Assert.Equal(["yyyy-mm-dd", "dd.mm.yyyy"], styles.CellFormats.Skip(1).Select(f => styles.NumberFormats[f.NumberFormatId]));
        Assert.False(styles.IsDirty);
    }

    [Fact]
    public void TheHeaderIsNeverTyped()
    {
        var import = _files.ReadText("2024,2025-01-01,TRUE\n1,2025-01-02,FALSE\n");

        Assert.Equal([ColumnType.Number, ColumnType.Date, ColumnType.Bool], Types(import));
        Assert.All(Enumerable.Range(0, 3), col => Assert.Equal(CellKind.Text, import.Workbook.Sheets[0].Cells.Get(0, col).Kind));
        Assert.Equal(["2024", "2025-01-01", "TRUE"], CsvFixture.Row(import, 0));
    }

    [Fact]
    public void OneOtherValueMakesTheWholeColumnText()
    {
        foreach (var (typed, other) in s_mixed)
        {
            var rows = string.Concat(Enumerable.Repeat(typed + "\n", 3000));
            var import = _files.ReadText("h\n" + rows + other + "\n" + rows);
            var cells = import.Workbook.Sheets[0].Cells;

            Assert.Equal([ColumnType.Text], Types(import));
            Assert.Equal((typed, typed, typed), (cells.Get(1, 0).Text, cells.Get(3000, 0).Text, cells.Get(6001, 0).Text));
            Assert.Equal(0, cells.Style(1, 0));
        }
    }

    [Fact]
    public void ShortAndLongRecordsKeepTheirPlaces()
    {
        var import = _files.ReadText("a,b\n1\n\n1,2,3,4\n");

        Assert.Equal(4, import.Columns.Count);
        Assert.Equal(["1", "", "", ""], CsvFixture.Row(import, 1));
        Assert.Equal(["", "", "", ""], CsvFixture.Row(import, 2));
        Assert.Equal(["1", "2", "3", "4"], CsvFixture.Row(import, 3));
    }

    [Fact]
    public void AStrayQuoteFallsBackToSequential()
    {
        var rows = new List<string[]> { "id,text,n".Split(',') };
        var text = new StringBuilder("id,text,n\n");
        for (var i = 1; i < 3000; i++)
        {
            var isStray = i == 700;
            string[] row = [i.ToString(CultureInfo.InvariantCulture), isStray ? "24\" screen" : i % 3 == 0 ? "two\nlines, \"" + i.ToString(CultureInfo.InvariantCulture) + "\"" : "x", "5"];
            rows.Add(row);
            text.Append(isStray ? string.Join(',', row) + "\n" : CsvFixture.Line(row, ',', "\n"));
        }

        var path = _files.Write(text.ToString());
        var small = CsvFixture.Read(path, new CsvOptions(ChunkBytes: 512));

        Assert.True(small.IsSequential);
        AssertShows(rows, small);
        AssertShows(rows, CsvFixture.Read(path));
    }

    // Quotes and line ends anywhere: where the file is cut never shows.
    [Fact]
    public void AnyTextGivesTheSameWorkbookInChunksOfAnySize()
    {
        var random = new Random(4242);
        var sequential = 0;
        for (var i = 0; i < 300; i++)
        {
            var text = new StringBuilder("a,b\n");
            for (var length = random.Next(400); length > 0; length--)
            {
                text.Append("\"\",,\n\n\r1127xü."[random.Next(14)]);
            }

            var path = _files.Write(text.ToString());
            var whole = CsvFixture.Read(path);
            var small = CsvFixture.Read(path, new CsvOptions(ChunkBytes: random.Next(1, 90)));

            Assert.Equal(whole.Columns, small.Columns);
            Assert.Empty(WorkbookComparer.Differences(whole.Workbook, small.Workbook));
            sequential += small.IsSequential ? 1 : 0;
        }

        Assert.InRange(sequential, 30, 299);
    }

    // The first quote makes the cut fall into the quoted field, so the next piece starts with thousands of separators that are text.
    [Fact]
    public void AWronglyCutPieceRefusesNothing()
    {
        var commas = new string(',', 17_000);
        var path = _files.Write("a,b\n24\" x,1\ny,\"one\n" + commas + "\"\n9\" z,2\n");
        var small = CsvFixture.Read(path, new CsvOptions(ChunkBytes: 17_010));

        Assert.True(small.IsSequential);
        Assert.Equal(["y", "one\n" + commas], CsvFixture.Row(small, 2));
        Assert.Equal(["9\" z", "2"], CsvFixture.Row(small, 3));
        Assert.Empty(WorkbookComparer.Differences(CsvFixture.Read(path).Workbook, small.Workbook));
    }

    [Fact]
    public void ARecordOfTooManyColumnsInALaterPieceIsRefused()
    {
        var path = _files.Write("a\n" + string.Concat(Enumerable.Repeat("1\n", 50_000)) + new string(',', 16_384) + "\n");

        Assert.Equal(CsvProblem.TooManyColumns, Assert.Throws<CsvFormatException>(() => CsvFixture.Read(path, new CsvOptions(ChunkBytes: 20_000))).Problem);
    }

    // The blocks of a column are a list that grows; it has to stop at the last row of a sheet.
    [Theory]
    [InlineData(600)]
    [InlineData(1023)]
    public void AColumnWithAGapGoesDownToTheLastRow(int lastBlock)
    {
        var last = lastBlock * 1024;
        var text = new StringBuilder("a,b\n");
        for (var row = 1; row <= last + 1023; row++)
        {
            text.Append(row == 1 || row / 1024 == 513 || row == last ? "1,5\n" : row == last + 1023 ? ",7\n" : "1\n");
        }

        var import = _files.ReadText(text.ToString());
        var cells = import.Workbook.Sheets[0].Cells;

        Assert.Equal([ColumnType.Number, ColumnType.Number], Types(import));
        Assert.Equal((5, 5, 5, 7), (cells.Get(1, 1).Number, cells.Get(513 * 1024, 1).Number, cells.Get(last, 1).Number, cells.Get(last + 1023, 1).Number));
        Assert.Equal((last + 1024, 0), (cells.RowCount, import.RowsNotLoaded));
    }

    [Theory]
    [InlineData("'s-Hertogenbosch")]
    [InlineData("'t Harde")]
    [InlineData("'0443")]
    public void AFieldThatStartsWithAnApostropheSwallowsNothing(string field)
    {
        var import = _files.ReadText("id,x\n1," + field + "\n2,y\n3," + field + "\n4,z\n");

        Assert.Equal(["1", field], CsvFixture.Row(import, 1));
        Assert.Equal(["2", "y"], CsvFixture.Row(import, 2));
        Assert.Equal(["3", field], CsvFixture.Row(import, 3));
        Assert.Equal(["4", "z"], CsvFixture.Row(import, 4));
    }

    [Fact]
    public void NumbersWithThousandsSeparatorsStayText()
    {
        Assert.Equal([ColumnType.Text, ColumnType.Number], Types(_files.ReadText("a,b\n\"1,234\",1\n\"22,500\",2\n")));
        Assert.Equal([ColumnType.Text, ColumnType.Number], Types(_files.ReadText("a;b\n1.234;1\n22.500;2\n")));
        Assert.Equal([ColumnType.Number, ColumnType.Number], Types(_files.ReadText("a;b\n1,234;1\n2,5;2\n")));
    }

    [Fact]
    public void BlankLinesBehindTheLimitAreNoRowsNotLoaded()
    {
        var blank = _files.ReadText("h\n1\n2\n\n\r\n\n", new CsvOptions(MaxRows: 3));
        Assert.Equal((0, false), (blank.RowsNotLoaded, blank.Workbook.IsTruncated));

        var more = _files.ReadText("h\n1\n2\n\n3\n\n,\n", new CsvOptions(MaxRows: 3));
        Assert.Equal((2, true), (more.RowsNotLoaded, more.Workbook.IsTruncated));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(7)]
    public void TheEndMarkOfDosIsNoText(int chunk)
    {
        var import = _files.ReadText("a\n1\n2\n\u001a", new CsvOptions(ChunkBytes: chunk));

        Assert.Equal([ColumnType.Number], Types(import));
        Assert.Equal(3, import.Workbook.Sheets[0].Cells.RowCount);
    }

    [Fact]
    public void ARecordLongerThanAChunkIsRead()
    {
        var comment = string.Concat(Enumerable.Repeat("line of a comment\n", 1500));
        var import = _files.ReadText("a,b\n1,\"" + comment + "\"\n2,x\n", new CsvOptions(ChunkBytes: 64));

        Assert.Equal(["1", comment], CsvFixture.Row(import, 1));
        Assert.Equal(["2", "x"], CsvFixture.Row(import, 2));
    }

    private static byte[] AsciiHeadThen(params byte[] end)
    {
        var ascii = "id;name\r\n" + string.Concat(Enumerable.Range(0, 6000).Select(i => $"{i};name {i}\r\n"));
        return [.. Encoding.ASCII.GetBytes(ascii), .. end];
    }

    [Fact]
    public void AnAsciiHeadWithLater1252BytesIsReread()
    {
        // Valid UTF-8 first and then not: the first name, too, is read as Windows-1252 in the end.
        using var file = CsvFile.Open(_files.Write(AsciiHeadThen([.. "7;"u8, 0xC3, 0xBC, .. "\r\n9;B"u8, 0xFC, .. "ro\r\n"u8])), s_small);

        var first = file.ReadFirstScreen();
        Assert.Equal((CsvEncodingKind.Utf8, true, false), (first.Format.Kind, first.Format.Provisional, first.FellBackToWindows1252));

        var import = file.ReadRest(TestContext.Current.CancellationToken);
        Assert.True(import.FellBackToWindows1252);
        Assert.Equal((CsvEncodingKind.Windows1252, false, 1252), (import.Format.Kind, import.Format.Provisional, import.Format.Encoding.CodePage));
        Assert.Equal(["7", "Ã¼"], CsvFixture.Row(import, 6001));
        Assert.Equal(["9", "Büro"], CsvFixture.Row(import, 6002));
        Assert.False(import.HasInvalidBytes);
    }

    [Fact]
    public void InvalidBytesOfAUtf8FileAreReported()
    {
        var import = CsvFixture.Read(_files.Write([0xEF, 0xBB, 0xBF, .. "a,b\n1,B"u8, 0xFC, .. "ro\n"u8]));

        Assert.True(import.HasInvalidBytes);
        Assert.False(import.FellBackToWindows1252);
        Assert.Equal("B\uFFFDro", CsvFixture.Shown(import, 1, 1));
    }

    [Fact]
    public void NoCellBecomesAFormula()
    {
        string[] values = ["=1+1", "=HYPERLINK(\"http://x\";\"y\")", "+5", "-5+3", "@SUM(A1)", "-5"];
        var import = _files.ReadText("=header\n" + string.Concat(values.Select(v => CsvFixture.Line([v], ';', "\n"))));
        var sheet = import.Workbook.Sheets[0];

        Assert.Equal(0, sheet.Formulas.Count);
        for (var row = 0; row <= values.Length; row++)
        {
            Assert.Equal(-1, sheet.Cells.Formula(row, 0));
            Assert.Equal(CellKind.Text, sheet.Cells.Get(row, 0).Kind);
            Assert.Equal(row == 0 ? "=header" : values[row - 1], CsvFixture.Shown(import, row, 0));
        }
    }

    [Fact]
    public void RowsPastTheLimitAreCountedAndTheWorkbookMarkedTruncated()
    {
        var text = "h\n" + string.Concat(Enumerable.Range(1, 24).Select(i => $"{(i > 9 ? "x" : "")}{i}\n"));
        foreach (var chunk in new[] { 0, 16 })
        {
            var import = _files.ReadText(text, new CsvOptions(MaxRows: 10, ChunkBytes: chunk));

            Assert.Equal((15, true, true), (import.RowsNotLoaded, import.Workbook.IsTruncated, import.Complete));
            Assert.Equal(10, import.Workbook.Sheets[0].Cells.RowCount);
            Assert.Equal("9", CsvFixture.Shown(import, 9, 0));

            // A value that was not loaded has no say in the type.
            Assert.Equal([ColumnType.Number], Types(import));
        }

        var whole = _files.ReadText(text, new CsvOptions(MaxRows: 25));
        Assert.Equal((0, false), (whole.RowsNotLoaded, whole.Workbook.IsTruncated));
    }

    [Fact]
    public void TheFirstScreenIsTheHeaderAndTheFirstRows()
    {
        using var file = CsvFile.Open(_files.Write("n\n" + string.Concat(Enumerable.Range(1, 500).Select(i => i == 400 ? "x\n" : $"{i}\n"))), new CsvOptions(FirstRows: 20));

        var first = file.ReadFirstScreen();
        Assert.Same(first, file.ReadFirstScreen());
        Assert.Equal((false, 21, false), (first.Complete, first.Workbook.Sheets[0].Cells.RowCount, first.Workbook.Sheets[0].IsLoaded));
        Assert.Equal([ColumnType.Number], Types(first));

        var all = file.ReadRest(TestContext.Current.CancellationToken);
        Assert.Same(all, file.ReadRest(TestContext.Current.CancellationToken));
        Assert.Equal((true, 501, true), (all.Complete, all.Workbook.Sheets[0].Cells.RowCount, all.Workbook.Sheets[0].IsLoaded));
        Assert.Equal([ColumnType.Text], Types(all));

        // The first one stays as it was for whoever shows it.
        Assert.Equal(CellKind.Number, first.Workbook.Sheets[0].Cells.Get(1, 0).Kind);
        for (var row = 0; row < 21; row++)
        {
            Assert.Equal(CsvFixture.Shown(all, row, 0), CsvFixture.Shown(first, row, 0));
        }
    }

    [Fact]
    public void AFirstScreenLongerThanTheHeadIsRead()
    {
        var comment = new string('x', 30_000);
        using var file = CsvFile.Open(_files.Write("a,b\n" + string.Concat(Enumerable.Range(0, 50).Select(i => $"{i},{comment}\n"))), new CsvOptions(FirstRows: 20));

        var first = file.ReadFirstScreen();
        Assert.Equal(21, first.Workbook.Sheets[0].Cells.RowCount);
        Assert.Equal(["19", comment], CsvFixture.Row(first, 20));
    }

    [Fact]
    public void ASmallFileIsCompleteWithItsFirstScreen()
    {
        using var file = CsvFile.Open(_files.Write("a,b\n1,2"));

        var first = file.ReadFirstScreen();
        Assert.True(first.Complete && first.Workbook.Sheets[0].IsLoaded);
        Assert.False(first.Format.Provisional);
        Assert.Same(first, file.ReadRest(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ACancelledReadCanBeTriedAgain()
    {
        using var file = CsvFile.Open(_files.Write("a\n" + string.Concat(Enumerable.Range(0, 5000).Select(i => $"{i}\n"))), s_small);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => file.ReadRest(cancelled.Token));
        Assert.Equal(5001, file.ReadRest(TestContext.Current.CancellationToken).Workbook.Sheets[0].Cells.RowCount);
    }

    /// <summary>What another program does to a file that is open.</summary>
    public enum FileChange
    {
        Emptied,
        CutOff,
        Rewritten,

        /// <summary>As <see cref="Rewritten"/>, with a cell that no sheet can hold.</summary>
        RewrittenUnreadably,
    }

    // Many programs empty a file and then write it again. The rows that were found then are no table that ever was.
    [Theory]
    [InlineData(FileChange.Emptied, false)]
    [InlineData(FileChange.Emptied, true)]
    [InlineData(FileChange.CutOff, false)]
    [InlineData(FileChange.CutOff, true)]
    [InlineData(FileChange.Rewritten, false)]
    [InlineData(FileChange.Rewritten, true)]
    [InlineData(FileChange.RewrittenUnreadably, true)]
    public void AFileThatIsCutOffOrRewrittenWhileItIsReadIsNoCompleteTable(FileChange change, bool hasFirstScreen)
    {
        var before = Encoding.UTF8.GetBytes("secret\n" + string.Concat(Enumerable.Repeat("1111\n", 20_000)));
        var path = WriteOld(before);
        using var file = CsvFile.Open(path, new CsvOptions(FirstRows: 20));
        if (hasFirstScreen)
        {
            Assert.False(file.ReadFirstScreen().Complete);
        }

        Change(path, other =>
        {
            switch (change)
            {
                case FileChange.Emptied:
                    other.SetLength(0);
                    break;
                case FileChange.CutOff:
                    other.SetLength(before.Length - 5);
                    break;
                case FileChange.Rewritten:
                    other.Write(Encoding.UTF8.GetBytes("secret\n" + string.Concat(Enumerable.Repeat("2222\n", 20_000))));
                    break;
                default:
                    other.Position = 50_000;
                    other.Write(Encoding.UTF8.GetBytes(new string('x', 40_000)));
                    break;
            }
        });

        var error = Assert.ThrowsAny<IOException>(() => file.ReadRest(TestContext.Current.CancellationToken));
        Assert.DoesNotContain("secret", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Path.GetFileName(path), error.ToString(), StringComparison.Ordinal);

        // Asking again makes no table of it either.
        Assert.ThrowsAny<IOException>(() => file.ReadRest(TestContext.Current.CancellationToken));
    }

    // The same for a file that the first screen would show whole.
    [Fact]
    public void ASmallFileThatIsRewrittenBeforeItIsReadIsNoCompleteTable()
    {
        var path = WriteOld("a\n1\n"u8);
        using var file = CsvFile.Open(path);
        Change(path, other => other.Write("a\n2\n"u8));

        Assert.ThrowsAny<IOException>(file.ReadFirstScreen);
    }

    // A log that a program goes on writing.
    [Theory]
    [InlineData(3)]
    [InlineData(20_000)]
    public void AFileThatGrowsWhileItIsReadOpens(int rows)
    {
        var path = WriteOld(Encoding.UTF8.GetBytes("n\n" + string.Concat(Enumerable.Repeat("1\n", rows))));
        using var file = CsvFile.Open(path, new CsvOptions(FirstRows: 20));
        Append();
        var first = file.ReadFirstScreen();
        Append();

        var all = file.ReadRest(TestContext.Current.CancellationToken);
        Assert.Equal((true, rows + (first.Complete ? 2 : 3)), (all.Complete, all.Workbook.Sheets[0].Cells.RowCount));

        void Append() => Change(path, other =>
        {
            other.Position = other.Length;
            other.Write("2\n"u8);
        });
    }

    /// <summary>A file of an hour ago: a file system with coarse times gives a change right after this another time then.</summary>
    private string WriteOld(ReadOnlySpan<byte> bytes)
    {
        var path = _files.Write(bytes);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1));
        return path;
    }

    private static void Change(string path, Action<FileStream> change)
    {
        using var other = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        change(other);
    }

    [Fact]
    public void ADisposedFileCannotBeRead()
    {
        var file = CsvFile.Open(_files.Write("a\n1\n"));
        file.ReadRest(TestContext.Current.CancellationToken);
        file.Dispose();

        Assert.Throws<ObjectDisposedException>(() => file.ReadRest(TestContext.Current.CancellationToken));
        Assert.Throws<ObjectDisposedException>(file.ReadFirstScreen);
    }

    [Fact]
    public void ARecordThatNeverEndsIsRefused()
    {
        var bytes = new byte[40 * 1024 * 1024];
        Array.Fill(bytes, (byte)'x');
        "a,b\n1,\""u8.CopyTo(bytes);
        using var file = CsvFile.Open(_files.Write(bytes));

        // The header can be shown; the record behind it cannot be read.
        Assert.False(file.ReadFirstScreen().Complete);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(CsvProblem.RecordTooLong, Assert.Throws<CsvFormatException>(() => file.ReadRest(TestContext.Current.CancellationToken)).Problem);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 64L * 1024 * 1024);

        // Without any record there is nothing to show.
        bytes.AsSpan(0, 8).Fill((byte)'x');
        using var single = CsvFile.Open(_files.Write(bytes));
        Assert.Equal(CsvProblem.RecordTooLong, Assert.Throws<CsvFormatException>(single.ReadFirstScreen).Problem);
    }

    [Fact]
    public void ACellOver32767IsRefused()
    {
        var most = new string('ü', 32_767);
        Assert.Equal(most, CsvFixture.Shown(_files.ReadText("a,b\n1," + most + "\n"), 1, 1));
        Assert.Equal(CsvProblem.CellTooLong, ProblemOf("a,b\n1," + most + "x\n"));
        Assert.Equal(CsvProblem.CellTooLong, ProblemOf("a,b\n1," + new string('x', 5_000_000) + "\n"));

        // Doubled quotes count once.
        var quotes = new string('"', 2 * 32_767);
        Assert.Equal(32_767, CsvFixture.Shown(_files.ReadText("a,b\n1,\"" + quotes + "\"\n"), 1, 1).Length);
        Assert.Equal(CsvProblem.CellTooLong, ProblemOf("a,b\n1,\"" + quotes + "\"\"\"\n"));
    }

    [Fact]
    public void MoreThan16384ColumnsAreRefused()
    {
        Assert.Equal("z", CsvFixture.Shown(_files.ReadText("a\n" + new string(',', 16_383) + "z\n"), 1, 16_383));
        Assert.Equal(CsvProblem.TooManyColumns, ProblemOf("a\n" + new string(',', 16_384) + "\n"));
        Assert.Equal(CsvProblem.TooManyColumns, ProblemOf("a\n" + new string(',', 5_000_000)));
    }

    // One cell in each block of 1,024 rows takes 9 KB, so a small file could ask for all the memory there is.
    [Fact]
    public void CellsSpreadOverTooManyBlocksAreRefused()
    {
        var wide = string.Concat(Enumerable.Repeat("1,", 1000)) + "1\n";
        var path = _files.Write("a\n" + string.Concat(Enumerable.Repeat(wide + new string('\n', 1023), 5)));

        using var enough = CsvFile.Open(path, null, maxCellBlocks: 5010);
        Assert.Equal(1001, enough.ReadRest(TestContext.Current.CancellationToken).Columns.Count);
        using var tooFew = CsvFile.Open(path, null, maxCellBlocks: 4000);
        Assert.Equal(CsvProblem.TooManyCells, Assert.Throws<CsvFormatException>(() => tooFew.ReadRest(TestContext.Current.CancellationToken)).Problem);
    }

    [Fact]
    public void ARefusalSaysNothingOfTheContent()
    {
        var error = Assert.Throws<CsvFormatException>(() => _files.ReadText("secret,b\n1," + new string('s', 40_000) + "\n"));

        Assert.DoesNotContain("secret", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("sss", error.ToString(), StringComparison.Ordinal);
        Assert.All(Enum.GetValues<CsvProblem>(), problem => Assert.NotEmpty(new CsvFormatException(problem).Message));
        Assert.Equal(Enum.GetValues<CsvProblem>().Length, Enum.GetValues<CsvProblem>().Select(p => new CsvFormatException(p).Message).Distinct().Count());
    }

    [Fact]
    public void AnEmptyFileAndAHeaderOnlyFileOpen()
    {
        var empty = _files.ReadText("");
        Assert.True(empty.Complete);
        Assert.Empty(empty.Columns);
        Assert.Equal((0, true), (empty.Workbook.Sheets[0].Cells.RowCount, empty.Workbook.Sheets[0].IsLoaded));

        var bom = _files.ReadText("\uFEFF");
        Assert.Empty(bom.Columns);

        foreach (var end in new[] { "", "\n", "\r\n" })
        {
            var header = _files.ReadText("id;name" + end);
            Assert.True(header.Complete);
            Assert.Equal(["id", "name"], CsvFixture.Row(header, 0));
            Assert.Equal([ColumnType.Empty, ColumnType.Empty], Types(header));
        }
    }

    [Fact]
    public void OptionsOutsideTheirRangeAreRefused()
    {
        var path = _files.Write("a\n");

        Assert.Throws<ArgumentOutOfRangeException>(() => CsvFile.Open(path, new CsvOptions(FirstRows: -1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => CsvFile.Open(path, new CsvOptions(ChunkBytes: -1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => CsvFile.Open(path, new CsvOptions(MaxRows: 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => CsvFile.Open(path, new CsvOptions(MaxRows: CellRef.MaxRows + 1)));
    }
}
