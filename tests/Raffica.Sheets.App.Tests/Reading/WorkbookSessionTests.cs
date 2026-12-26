using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.SheetsApp.Tests.Reading;

public sealed class WorkbookSessionTests : IAsyncDisposable
{
    // Only a test that fails waits as long.
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(60);

    // A hold that no test sits out, and what is waited for something that must come before it is over.
    private static readonly TimeSpan s_hold = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_beforeTheHold = TimeSpan.FromSeconds(10);

    private readonly TempFolder _folder = new();
    private readonly List<WorkbookSession> _sessions = [];

    // Closed: the worker waits in front of every step behind the first one, and a job interrupts that wait as it does a read.
    private readonly ManualResetEventSlim _rest = new(initialState: true);
    private readonly ConcurrentQueue<(int Sheet, int StopRow)> _steps = new();
    private int _files;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        _rest.Set();
        foreach (var session in _sessions)
        {
            session.Dispose();
            await Task.WhenAny(session.Stopped).WaitAsync(s_patience, CancellationToken.None);
        }

        _rest.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public async Task TheFirstScreenIsThereBeforeTheRestIsRead()
    {
        _rest.Reset();
        var session = await OpenAsync(Workbook(Numbers(5_000)));

        Assert.Equal(0, session.FirstSheet);
        var first = session.Scene(0)!;
        Assert.False(first.Sheet.IsComplete);
        Assert.Equal((200, 200), (first.Sheet.LoadedRows, first.Sheet.UsedRows));
        Assert.Equal(CellValue.Num(200), first.Sheet.Cells.Get(199, 0));
        Assert.False(session.Outline.IsComplete);

        _rest.Set();
        await UntilAsync(session, () => session.Outline.IsComplete);

        var last = session.Scene(0)!;
        Assert.True(last.Sheet.IsComplete);
        Assert.Equal(CellValue.Num(5_000), last.Sheet.Cells.Get(4_999, 0));
        Assert.Equal([(0, 200), (0, 2_000), (0, 20_000)], _steps.Distinct());

        // What was captured before does not change.
        Assert.Equal(200, first.Sheet.UsedRows);
        Assert.Null(session.Failure);
        Assert.Null(session.Csv);
    }

    [Fact]
    public async Task AMillionRowCsvShowsItsFirstScreenBeforeTheRest()
    {
        const int Rows = 1_000_000;
        var path = PathOf(".csv");
        await using (var writer = new StreamWriter(path))
        {
            writer.Write("id;name\n");
            for (var i = 1; i <= Rows; i++)
            {
                writer.Write(i);
                writer.Write(i % 2 == 0 ? ";even\n" : ";odd\n");
            }
        }

        _rest.Reset();
        var session = await OpenAsync(path);

        var first = session.Scene(0)!;
        Assert.Equal((false, 201, 201), (first.Sheet.IsComplete, first.Sheet.LoadedRows, first.Sheet.UsedRows));
        Assert.Equal((CellValue.Num(200), "even"), (first.Sheet.Cells.Get(200, 0), first.Sheet.Cells.Get(200, 1).Text));
        Assert.Equal((false, ';'), (session.Csv!.IsComplete, session.Csv.Format.Separator));

        _rest.Set();
        await UntilAsync(session, () => session.Outline.IsComplete);

        var last = session.Scene(0)!;
        Assert.Equal((true, Rows + 1), (last.Sheet.IsComplete, last.Sheet.UsedRows));
        Assert.Equal((CellValue.Num(Rows), "even"), (last.Sheet.Cells.Get(Rows, 0), last.Sheet.Cells.Get(Rows, 1).Text));
        Assert.Equal((true, 0L), (session.Csv.IsComplete, session.Csv.RowsNotLoaded));
        Assert.Equal([ColumnType.Number, ColumnType.Text], session.Csv.Columns.Select(c => c.Type));
    }

    [Fact]
    public async Task ALargeTextFileIsCompactedOnceAfterItsRead()
    {
        // Rows alone, no text: exactly as many as it takes.
        var text = await OpenAsync(Text(string.Concat(Enumerable.Repeat("1;2\n", WorkbookSession.CompactFrom))), hold: true);
        Assert.Equal((0, false), (text.Compactions, text.HasReadAll));
        _rest.Set();
        await UntilAsync(text, () => text.Outline.IsComplete);
        Assert.Equal(WorkbookSession.CompactFrom, text.Scene(0)!.Sheet.UsedRows);

        // A job behind the read is answered after what follows the last step, and one behind a change after what follows that.
        await text.SetColumnTypeAsync(0, ColumnType.Text).WaitAsync(s_patience, Token);
        Assert.Equal((1, true), (text.Compactions, text.HasReadAll));
        await text.SetColumnTypeAsync(0, ColumnType.Number).WaitAsync(s_patience, Token);
        Assert.Equal(1, text.Compactions);

        // The rows and the texts of the pool are counted together, and neither alone is enough.
        var half = WorkbookSession.CompactFrom / 2;
        var both = await ReadAsync(Text(string.Concat(Enumerable.Range(0, half).Select(i => $"1;t{i}\n"))));
        await both.SetColumnTypeAsync(0, ColumnType.Text).WaitAsync(s_patience, Token);
        Assert.Equal((half, 1), (both.Scene(0)!.Sheet.UsedRows, both.Compactions));
    }

    // Its read leaves little behind that could be given back, less than the pause is worth.
    [Fact]
    public async Task ALargeWorkbookIsNotCompacted()
    {
        var half = WorkbookSession.CompactFrom / 2;
        var workbook = await ReadAsync(Workbook(Texts(half), Texts(half, first: half + 1)));

        // Answered after what follows the last step.
        await workbook.FormulaAsync(0, default).WaitAsync(s_patience, Token);
        Assert.Equal((0, true), (workbook.Compactions, workbook.HasReadAll));
    }

