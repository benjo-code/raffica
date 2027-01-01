using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.SheetsApp.Tests.Reading;

/// <summary>
/// Sessions whose worker the test holds and releases: in front of each step of the read behind the first ones (<see cref="Rest"/>), and behind each time it published
/// something (<see cref="HoldPublished"/>). Its clock stands still or goes on with each look at it, so nothing here goes by the time.
/// </summary>
public abstract class SessionFixture : IAsyncDisposable
{
    // Only a test that fails waits as long.
    private protected static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly TempFolder _folder = new();
    private readonly List<WorkbookSession> _sessions = [];
    private readonly ConcurrentQueue<Exception> _faults = new();
    private readonly SemaphoreSlim _published = new(0);
    private readonly SemaphoreSlim _goOn = new(0);
    private volatile bool _isHeld;

    // Apart from the list, which a worker must not read while a session is added.
    private volatile WorkbookSession? _latest;
    private int _files;

    private protected static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Closed: the worker waits in front of every step of the read behind the first of the first sheet.</summary>
    private protected ManualResetEventSlim Rest { get; } = new(initialState: true);

    /// <summary>What the clock of the worker goes on with each look, in milliseconds.</summary>
    private protected double Tick { get; set; }

    /// <summary>Called by the worker each time it published something. An assertion that fails there fails the test in the end.</summary>
    private protected Action<WorkbookSession>? OnPublished { get; set; }

    /// <summary>What NOW gives.</summary>
    private protected DateTime Now { get; set; } = new(2026, 6, 15, 12, 0, 0);

    /// <summary>Called instead of the look at the clock when it is there.</summary>
    private protected Func<double>? Clock { get; set; }

    /// <summary>Called before a scene of a sheet is made.</summary>
    private protected Action<int>? BeforeScene { get; set; }

    /// <summary>Called before the colour rules of a sheet are prepared.</summary>
    private protected Action<int>? BeforeRules { get; set; }

    /// <summary>Called on the thread that writes a recovery copy.</summary>
    private protected Action<CancellationToken>? BeforeCopy { get; set; }

    /// <summary>The faults that the test caused itself in each of its sessions. No session may have met any other.</summary>
    private protected int ExpectedFaults { get; set; }

    public async ValueTask DisposeAsync()
    {
        Release();
        Rest.Set();
        foreach (var session in _sessions)
        {
            session.Dispose();
            await session.Stopped.WaitAsync(Patience, CancellationToken.None);
        }

        Rest.Dispose();
        _published.Dispose();
        _goOn.Dispose();
        _folder.Dispose();
        GC.SuppressFinalize(this);
        Assert.Empty(_faults);
        Assert.All(_sessions, session => Assert.Equal(ExpectedFaults, session.Faults));
    }

    private protected static CellRef At(string cell) => CellRange.TryParse(cell, out var range) ? range.First : throw new ArgumentException("No cell.", nameof(cell));

    private protected static CellRange Range(string range) => CellRange.TryParse(range, out var parsed) ? parsed : throw new ArgumentException("No range.", nameof(range));

    /// <summary>Rows with the number of the row in column A.</summary>
    private protected static string Numbers(int count) => Rows(count, _ => string.Empty);

