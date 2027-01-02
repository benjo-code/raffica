using System.Collections.Concurrent;
using System.Globalization;
using Raffica.Hosting.Recovery;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Reading;
using Raffica.TestSupport;

namespace Raffica.Sheets.RecoveryHarness;

/// <summary>
/// The process that <c>KilledProcessTests</c> of the Sheets app kills. It makes the edits of <see cref="RecoverySteps"/> in a real session, a new workbook or a file, with the real autosave
/// and store beside it, and prints <c>WRITING</c> when a copy begins to be written and <c>COPY &lt;steps&gt;</c> when one with so many steps is done. Then it waits to be killed, and
/// ends by itself after five minutes. The thread of <see cref="Main"/> is the UI thread: the edits, the beat and what follows a copy run on it, as in the app.
/// </summary>
internal static class Program
{
    private const string Usage = "usage: --folder <dir> --interval-ms <n> --step-ms <n> --steps <n> [--file <xlsx>]";

    private static int Main(string[] args)
    {
        var options = args.Chunk(2).Where(static pair => pair.Length == 2).ToDictionary(static pair => pair[0], static pair => pair[1]);
        if (!options.TryGetValue("--folder", out var folder) || Number("--interval-ms") is not { } interval || Number("--step-ms") is not { } pause || Number("--steps") is not { } steps)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        var ui = new Pump();
        SynchronizationContext.SetSynchronizationContext(ui);
        var (culture, today) = (CultureInfo.InvariantCulture, new DateOnly(2026, 12, 25));
        var seams = new SessionSeams { BeforeCopy = static _ => Say("WRITING") };
        using var session = (options.TryGetValue("--file", out var file)
            ? WorkbookSession.OpenAsync(file, isCsv: false, null, culture, today, null, null, CancellationToken.None, seams: seams)
            : WorkbookSession.NewAsync("Sheet1", letter: false, culture, today, WorkbookSession.RestHold, seams)).GetAwaiter().GetResult();
        var subject = new Subject(session);
        using var clock = new Beat(ui, TimeSpan.FromMilliseconds(interval));
        using var scheduler = new AutosaveScheduler(new RecoveryStore(folder, ".xlsx"), clock, static () => true);

        // The number of steps by the state they led to.
        var stepsOf = new Dictionary<long, int>();
        var said = -1L;
        clock.Behind = async () =>
        {
            await scheduler.WhenIdleAsync();
            if (subject.LastState is { } state && state != said && stepsOf.TryGetValue(state, out var count))
            {
                said = state;
                Say(string.Create(CultureInfo.InvariantCulture, $"COPY {count}"));
            }
        };
        scheduler.Track(subject);
        ui.Post(async _ => await EditAsync(), null);
        ui.Run(TimeSpan.FromMinutes(5));
        return 0;

        async Task EditAsync()
        {
            // No edit is taken before the sheet was read.
            session.ReleaseRead();
            while (!session.IsIdle)
            {
                await Task.Delay(1);
            }

            for (var step = 1; step <= steps; step++)
            {
                var number = step;
                var reply = await session.EditAsync(RecoverySteps.Sheet, editor => RecoverySteps.Do(editor, number));
                if (reply.Outcome.Refusal != EditRefusal.None)
                {
                    Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"step {step}: {reply.Outcome.Refusal}"));
                    Environment.Exit(3);
                }

                stepsOf[reply.State] = step;
                await Task.Delay(pause);
            }
        }

        int? Number(string name) => options.TryGetValue(name, out var text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    private static void Say(string line)
    {
        Console.Out.WriteLine(line);
        Console.Out.Flush();
    }

    /// <summary>What is posted runs on the thread that calls <see cref="Run"/>, in order.</summary>
    private sealed class Pump : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Run, object? State)> _queue = [];

        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        public void Run(TimeSpan time)
        {
            using var end = new CancellationTokenSource(time);
            try
            {
                foreach (var (run, state) in _queue.GetConsumingEnumerable(end.Token))
                {
                    run(state);
                }
            }
            catch (OperationCanceledException)
            {
                // Nobody killed it.
            }
        }
    }

    /// <summary>
    /// A beat of its own instead of the thirty seconds of the autosave. It is left out while the pass of the one before runs: a beat shorter than a copy would ask for the next pass each
    /// time, and no pass would ever end.
    /// </summary>
    private sealed class Beat(Pump ui, TimeSpan interval) : IRecoveryClock, IDisposable
    {
        private Timer? _timer;
        private bool _isRunning;

        public Func<Task>? Behind { get; set; }

        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

        public IDisposable Every(TimeSpan requested, Action tick) => _timer = new Timer(
            _ => ui.Post(
                async _ =>
                {
                    if (_isRunning)
                    {
                        return;
                    }

                    _isRunning = true;
                    tick();
                    await (Behind?.Invoke() ?? Task.CompletedTask);
                    _isRunning = false;
                },
                null),
            null,
            interval,
            interval);

        public void Dispose() => _timer?.Dispose();
    }

    /// <summary>The workbook as the autosave sees it. The one of the app needs a tab with its page.</summary>
    private sealed class Subject(WorkbookSession session) : IRecoverySubject
    {
        public string Id { get; } = RecoveryStore.NewId();

        public string Title => "Untitled";

        public string? OriginalPath => null;

        public bool IsDirty => session.Status.IsDirty;

        public long Revision => session.Status.State;

        public object File => session;

        public SnapshotSkip? CannotSnapshotNow => null;

        /// <summary>The state of the last copy that was written. Read behind the autosave, when none is being written.</summary>
        public long? LastState { get; private set; }

        public async Task<SnapshotWrite> WriteAsync(string path, CancellationToken token)
        {
            var written = await session.WriteCopyAsync(path, token).ConfigureAwait(false);
            LastState = written.Skipped is null ? written.Revision : LastState;
            return written;
        }
    }
}