    [Fact]
    public async Task ASmallFileIsNeverCompacted()
    {
        var large = await ReadAsync(Text(string.Concat(Enumerable.Repeat("1;2\n", WorkbookSession.CompactFrom))));

        var small = await ReadAsync(Text(Records(3_000)));
        await small.SetColumnTypeAsync(0, ColumnType.Text).WaitAsync(s_patience, Token);
        var workbook = await ReadAsync(Workbook(Numbers(3_000)));
        await workbook.FormulaAsync(0, default).WaitAsync(s_patience, Token);

        Assert.Equal((0, 0), (small.Compactions, workbook.Compactions));
        Assert.True(small.HasReadAll && workbook.HasReadAll);
        GC.KeepAlive(large);
    }

    [Fact]
    public async Task ACsvThatFitsTheFirstScreenIsCompleteAtOnce()
    {
        var session = await OpenAsync(Text("a,b\n1,2\n"), options: new CsvOptions { Separator = ',' });

        Assert.True(session.Scene(0)!.Sheet.IsComplete);
        Assert.True(session.Outline.IsComplete);
        Assert.True(session.Csv!.IsComplete);

        // Only what the user chose, so that the next choice can be added to it.
        Assert.Equal((',', (char?)null), (session.Csv.Options.Separator, session.Csv.Options.DecimalMark));
        Assert.Equal([(0, 200)], _steps);
    }

    [Fact]
    public async Task RowsOfACsvThatAreBlankAtTheStartAreNotTakenForRead()
    {
        _rest.Reset();
        var session = await OpenAsync(Text(new string('\n', 1_000) + "a\n"));

        Assert.Equal((false, 0), (session.Scene(0)!.Sheet.IsComplete, session.Scene(0)!.Sheet.LoadedRows));
        _rest.Set();
        await UntilAsync(session, () => session.Outline.IsComplete);
        Assert.Equal("a", session.Scene(0)!.Sheet.Cells.Get(1_000, 0).Text);
    }