    /// <summary>Rows with the number of the row in column A and more cells behind it.</summary>
    private protected static string Rows(int count, Func<int, string> more) =>
        string.Concat(Enumerable.Range(1, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{i}\"><c r=\"A{i}\"><v>{i}</v></c>{more(i)}</row>")));

    /// <summary>A cell with a formula and the result that a file has for it, or none.</summary>
    private protected static string Formula(string cell, string formula, double? result) =>
        string.Create(CultureInfo.InvariantCulture, $"<c r=\"{cell}\"><f>{formula}</f>{(result is { } value ? string.Create(CultureInfo.InvariantCulture, $"<v>{value}</v>") : string.Empty)}</c>");

    private protected static Func<WorkbookEditor, EditOutcome> Type(int sheet, string cell, double value) =>
        editor => editor.SetValues(Nth(sheet), At(cell), new[,] { { CellValue.Num(value) } });

    private protected static Func<WorkbookEditor, EditOutcome> TypeFormula(int sheet, string cell, string formula) => editor => editor.SetFormula(Nth(sheet), At(cell), formula);

    private protected static CellValue ValueOf(WorkbookSession session, int sheet, string cell) => session.Scene(Nth(sheet))!.Sheet.Cells.Get(At(cell).Row, At(cell).Col);

    private protected static CellMark? MarkOf(WorkbookSession session, int sheet, string cell) =>
        session.Scene(Nth(sheet))!.Facts.Marks.TryGetValue(At(cell), out var mark) ? mark : null;

    private protected static string? FormulaOf(WorkbookSession session, int sheet, string cell) =>
        session.Scene(Nth(sheet))! is var scene ? scene.Formulas.TextAt(scene.Sheet.Cells.Formula(At(cell).Row, At(cell).Col), At(cell)) : null;

    private protected string Write(byte[] bytes, string extension = ".xlsx")
    {
        var path = Path.Combine(_folder.Path, _files++.ToString(CultureInfo.InvariantCulture) + extension);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private protected string Text(string text) => Write(Encoding.UTF8.GetBytes(text), ".csv");

    private protected string Workbook(params string[] sheets) => Write(sheets.Aggregate(new XlsxBuilder(), (builder, rows) => builder.Sheet(rows)).Build());

    private protected SessionSeams Seams() => new()
    {
        AfterPublish = AfterPublish,
        Clock = NewClock(),
        Now = () => Now,
        BeforeScene = sheet => BeforeScene?.Invoke(NumberOf(sheet)),
        BeforeRules = sheet => BeforeRules?.Invoke(NumberOf(sheet)),
        BeforeCopy = token => BeforeCopy?.Invoke(token),
    };

    private protected async Task<WorkbookSession> OpenAsync(string path, CsvOptions? options = null, TimeSpan restHold = default, Func<string, XlsxFile>? openWorkbook = null)
    {
        var session = await WorkbookSession.OpenAsync(
            path, path.EndsWith(".csv", StringComparison.Ordinal), options, CultureInfo.InvariantCulture, new DateOnly(2026, 6, 15), BeforeStep, openWorkbook, Token, restHold, Seams())
            .WaitAsync(Patience, Token);
        return Keep(session);
    }

    private protected WorkbookSession Keep(WorkbookSession session)
    {
        _sessions.Add(session);
        _latest = session;
        return session;
    }

    /// <summary>Opens a file, and ends when it was read and the worker has nothing to do.</summary>
    private protected async Task<WorkbookSession> ReadAsync(string path)
    {
        var session = await OpenAsync(path);
        await UntilIdleAsync(session);
        return session;
    }

    /// <summary>The worker says nothing when it goes to sleep, so this looks again and again.</summary>
    private protected static async Task UntilIdleAsync(WorkbookSession session) => await UntilAsync(() => session.IsIdle, "the worker has something to do for ever");

    private protected static async Task UntilAsync(Func<bool> isThere, string otherwise = "the session did not get there")
    {
        var end = Environment.TickCount64 + (long)Patience.TotalMilliseconds;
        while (!isThere())
        {
            Assert.True(Environment.TickCount64 < end, otherwise);
            await Task.Delay(1, Token);
        }
    }

    private protected static Task<EditReply> DoneAsync(Task<EditReply> edit) => edit.WaitAsync(Patience, Token);

    /// <summary>From now on the worker waits each time it published something, until <see cref="GoOnAsync"/> or a job.</summary>
    private protected void HoldPublished() => _isHeld = true;

    /// <summary>Waits until the worker has published something and is held there.</summary>
    private protected async Task UntilPublishedAsync() => Assert.True(await _published.WaitAsync(Patience, Token), "nothing was published");

    /// <summary>Lets the held worker go on to the next time it publishes something.</summary>
    private protected void GoOn() => _goOn.Release();

    private protected void Release()
    {
        _isHeld = false;
        _goOn.Release();
    }

    private void BeforeStep(ReadStep step)
    {
        if (step.StopRow > ReadSteps.First || step.Sheet != Nth(0))
        {
            Rest.Wait(step.Token);
        }
    }

    private Func<double> NewClock()
    {
        var now = 0.0;
        return () => Clock?.Invoke() ?? (now += Tick);
    }

    private void AfterPublish(CancellationToken token)
    {
        try
        {
            // The opened session is the caller's only a moment later.
            if (OnPublished is { } published && _latest is { } session)
            {
                published(session);
            }
        }
        catch (Exception ex)
        {
            _faults.Enqueue(ex);
        }

        if (_isHeld)
        {
            _published.Release();
            try
            {
                _goOn.Wait(token);
            }
            catch (OperationCanceledException)
            {
                // A job comes first.
            }
        }
    }
}