    [Fact]
    public async Task TheSheetAskedForIsReadFirst()
    {
        _rest.Reset();
        var session = await OpenAsync(Workbook(Numbers(300), Numbers(10), Numbers(300), Numbers(10)));
        await UntilStepAsync((0, 2_000));

        session.Activate(2);
        await UntilStepAsync((2, 200));
        _rest.Set();
        await UntilAsync(session, () => session.Outline.IsComplete);

        // The wait in front of a step ends with the interruption, and the read of the first sheet goes on where it was.
        Assert.Equal([(0, 200), (0, 2_000), (2, 200), (2, 2_000), (0, 2_000), (1, 200), (3, 200)], _steps);
        Assert.Equal([300, 10, 300, 10], Enumerable.Range(0, 4).Select(i => session.Scene(i)!.Sheet.UsedRows));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Activate(4));
        session.Activate(1);
    }

    [Fact]
    public async Task AFormulaIsAnsweredWhileALargeSheetIsRead()
    {
        _rest.Reset();
        var session = await OpenAsync(Workbook(Formulas(30_000)));
        await UntilStepAsync((0, 2_000));

        Assert.Equal("A5*2", await session.FormulaAsync(0, new CellRef(4, 1)).WaitAsync(s_patience, Token));
        Assert.Null(await session.FormulaAsync(0, new CellRef(4, 0)).WaitAsync(s_patience, Token));
        Assert.Null(await session.FormulaAsync(0, new CellRef(4, 9)).WaitAsync(s_patience, Token));
        Assert.Equal(200, session.Scene(0)!.Sheet.LoadedRows);

        _rest.Set();
        await UntilAsync(session, () => session.Outline.IsComplete);
        Assert.Equal([(0, 200), (0, 2_000), (0, 20_000), (0, 200_000)], _steps.Distinct());
        Assert.Equal("A30000*2", await session.FormulaAsync(0, new CellRef(29_999, 1)).WaitAsync(s_patience, Token));
    }

    [Fact]
    public async Task AFormulaOfARowThatIsNotReadWaitsForItsRow()
    {
        _rest.Reset();
        var session = await OpenAsync(Workbook(Formulas(3_000), Formulas(1)));
        var formula = session.FormulaAsync(0, new CellRef(1_999, 1));
        var behindTheLastRow = session.FormulaAsync(0, new CellRef(500_000, 1));
        var ofASheetNotBegun = session.FormulaAsync(1, new CellRef(0, 1));

        var behindEverySheet = session.FormulaAsync(0, new CellRef(int.MaxValue, 1));

        // It is behind them in the queue and does not wait for them.
        Assert.Equal("A1*2", await session.FormulaAsync(0, new CellRef(0, 1)).WaitAsync(s_patience, Token));
        Assert.False(formula.IsCompleted || behindTheLastRow.IsCompleted || ofASheetNotBegun.IsCompleted);

        _rest.Set();
        Assert.Equal("A2000*2", await formula.WaitAsync(s_patience, Token));
        Assert.Null(await behindTheLastRow.WaitAsync(s_patience, Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => behindEverySheet.WaitAsync(s_patience, Token));
        Assert.Equal("A1*2", await ofASheetNotBegun.WaitAsync(s_patience, Token));
    }

    [Fact]
    public async Task AReadThatIsInterruptedAgainAndAgainLosesNothing()
    {
        const int Rows = 30_000;
        var rows = string.Concat(Enumerable.Range(1, Rows).Select(i => string.Create(CultureInfo.InvariantCulture,
            $"<row r=\"{i}\"><c r=\"A{i}\"><v>{i}</v></c><c r=\"B{i}\"><f>A{i}*2</f><v>{2 * i}</v></c><c r=\"C{i}\"><f t=\"shared\" si=\"0\"{(i == 1 ? $" ref=\"C1:C{Rows}\">A1+1</f>" : "/>")}<v>{i + 1}</v></c></row>")));
        var session = await OpenAsync(Write(new XlsxBuilder().Sheet(rows, after: $"<mergeCells count=\"1\"><mergeCell ref=\"D{Rows - 1}:E{Rows}\"/></mergeCells>").Build()), hold: true);
        await UntilStepAsync((0, 2_000));
        _rest.Set();
        while (!session.Outline.IsComplete)
        {
            Assert.Equal("A3*2", await session.FormulaAsync(0, new CellRef(2, 1)).WaitAsync(s_patience, Token));
        }

        // A step that was begun again was interrupted while it read.
        Assert.True(_steps.Count > _steps.Distinct().Count(), "no read was interrupted");
        var sheet = session.Scene(0)!.Sheet;
        Assert.Equal(Rows, sheet.UsedRows);
        Assert.All(Enumerable.Range(0, Rows), row => Assert.Equal(
            (CellValue.Num(row + 1), CellValue.Num(2 * (row + 1)), CellValue.Num(row + 2)),
            (sheet.Cells.Get(row, 0), sheet.Cells.Get(row, 1), sheet.Cells.Get(row, 2))));
        Assert.Equal($"D{Rows - 1}:E{Rows}", Assert.Single(sheet.Merges).ToString());
        foreach (var row in new[] { 1, 1_999, 2_000, 19_999, 20_000, Rows })
        {
            Assert.Equal($"A{row}+1", await session.FormulaAsync(0, new CellRef(row - 1, 2)).WaitAsync(s_patience, Token));
        }
    }

    [Fact]
    public async Task ATextFileHasNoFormulas()
    {
        _rest.Reset();
        var session = await OpenAsync(Text(Records(1_000)));
        await UntilStepAsync((0, int.MaxValue));

        Assert.Null(await session.FormulaAsync(0, new CellRef(900, 0)).WaitAsync(s_patience, Token));

        // The read would have to start again.
        Assert.Equal([(0, 200), (0, int.MaxValue)], _steps);
    }

    [Fact]
    public async Task ACompleteOutlineMeansThatEverySceneIsThere()
    {
        // As many links as this take a while to copy into the last scene.
        const int Links = 60_000;
        var links = string.Concat(Enumerable.Range(1, Links).Select(i => string.Create(CultureInfo.InvariantCulture, $"<hyperlink ref=\"B{i}\" location=\"A1\"/>")));
        var path = Write(new XlsxBuilder().Sheet(Numbers(300), after: $"<hyperlinks>{links}</hyperlinks>").Build());
        for (var i = 0; i < 5; i++)
        {
            var session = await OpenAsync(path, hold: true);
            using var watches = new ManualResetEventSlim();
            var watch = Task.Factory.StartNew(() =>
            {
                watches.Set();
                var end = Environment.TickCount64 + (long)s_patience.TotalMilliseconds;
                while (!session.Outline.IsComplete && Environment.TickCount64 < end)
                {
                }

                return session.Scene(0)!;
            }, Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Assert.True(watches.Wait(s_patience, Token));
            _rest.Set();

            var scene = await watch.WaitAsync(s_patience, Token);
            Assert.Equal((true, Links), (scene.Sheet.IsComplete, scene.Links.Count));
        }
    }

    [Fact]
    public async Task EveryStepKeepsTheSameLookInstances()
    {
        const string Styles = "<styleSheet xmlns=\"" + XlsxBuilder.Main + "\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>"
            + "<cellXfs count=\"2\"><xf fontId=\"0\"/><xf fontId=\"1\"/></cellXfs></styleSheet>";
        var workbook = Write(new XlsxBuilder().Styles(Styles).Sheet(Numbers(5_000)).Sheet(Numbers(5)).Build());
        var text = Text("day;n\n" + string.Concat(Enumerable.Repeat("2026-03-14;1\n", 1_000)));
        foreach (var path in new[] { workbook, text })
        {
            var session = await OpenAsync(path, hold: true);
            var first = session.Scene(0)!;
            var look = first.Styles.Look(1);
            Assert.NotSame(first.Styles.Default, look);

            var seen = new ConcurrentQueue<SheetScene>();
            session.Changed += () => seen.Enqueue(session.Scene(0)!);
            _rest.Set();

            // The last scene is there a moment before its event.
            await UntilAsync(session, () => session.Outline.IsComplete && seen.Any(scene => scene.Sheet.IsComplete));

            Assert.All(seen, scene => Assert.Same(look, scene.Styles.Look(1)));
            Assert.Same(first.Styles, session.Scene(session.Outline.Sheets.Count - 1)!.Styles);
        }

        // The date column of the text file has that look in both of its workbooks.
        var shown = _sessions[^1].Scene(0)!;
        Assert.Equal((1, 1), (shown.Sheet.Cells.Style(1, 0), shown.Sheet.Cells.Style(1_000, 0)));
        Assert.Equal("2026-03-14", shown.Styles.Look(1).Format.Format(shown.Sheet.Cells.Get(1_000, 0), new FormatContext(false, CultureInfo.InvariantCulture)).Text);
    }

    [Fact]
    public async Task AFileThatEndsEarlyKeepsWhatIsShownAndSaysSo()
    {
        var session = await OpenAsync(Workbook(Numbers(1_000) + "<row r=\"1001\"><c r=\"A1001\" t=\"s\"><v>99</v></c></row>" + Numbers(5, first: 1_002), Numbers(7)), hold: true);
        var waiting = session.FormulaAsync(0, new CellRef(1_500, 0));
        _rest.Set();

        // The other sheet can be read, and is.
        await UntilAsync(session, () => session.Failure is not null && session.Scene(1)?.Sheet.IsComplete == true);

        var error = Assert.IsType<XlsxFormatException>(session.Failure);
        Assert.Equal((error, null), (session.FailureOf(0), session.FailureOf(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.FailureOf(2));
        Assert.Equal((false, 200), (session.Scene(0)!.Sheet.IsComplete, session.Scene(0)!.Sheet.LoadedRows));
        Assert.Equal(CellValue.Num(200), session.Scene(0)!.Sheet.Cells.Get(199, 0));
        Assert.False(session.Outline.IsComplete);
        Assert.Same(error, await Assert.ThrowsAsync<XlsxFormatException>(() => waiting.WaitAsync(s_patience, Token)));

        // What was read still gives answers, and nothing tries the damaged sheet again.
        Assert.Null(await session.FormulaAsync(0, new CellRef(5, 0)).WaitAsync(s_patience, Token));
        Assert.Same(error, await Assert.ThrowsAsync<XlsxFormatException>(() => session.FormulaAsync(0, new CellRef(200, 0)).WaitAsync(s_patience, Token)));
        var steps = _steps.Count;
        session.Activate(0);
        Assert.Null(await session.FormulaAsync(0, new CellRef(5, 0)).WaitAsync(s_patience, Token));
        Assert.Equal(steps, _steps.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFileChangedBehindItsFirstScreenKeepsWhatIsShownAndSaysSo(bool isCutOff)
    {
        // The rows behind the noise are in a part of the file that the first screen does not need.
        const int Piece = 4 * 1024 * 1024;
        var path = Write(new XlsxBuilder().Sheet($"{Numbers(1_000)}<!--{Convert.ToBase64String(Noise(4 * Piece))}-->{Numbers(500, first: 1_001)}").Build());

        // A file system with coarse times gives a change right after this the same time.
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1));
        using var isChanged = new ManualResetEventSlim();
        var session = await OpenAsync(path, hold: true, openWorkbook: file => XlsxFile.Open(file, null, piece =>
        {
            if (piece == 1)
            {
                isChanged.Wait(s_patience, CancellationToken.None);
            }
        }));
        var waiting = session.FormulaAsync(0, new CellRef(1_200, 0));
        await using (var other = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            if (isCutOff)
            {
                other.SetLength(Piece);
            }
            else
            {
                other.Position = Piece;
                other.Write(new byte[Piece]);
            }
        }

        isChanged.Set();
        _rest.Set();

        await UntilAsync(session, () => session.Failure is not null);
        Assert.IsAssignableFrom<IOException>(session.Failure);
        Assert.Same(session.Failure, await Assert.ThrowsAnyAsync<IOException>(() => waiting.WaitAsync(s_patience, Token)));
        var shown = session.Scene(0)!.Sheet;
        Assert.Equal((false, 200, CellValue.Num(200)), (shown.IsComplete, shown.LoadedRows, shown.Cells.Get(199, 0)));
        Assert.False(session.Outline.IsComplete);

        session.Dispose();
        await session.Stopped.WaitAsync(s_patience, Token);
        await using var alone = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATextFileChangedBehindItsFirstScreenKeepsWhatIsShownAndSaysSo(bool isCutOff)
    {
        var path = Text(Records(3_000));

        // A file system with coarse times gives a change right after this the same time.
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1));
        var session = await OpenAsync(path, hold: true);
        await using (var other = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            if (isCutOff)
            {
                other.SetLength(500);
            }
            else
            {
                other.Write(Encoding.UTF8.GetBytes(Records(3_000).Replace('1', '7')));
            }
        }

        _rest.Set();
        await UntilAsync(session, () => session.Failure is not null || session.Outline.IsComplete);

        Assert.IsAssignableFrom<IOException>(session.Failure);
        Assert.Same(session.Failure, session.FailureOf(0));
        var shown = session.Scene(0)!.Sheet;
        Assert.Equal((false, false, 201, CellValue.Num(111)), (session.Csv!.IsComplete, shown.IsComplete, shown.LoadedRows, shown.Cells.Get(111, 0)));
    }

    [Fact]
    public async Task ATextFileThatEndsEarlyKeepsItsFirstScreen()
    {
        var session = await OpenAsync(Text(Records(1_000) + new string('x', 40_000) + "\n"), hold: true);
        var waiting = session.SetColumnTypeAsync(0, ColumnType.Text);
        _rest.Set();

        var error = await Assert.ThrowsAsync<CsvFormatException>(() => waiting.WaitAsync(s_patience, Token));
        Assert.Same(error, session.Failure);
        Assert.Equal(CsvProblem.CellTooLong, error.Problem);
        Assert.Equal((false, 201), (session.Csv!.IsComplete, session.Scene(0)!.Sheet.LoadedRows));
        Assert.Same(error, await Assert.ThrowsAsync<CsvFormatException>(() => session.SetColumnTypeAsync(0, ColumnType.Text).WaitAsync(s_patience, Token)));
    }

    [Fact]
    public async Task AFileThatCannotBeOpenedThrowsWhatTheLibraryThrowsAndStaysClosed()
    {
        var workbook = Write(new byte[100]);
        var damaged = Workbook("<row r=\"1\"><c r=\"A1\" t=\"s\"><v>99</v></c></row>");
        var text = Write([0xFF, 0xFE, 65, 0], ".csv");
        await Assert.ThrowsAsync<XlsxFormatException>(() => OpenAsync(workbook));
        await Assert.ThrowsAsync<XlsxFormatException>(() => OpenAsync(damaged));
        await Assert.ThrowsAsync<CsvFormatException>(() => OpenAsync(text));
        await Assert.ThrowsAsync<FileNotFoundException>(() => OpenAsync(PathOf(".xlsx")));

        // Closed before the caller hears of it.
        Assert.All([workbook, damaged, text], File.Delete);
    }

    [Fact]
    public async Task ACancelledOpenEndsAtOnceAndClosesTheFile()
    {
        var path = Text(Records(1_000));
        using var source = new CancellationTokenSource();
        using var begun = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        var open = WorkbookSession.OpenAsync(path, true, null, CultureInfo.InvariantCulture, default, _ =>
        {
            begun.Set();
            goOn.Wait(s_patience, CancellationToken.None);
        }, null, source.Token);
        Assert.True(begun.Wait(s_patience, Token));

        // The worker is still busy with the file.
        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open.WaitAsync(s_patience, Token));
        goOn.Set();
        await UntilClosedAsync(path);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => OpenAsync(path, token: source.Token));
    }

    [Fact]
    public async Task ACancellationAfterTheOpenChangesNothing()
    {
        using var source = new CancellationTokenSource();
        var session = await OpenAsync(Workbook(Numbers(5_000)), hold: true, token: source.Token);
        await source.CancelAsync();
        _rest.Set();
        await UntilAsync(session, () => session.Outline.IsComplete);
    }

    [Fact]
    public async Task TheRestWaitsForTheFirstFrame()
    {
        var session = await OpenAsync(Workbook(Numbers(5_000)), restHold: s_hold);

        // A job that can end is answered all the same, and it starts no read.
        Assert.Null(await session.FormulaAsync(0, default).WaitAsync(s_beforeTheHold, Token));
        await Task.Delay(200, Token);
        Assert.Equal([(0, 200)], _steps);

        session.ReleaseRead();

        await UntilStepAsync((0, 2_000), s_beforeTheHold);
    }

    [Fact]
    public async Task AnotherSheetOrAQuestionEndsTheWait()
    {
        var switched = await OpenAsync(Workbook(Numbers(300), Numbers(300)), restHold: s_hold);
        switched.Activate(1);
        await UntilStepAsync((1, 200), s_beforeTheHold);

        var asked = await OpenAsync(Workbook(Numbers(5_000)), restHold: s_hold);
        Assert.Null(await asked.FormulaAsync(0, new CellRef(5_000, 0)).WaitAsync(s_beforeTheHold, Token));
    }

    [Fact]
    public async Task ASessionThatIsNeverDrawnReadsOnByItself()
    {
        var session = await OpenAsync(Workbook(Numbers(5_000), Numbers(10)), restHold: TimeSpan.FromMilliseconds(100));

        await UntilAsync(session, () => session.Outline.IsComplete);
    }

    [Fact]
    public async Task ClosingWhileItWaitsStopsAtOnce()
    {
        var path = Workbook(Numbers(5_000));
        var session = await OpenAsync(path, restHold: s_hold);

        // Time for the worker to begin its wait.
        await Task.Delay(100, Token);
        session.Dispose();
        await session.Stopped.WaitAsync(TimeSpan.FromSeconds(5), Token);

        Assert.Equal([(0, 200)], _steps);
        await using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }
    }

    [Fact]
    public async Task NothingIsRaisedAfterDispose()
    {
        WorkbookSession session = null!;
        using var isKnown = new ManualResetEventSlim();
        session = await WorkbookSession.OpenAsync(Workbook(Numbers(3_000)), false, null, CultureInfo.InvariantCulture, default, step =>
        {
            if (step.StopRow > ReadSteps.First)
            {
                // The worker has something to tell, and somebody disposed the session a moment before.
                isKnown.Wait(s_patience, CancellationToken.None);
                session.Dispose();
                throw new InvalidOperationException("a broken read");
            }
        }, null, Token);
        _sessions.Add(session);
        var raised = 0;
        session.Changed += () => raised++;
        isKnown.Set();

        await session.Stopped.WaitAsync(s_patience, Token);
        Assert.Equal("a broken read", session.Failure?.Message);
        Assert.Equal(0, raised);
    }

    [Fact]
    public async Task DisposeWaitsForAHandlerThatIsRunning()
    {
        var session = await OpenAsync(Workbook(Numbers(3_000)), hold: true);
        using var isRunning = new ManualResetEventSlim();
        using var mayEnd = new ManualResetEventSlim();
        var hasEnded = false;
        session.Changed += () =>
        {
            isRunning.Set();
            mayEnd.Wait(s_patience, CancellationToken.None);
            Volatile.Write(ref hasEnded, true);
        };
        _rest.Set();
        Assert.True(isRunning.Wait(s_patience, Token));

        using var isCalled = new ManualResetEventSlim();
        var dispose = Task.Factory.StartNew(() =>
        {
            isCalled.Set();
            session.Dispose();
            return Volatile.Read(ref hasEnded);
        }, Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.True(isCalled.Wait(s_patience, Token));

        // Time for one that does not wait to return.
        await Task.WhenAny(dispose, Task.Delay(200, Token));
        mayEnd.Set();
        Assert.True(await dispose.WaitAsync(s_patience, Token), "Dispose returned while the handler was running");
    }

    [Fact]
    public async Task DisposeDoesNotWaitForTheRead()
    {
        // A read from a slow drive hears of no cancellation.
        using var begun = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        var path = Text(Records(1_000));
        var session = await WorkbookSession.OpenAsync(path, true, null, CultureInfo.InvariantCulture, default, step =>
        {
            if (step.StopRow > ReadSteps.First)
            {
                begun.Set();
                goOn.Wait(s_patience, CancellationToken.None);
            }
        }, null, Token);
        _sessions.Add(session);
        var column = session.SetColumnTypeAsync(0, ColumnType.Text);
        Assert.True(begun.Wait(s_patience, Token));

        await Task.Run(session.Dispose, Token).WaitAsync(s_patience, Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => column.WaitAsync(s_patience, Token));
        Assert.False(session.Stopped.IsCompleted);

        goOn.Set();
        await session.Stopped.WaitAsync(s_patience, Token);
        Assert.NotNull(session.Scene(0));
        session.Dispose();
    }

    [Fact]
    public async Task WhatWaitsAndWhatIsAskedLaterEndsWithDispose()
    {
        var workbook = await OpenAsync(Workbook(Formulas(3_000)), hold: true);
        var text = await OpenAsync(Text(Records(1_000)), hold: true);
        Task[] waiting = [workbook.FormulaAsync(0, new CellRef(2_500, 1)), text.SetColumnTypeAsync(0, ColumnType.Text)];
        Assert.All(waiting, task => Assert.False(task.IsCompleted));

        workbook.Dispose();
        text.Dispose();

        foreach (var task in waiting.Concat([workbook.FormulaAsync(0, default), text.SetColumnTypeAsync(0, ColumnType.Text)]))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(s_patience, Token));
            Assert.True(task.IsCanceled);
        }

        workbook.Activate(0);
        Assert.Null(workbook.Failure);
        Assert.Null(text.Failure);
    }

    [Fact]
    public async Task AHandlerThatThrowsLeavesNobodyWaiting()
    {
        var path = Workbook(Formulas(3_000));
        var session = await OpenAsync(path, hold: true);
        var waiting = session.FormulaAsync(0, new CellRef(2_999, 1));
        session.Changed += () => throw new InvalidOperationException("a broken handler");
        _rest.Set();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(s_patience, Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.Stopped.WaitAsync(s_patience, Token));
        Assert.True(session.FormulaAsync(0, default).IsCanceled);
        File.Delete(path);
    }

    [Fact]
    public async Task AHandlerThatThrowsAfterAColumnWasChangedEndsTheSessionAndNotTheChange()
    {
        var session = await OpenAsync(Text("id;name\n1;a\n"));
        Assert.True(session.Outline.IsComplete);
        session.Changed += () => throw new InvalidOperationException("a broken handler");

        var retype = await session.SetColumnTypeAsync(0, ColumnType.Text).WaitAsync(s_patience, Token);
        Assert.Equal(1, retype.Converted);
        Assert.Equal("1", session.Scene(0)!.Sheet.Cells.Get(1, 0).Text);

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.Stopped.WaitAsync(s_patience, Token));
        Assert.True(session.SetColumnTypeAsync(0, ColumnType.Number).IsCanceled);
    }

    [Fact]
    public async Task OnlyAJobThatChangedSomethingIsRaised()
    {
        var workbook = await OpenAsync(Workbook(Formulas(3)));
        var text = await OpenAsync(Text("id;name\n1;a\n"));
        var (ofWorkbook, ofText) = (0, 0);
        workbook.Changed += () => ofWorkbook++;
        text.Changed += () => ofText++;

        // Each one is over with its event when the next one is answered.
        await workbook.FormulaAsync(0, new CellRef(0, 1)).WaitAsync(s_patience, Token);
        await workbook.FormulaAsync(0, new CellRef(1, 1)).WaitAsync(s_patience, Token);
        Assert.Equal(0, ofWorkbook);

        await text.SetColumnTypeAsync(0, ColumnType.Text).WaitAsync(s_patience, Token);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => text.SetColumnTypeAsync(2, ColumnType.Text).WaitAsync(s_patience, Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => text.SetColumnTypeAsync(2, ColumnType.Text).WaitAsync(s_patience, Token));
        Assert.Equal(1, ofText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheFileCanBeDeletedAfterDispose(bool isCsv)
    {
        // Large enough that the workbook is still read from the disk behind the first screen.
        var path = isCsv ? Text(Records(1_000)) : Write(new XlsxBuilder().Sheet(Numbers(3_000)).Entry("xl/media/image1.png", Noise(9 * 1024 * 1024)).Build());
        var session = await OpenAsync(path, hold: true);
        session.Dispose();
        await session.Stopped.WaitAsync(s_patience, Token);

        // Nobody else has it: this fails as long as any handle is open.
        await using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }

        File.Delete(path);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task TheOutlineListsHiddenSheetsNamesTablesDrawingsAndExternalLinks()
    {
        var sheets = await ReadAsync(Corpus("generated-sheets"));
        Assert.Equal(
            [
                new SheetEntry(0, "Data & more", SheetKind.Cells, SheetVisibility.Visible, false),
                new SheetEntry(1, "Hidden", SheetKind.Cells, SheetVisibility.Hidden, false),
                new SheetEntry(2, "Very hidden", SheetKind.Cells, SheetVisibility.VeryHidden, false),
                new SheetEntry(3, "Größe ≤ 31 Zeichen 日本 (x)", SheetKind.Cells, SheetVisibility.Visible, false),
                new SheetEntry(4, "Chart", SheetKind.Chart, SheetVisibility.Visible, false),
            ],
            sheets.Outline.Sheets);
        Assert.Equal(3, sheets.FirstSheet);
        Assert.Null(sheets.Scene(4));
        Assert.Null(await sheets.FormulaAsync(4, default).WaitAsync(s_patience, Token));

        var objects = (await ReadAsync(Corpus("generated-objects"))).Outline;
        Assert.Equal([(0, "Zones", "A1:C6"), (0, "Plain", "E1:F3")], objects.Tables.Select(t => (t.Sheet, t.Name, t.Range.ToString())));
        Assert.Equal([0], objects.SheetsWithDrawings);
        Assert.Equal(0, objects.ExternalLinks);

        // The first of the two is the workbook the second one refers to.
        Assert.Equal(0, (await ReadAsync(Corpus("poi-link-external-workbook-a"))).Outline.ExternalLinks);
        Assert.Equal(1, (await ReadAsync(Corpus("poi-link-external-workbook-b"))).Outline.ExternalLinks);
    }

    [Fact]
    public async Task TheOutlineGrowsWithTheSheetsThatAreRead()
    {
        const string RightToLeft = "<sheetViews><sheetView rightToLeft=\"1\" workbookViewId=\"0\"/></sheetViews>";
        var session = await OpenAsync(
            Write(new XlsxBuilder()
                .Sheet(Numbers(300), RightToLeft, "<hyperlinks><hyperlink ref=\"A2\" location=\"Sheet2!A1\"/></hyperlinks>")
                .Sheet(Numbers(1), RightToLeft)
                .Workbook(after: "<definedNames><definedName name=\"All\">Sheet1!$A$1:$A$9</definedName><definedName name=\"Own\" localSheetId=\"1\" hidden=\"1\">Sheet2!$A$1</definedName></definedNames>")
                .Build()),
            hold: true);

        Assert.Equal([true, false], session.Outline.Sheets.Select(s => s.RightToLeft));
        Assert.Equal([new NameEntry("All", null, "Sheet1!$A$1:$A$9", false), new NameEntry("Own", 1, "Sheet2!$A$1", true)], session.Outline.Names);
        Assert.Empty(session.Scene(0)!.Links);

        _rest.Set();
        await UntilAsync(session, () => session.Outline.IsComplete);
        Assert.Equal([true, true], session.Outline.Sheets.Select(s => s.RightToLeft));
        Assert.Equal("Sheet2!A1", Assert.Single(session.Scene(0)!.Links).Location);
    }

    [Fact]
    public async Task AWorkbookWithoutAVisibleSheetOfCellsHasNoFirstSheet()
    {
        var session = await ReadAsync(Write(new XlsxBuilder().Sheet(Numbers(3), state: "hidden").Build()));

        Assert.Equal(-1, session.FirstSheet);
        Assert.Equal(3, session.Scene(0)!.Sheet.UsedRows);
    }

    [Fact]
    public async Task EveryFileOfTheCorpusIsReadToItsEnd()
    {
        var files = Directory.EnumerateFiles(Path.Combine(TestData.Root, "testdata", "sheets-corpus"), "*.*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f) is ".xlsx" or ".xlsm" or ".csv")
            .ToList();
        Assert.True(files.Count > 40, $"{files.Count} files");
        foreach (var file in files)
        {
            using var session = await ReadAsync(file);
            Assert.Null(session.Failure);
            Assert.All(session.Outline.Sheets, sheet => Assert.Equal(sheet.Kind == SheetKind.Cells, session.Scene(sheet.Index)?.Sheet.IsComplete == true));
        }
    }

    [Fact]
    public async Task TheRulesOfASceneArePrepared()
    {
        const string Rules = "<conditionalFormatting sqref=\"A1:A300\"><cfRule type=\"top10\" priority=\"1\" dxfId=\"0\" rank=\"1\"/></conditionalFormatting>";
        var session = await ReadAsync(Write(new XlsxBuilder()
            .Styles($"<styleSheet xmlns=\"{XlsxBuilder.Main}\"><cellXfs><xf/></cellXfs><dxfs><dxf><font><b/></font></dxf></dxfs></styleSheet>")
            .Sheet(Numbers(300), after: Rules)
            .Build()));

        var scene = session.Scene(0)!;
        Assert.True(Look(299).Font.Bold);
        Assert.False(Look(298).Font.Bold);

        CellLook Look(int row) => scene.Rules.Apply(scene.Styles.Default, new CellRef(row, 0), scene.Sheet.Cells.Get(row, 0), out _);
    }

    [Fact]
    public async Task AColumnTypeSetBeforeTheEndAppliesToAllRows()
    {
        var session = await OpenAsync(Text(Records(5_000)), hold: true);
        var shown = session.Scene(0)!;
        var toText = session.SetColumnTypeAsync(0, ColumnType.Text);
        var toBool = session.SetColumnTypeAsync(1, ColumnType.Bool);
        await UntilStepAsync((0, int.MaxValue));
        Assert.False(toText.IsCompleted || toBool.IsCompleted);

        _rest.Set();
        var text = await toText.WaitAsync(s_patience, Token);
        var logical = await toBool.WaitAsync(s_patience, Token);

        // The read was not begun again for them.
        Assert.Equal([(0, 200), (0, int.MaxValue)], _steps);
        Assert.Equal((5_000, 0), (text.Converted, text.LeftAsText));
        Assert.Equal((0, 5_000), (logical.Converted, logical.LeftAsText));
        Assert.Equal([ColumnType.Text, ColumnType.Bool], session.Csv!.Columns.Select(c => c.Type));
        var cells = session.Scene(0)!.Sheet.Cells;
        Assert.All(Enumerable.Range(1, 5_000), row => Assert.Equal(row.ToString(CultureInfo.InvariantCulture), cells.Get(row, 0).Text));
        Assert.Equal(CellValue.Num(1), shown.Sheet.Cells.Get(1, 0));

        var back = await session.SetColumnTypeAsync(0, ColumnType.Number).WaitAsync(s_patience, Token);
        Assert.Equal((5_000, 0), (back.Converted, back.LeftAsText));
        Assert.Equal(CellValue.Num(5_000), session.Scene(0)!.Sheet.Cells.Get(5_000, 0));

        // A wrong question ends its own task and nothing else.
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.SetColumnTypeAsync(2, ColumnType.Text).WaitAsync(s_patience, Token));
        Assert.Null(session.Failure);
    }

    [Fact]
    public async Task AWorkbookHasNoColumnTypes()
    {
        var session = await OpenAsync(Workbook(Numbers(1)));
        Assert.Throws<InvalidOperationException>(() => { _ = session.SetColumnTypeAsync(0, ColumnType.Text); });
    }

    [Fact]
    public async Task ReadingLeavesNoDirtyWorkbook()
    {
        var workbook = await ReadAsync(Corpus("generated-objects"));
        await workbook.FormulaAsync(0, default).WaitAsync(s_patience, Token);
        var text = await ReadAsync(Text(Records(1_000)));
        await text.SetColumnTypeAsync(0, ColumnType.Date).WaitAsync(s_patience, Token);
        foreach (var session in new[] { workbook, text })
        {
            Assert.Throws<InvalidOperationException>(() => session.StoppedWorkbook);
            session.Dispose();
            await session.Stopped.WaitAsync(s_patience, Token);

            var model = session.StoppedWorkbook;
            Assert.False(model.IsDirty || model.Styles.IsDirty || model.ChangedCells || model.Sheets.Any(s => s.IsDirty));
        }
    }

    private static string Numbers(int count, int first = 1) => string.Concat(Enumerable.Range(first, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{i}\"><c r=\"A{i}\"><v>{i}</v></c></row>")));

    private static string Formulas(int count) =>
        string.Concat(Enumerable.Range(1, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{i}\"><c r=\"A{i}\"><v>{i}</v></c><c r=\"B{i}\"><f>A{i}*2</f><v>{2 * i}</v></c></row>")));

    private static string Texts(int count, int first = 1) => string.Concat(Enumerable.Range(first, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{i - first + 1}\"><c r=\"A{i - first + 1}\" t=\"inlineStr\"><is><t>n{i}</t></is></c></row>")));

    private static string Records(int count) => "id;name\n" + string.Concat(Enumerable.Range(1, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"{i};n{i}\n")));

    private static byte[] Noise(int count)
    {
        var bytes = new byte[count];
        new Random(4242).NextBytes(bytes);
        return bytes;
    }

    private static string Corpus(string id) => Path.Combine(TestData.Root, "testdata", "sheets-corpus", id, id + ".xlsx");

    private string PathOf(string extension) => Path.Combine(_folder.Path, _files++.ToString(CultureInfo.InvariantCulture) + extension);

    private string Write(byte[] bytes, string extension = ".xlsx")
    {
        var path = PathOf(extension);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private string Text(string text) => Write(Encoding.UTF8.GetBytes(text), ".csv");

    private string Workbook(params string[] sheets) => Write(sheets.Aggregate(new XlsxBuilder(), (builder, rows) => builder.Sheet(rows)).Build());

    private async Task<WorkbookSession> OpenAsync(
        string path, bool hold = false, CsvOptions? options = null, Func<string, XlsxFile>? openWorkbook = null, CancellationToken? token = null, TimeSpan restHold = default)
    {
        if (hold)
        {
            _rest.Reset();
        }

        var session = await WorkbookSession.OpenAsync(path, path.EndsWith(".csv", StringComparison.Ordinal), options, CultureInfo.InvariantCulture, new DateOnly(2026, 12, 25), step =>
        {
            _steps.Enqueue((step.Sheet, step.StopRow));
            if (step.StopRow > ReadSteps.First)
            {
                _rest.Wait(step.Token);
            }
        }, openWorkbook, token ?? Token, restHold).WaitAsync(s_patience, Token);
        _sessions.Add(session);
        return session;
    }

    private async Task<WorkbookSession> ReadAsync(string path)
    {
        var session = await OpenAsync(path);
        await UntilAsync(session, () => session.Outline.IsComplete);
        return session;
    }

    private static async Task UntilAsync(WorkbookSession session, Func<bool> isThere)
    {
        // Left to the collector: a call of the event that began before the handler was taken away can still release it, and an exception there ends the session.
        var changed = new SemaphoreSlim(0);
        void Release() => changed.Release();
        session.Changed += Release;
        try
        {
            while (!isThere())
            {
                Assert.True(await changed.WaitAsync(s_patience, Token), "the session did not get there");
            }
        }
        finally
        {
            session.Changed -= Release;
        }
    }

    private async Task UntilStepAsync((int Sheet, int StopRow) step, TimeSpan? patience = null)
    {
        var end = Environment.TickCount64 + (long)(patience ?? s_patience).TotalMilliseconds;
        while (!_steps.Contains(step))
        {
            Assert.True(Environment.TickCount64 < end, "the step was not begun");
            await Task.Delay(1, Token);
        }
    }

    private static async Task UntilClosedAsync(string path)
    {
        var end = Environment.TickCount64 + (long)s_patience.TotalMilliseconds;
        while (true)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return;
            }
            catch (IOException) when (Environment.TickCount64 < end)
            {
                await Task.Delay(5, Token);
            }
        }
    }
}
