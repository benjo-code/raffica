using System.Diagnostics;
using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Raffica.Core.Hosting;
using Raffica.Hosting;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Platform.MacOS;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Settings;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests;

public sealed class MeasurementTests
{
    /// <summary>The run of the next window of a fixture, begun before the window is shown, as the app does it: a file that opens at once would be drawn before.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly StringWriter _output = new() { NewLine = "\n" };
        private readonly StringWriter _error = new() { NewLine = "\n" };
        private Measurement? _run;

        public Rig(string measure, int scrollSteps = 12)
        {
            Fixture.Arguments = [measure];
            Fixture.BeforeShow = window =>
            {
                _run = new Measurement(
                    SheetsOptions.Parse(["--settings-file", Fixture.SettingsFile, measure, "a.csv"]), window, _output, Exits.Add, Timeout.InfiniteTimeSpan, scrollSteps, _error);
                _run.Start();
            };
        }

        public WindowFixture Fixture { get; } = new();

        public List<int> Exits { get; } = [];

        public string[] Lines => _output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);

        public string Error => _error.ToString();

        /// <summary>The files are opened with these from now on.</summary>
        public void Open(SessionSeams seams) => Fixture.BeforeShow += window => window.Flow.Opener = (path, isCsv, csv, token) =>
            WorkbookSession.OpenAsync(path, isCsv, csv, CultureInfo.InvariantCulture, new DateOnly(2026, 12, 25), null, null, token, WorkbookSession.RestHold, seams);

        public Task EndAsync() => WaitAsync(() => Exits.Count > 0);

        public void Dispose()
        {
            _run?.Dispose();
            Fixture.Dispose();
            _output.Dispose();
            _error.Dispose();
        }
    }

    [AvaloniaTheory]
    [InlineData("--measure-startup")]
    [InlineData("--measure-second", @"^second-page ms=\d+\.\d\d$", @"^second-cells ms=\d+\.\d\d$")]
    [InlineData("--measure-scroll", @"^grid-scroll p95-ms=\d+\.\d\d p99-ms=\d+\.\d\d max-ms=\d+\.\d\d gap-p99-ms=\d+\.\d\d gen2=\d+ gc-pause-ms=\d+\.\d\d$")]
    [InlineData("--measure-jump", @"^grid-jump end-ms=\d+\.\d\d home-ms=\d+\.\d\d max-ms=\d+\.\d\d latency-ms=\d+\.\d\d$")]
    [InlineData("--measure-edit", "^grid-edit case=first" + EditFigures, "^grid-edit case=few" + EditFigures)]
    [InlineData("--measure-edit-early", "^grid-edit case=early" + EditFigures)]
    [InlineData("--measure-work", "^grid-work case=copy" + WorkFigures, "^grid-work case=save" + WorkFigures)]
    [InlineData("--measure-memory", @"^memory-bytes [1-9]\d+$")]
    public async Task EachSwitchPrintsItsLines(string name, params string[] lines)
    {
        using var files = new WindowFixture();
        using var rig = new Rig(name);
        var window = rig.Fixture.Show(files.NewFile("a.csv", SampleFiles.Records(3000)));
        if (name == "--measure-second")
        {
            await WaitAsync(() => rig.Lines.Length == 1);
            window.OnHandover([files.NewFile("b.xlsx")]);
        }

        await rig.EndAsync();

        Assert.Equal((string.Empty, lines.Length + 1), (rig.Error, rig.Lines.Length));
        Assert.Equal("first-page", rig.Lines[0]);
        Assert.All(lines.Zip(rig.Lines.Skip(1)), l => Assert.Matches(l.First, l.Second));

        Assert.Equal([MeasurementRun.Success], rig.Exits);
        Assert.Equal(name == "--measure-second" ? 2 : 1, window.Workspace.Tabs.Count);

        // Twelve notches down and none up.
        var cells = window.Workspace.Active!.View.Cells;
        Assert.Equal(name == "--measure-scroll" ? 12 * 60 : 0, cells.Position.ScrollY);

        // Once the run is over nothing is timed any more.
        Assert.Null(cells.FrameMeasured);
    }

    [Theory]
    [InlineData("--measure-startup")]
    [InlineData("--measure-second")]
    [InlineData("--measure-scroll")]
    [InlineData("--measure-jump")]
    [InlineData("--measure-edit")]
    [InlineData("--measure-edit-early")]
    [InlineData("--measure-work")]
    [InlineData("--measure-memory")]
    public void AMeasurementNeedsASettingsFile(string name)
    {
        Assert.Contains("--settings-file", Refusal([name, "a.csv"]), StringComparison.Ordinal);
        Assert.Contains("one file", Refusal([name, "--settings-file", "s.json"]), StringComparison.Ordinal);
        Assert.Contains("one file", Refusal([name, "--settings-file", "s.json", "a.csv", "c.csv"]), StringComparison.Ordinal);
        Assert.Contains("cannot be combined", Refusal([name, "--settings-file", "s.json", name == "--measure-memory" ? "--measure-scroll" : "--measure-memory", "a.csv"]), StringComparison.Ordinal);

        var options = SheetsOptions.Parse([name, "--settings-file", "s.json", "a.csv"]);
        Assert.Equal((name, true), (options.MeasureSwitch, options.IsMeasuring));
        Assert.Equal(["a.csv"], options.Files);
        Assert.False(SheetsOptions.Parse(["a.csv"]).IsMeasuring);

        static string Refusal(string[] arguments) => Assert.Throws<ArgumentException>(() => SheetsOptions.Parse(arguments)).Message;
    }

    // Start, the empty place of a file on its way and a sheet without cells are pictures too, and none of them is the first page.
    [AvaloniaFact]
    public async Task TheFirstPageIsTheFirstPictureWithCells()
    {
        using var rig = new Rig("--measure-startup");
        using var rest = new ManualResetEventSlim();
        rig.Fixture.HoldBack(step => step.Sheet == Nth(1) ? rest : null);
        var window = rig.Fixture.Show(rig.Fixture.NewFile("a.xlsx", SampleFiles.Workbook(0, 3)));
        await WaitAsync(() => window.Workspace.Active?.View.Cells.LastFrame is not null);
        await PassAsync();
        Assert.True(window.Workspace.Active!.View.Cells.FrameBuilds > 0);
        Assert.Empty(rig.Lines);

        window.Workspace.Active.ShowSheet(Nth(1));
        await PassAsync();
        Assert.Empty(rig.Lines);

        rest.Set();
        await rig.EndAsync();
        Assert.Equal(["first-page"], rig.Lines);
    }

    public static TheoryData<string, byte[]?, string> FilesThatDoNotOpen => new()
    {
        { "gone.xlsx", null, "NotFound" },
        { "damaged.xlsx", SampleFiles.Workbook(3)[..^40], "NotAWorkbook" },
        { "other.ods", SampleFiles.OpenDocument, "OpenDocument" },
        { "locked.xlsx", SampleFiles.Encrypted(), "Encrypted" },
    };

    [AvaloniaTheory]
    [MemberData(nameof(FilesThatDoNotOpen))]
    public async Task AFileThatDoesNotOpenEndsTheRunAtOnce(string name, byte[]? content, string error)
    {
        using var files = new WindowFixture();
        var path = content is null ? Path.Combine(files.Folder, name) : files.NewFile(name, content);
        using (var first = new Rig("--measure-startup"))
        {
            var window = first.Fixture.Show(path);
            await first.EndAsync();
            Assert.Empty(first.Lines);
            Assert.Equal(($"error: the file could not be opened ({error})\n", MeasurementRun.Failed), (first.Error, Assert.Single(first.Exits)));
            Assert.Null(window.Host.ActiveDialog);
        }

        using var second = new Rig("--measure-second");
        var running = second.Fixture.Show(files.NewFile("a.csv"));
        await WaitAsync(() => second.Lines.Length == 1);
        running.OnHandover([path]);
        await second.EndAsync();
        await PassAsync();
        Assert.Equal(["first-page"], second.Lines);
        Assert.Equal(($"error: the file could not be opened ({error})\n", MeasurementRun.Failed), (second.Error, Assert.Single(second.Exits)));
    }

    // It is shown again and draws no first picture.
    [AvaloniaFact]
    public async Task TheSameFileIsNoSecondFile()
    {
        using var files = new WindowFixture();
        var path = files.NewFile("a.csv");
        using var rig = new Rig("--measure-second");
        var window = rig.Fixture.Show(path);
        await WaitAsync(() => rig.Lines.Length == 1);
        window.OnHandover([path]);
        await rig.EndAsync();
        Assert.Equal(("error: the second file is open already\n", MeasurementRun.Failed), (rig.Error, Assert.Single(rig.Exits)));
    }

    // Whoever clicks into a window that is measured spoils the figures, but no other run waits for a file that is not open yet.
    [AvaloniaFact]
    public async Task OnlyASecondFileRunMindsAnOpenFileThatIsChosen()
    {
        using var files = new WindowFixture();
        var path = files.NewFile("a.csv");
        using var rig = new Rig("--measure-memory");
        var window = rig.Fixture.Show(path);
        await WaitAsync(() => rig.Lines.Length == 1);
        var chosen = 0;
        window.Workspace.Selected += () => chosen++;
        window.OnHandover([path]);
        await WaitAsync(() => chosen > 0);
        await rig.EndAsync();
        Assert.Equal((string.Empty, 2, MeasurementRun.Success), (rig.Error, rig.Lines.Length, Assert.Single(rig.Exits)));
    }

    // The second figure is that of the first one without the two animation frames behind the painting.
    [AvaloniaFact]
    public async Task TheTimeToTheSecondCellsHoldsTheirPainting()
    {
        using var files = new WindowFixture();
        using var rig = new Rig("--measure-second");
        var window = rig.Fixture.Show(files.NewFile("a.csv"));
        await WaitAsync(() => rig.Lines.Length == 1);
        window.Workspace.ActiveChanged += () => PaintSlowly(window.Workspace.Active!.View.Cells);
        window.OnHandover([files.NewFile("b.xlsx")]);
        await rig.EndAsync();

        Assert.Equal(["first-page", "second-page", "second-cells"], rig.Lines.Select(l => l.Split(' ')[0]));
        Assert.InRange(Figure(rig.Lines[2], "ms"), SlowMs, Figure(rig.Lines[1], "ms"));
    }

    // The second launch finds the run by its lock, and two that share it would hand their files to each other.
    [Fact]
    public void ASecondFileRunNeedsTheLockOfItsSettings()
    {
        using var files = new WindowFixture();
        using var holder = SingleInstance.TryBecomePrimary(AppFiles.Sheets.InstanceName(files.SettingsFile));
        Assert.NotNull(holder);
        using var error = new StringWriter { NewLine = "\n" };
        var before = Console.Error;
        Console.SetError(error);
        try
        {
            Assert.Equal(MeasurementRun.Failed, Program.Main(["--measure-second", "--settings-file", files.SettingsFile, "a.csv"]));
        }
        finally
        {
            Console.SetError(before);
        }

        Assert.Equal("error: another instance uses the settings file of this run\n", error.ToString());
    }

    [AvaloniaFact]
    public async Task ARestThatCannotBeReadEndsTheRun()
    {
        using var rig = new Rig("--measure-memory");
        rig.Fixture.Show(rig.Fixture.NewFile("a.xlsx", SampleFiles.BrokenBehind(300)));
        await rig.EndAsync();
        Assert.StartsWith("error: the file could not be opened (", rig.Error, StringComparison.Ordinal);
        Assert.Equal(MeasurementRun.Failed, Assert.Single(rig.Exits));
        Assert.DoesNotContain(rig.Lines, l => l.StartsWith("memory", StringComparison.Ordinal));
    }

    // It would wait for the end of the file until its watchdog.
    [AvaloniaTheory]
    [InlineData("--measure-jump")]
    [InlineData("--measure-edit")]
    [InlineData("--measure-memory")]
    public async Task ARunOnAFileThatCannotBeReadToItsEndFails(string name)
    {
        using var rig = new Rig(name);
        var path = rig.Fixture.NewFile("a.csv", SampleFiles.Records(3000));
        rig.Fixture.HoldBack(step => step.StopRow > ReadSteps.First ? throw new IOException($"{path} is gone") : null);
        rig.Fixture.Show(path);
        await rig.EndAsync();
        await PassAsync();
        Assert.Equal(("error: the file could not be opened (Other)\n", MeasurementRun.Failed), (rig.Error, Assert.Single(rig.Exits)));
        Assert.DoesNotContain(rig.Lines, l => l != "first-page");
    }

    [AvaloniaFact]
    public Task TheMemoryRunWaitsForTheWholeFile() => WaitsForTheWholeFileAsync("--measure-memory");

    [AvaloniaFact]
    public Task TheEditRunWaitsForTheWholeFile() => WaitsForTheWholeFileAsync("--measure-edit", lines: 3);

    [AvaloniaFact]
    public Task TheJumpRunWaitsForTheWholeFile() => WaitsForTheWholeFileAsync("--measure-jump");

    private static async Task WaitsForTheWholeFileAsync(string name, int lines = 2)
    {
        using var files = new WindowFixture();
        using var rig = new Rig(name);
        using var rest = new ManualResetEventSlim();

        // The sheet that is shown is there to its end; the one behind it is not.
        rig.Fixture.HoldBack(step => step.Sheet == Nth(1) && step.StopRow > ReadSteps.First ? rest : null);
        var window = rig.Fixture.Show(files.NewFile("a.xlsx", SampleFiles.Workbook(500, 3000)));
        await WaitAsync(() => window.Workspace.Active?.Session.Scene(Nth(1)) is not null && rig.Lines.Length == 1);

        // Longer than the time a memory run gives the app to settle.
        await Task.Delay(2500, TestContext.Current.CancellationToken);
        Pump();
        Assert.Equal(["first-page"], rig.Lines);
        Assert.Empty(rig.Exits);

        rest.Set();
        await rig.EndAsync();
        Assert.Equal((string.Empty, lines, MeasurementRun.Success), (rig.Error, rig.Lines.Length, Assert.Single(rig.Exits)));
        Assert.True(window.Workspace.Active!.Session.HasReadAll);
    }

    // A file that was saved at its last cell has somewhere to jump to all the same.
    [AvaloniaFact]
    public async Task AJumpRunBeginsAtTheFirstCell()
    {
        using var rig = new Rig("--measure-jump");
        var sheet = new XlsxBuilder().Sheet(
            "<row r=\"1\"><c r=\"A1\"><v>1</v></c></row><row r=\"400\"><c r=\"B400\"><v>2</v></c></row>",
            before: "<sheetViews><sheetView workbookViewId=\"0\"><selection activeCell=\"B400\" sqref=\"B400\"/></sheetView></sheetViews>");
        var moves = new List<CellRef>();

        // From the moment the tab is there: the run can have begun by the time the test looks again.
        rig.Fixture.BeforeShow += window => window.Workspace.ActiveChanged += () =>
        {
            var cells = window.Workspace.Active!.View.Cells;
            cells.SelectionChanged += () => moves.Add(cells.Position.Selection.Active);
        };
        rig.Fixture.Show(rig.Fixture.NewFile("a.xlsx", sheet.Build()));
        await rig.EndAsync();
        Assert.Equal((string.Empty, 2), (rig.Error, rig.Lines.Length));

        // To the start, and then twenty times to the end and back.
        Assert.Equal([default, .. Enumerable.Repeat<CellRef[]>([new CellRef(399, 1), default], 20).SelectMany(m => m)], moves);
    }

    // A cell that a formula reads is typed over and restored, with the real keys, and the file is as it was read.
    [AvaloniaFact]
    public async Task TheEditRunUndoesWhatItTyped()
    {
        using var rig = new Rig("--measure-edit");
        var states = new List<long>();
        var seen = new HashSet<(double, double)>();
        rig.Fixture.BeforeShow += window => window.Workspace.ActiveChanged += () =>
        {
            var tab = window.Workspace.Active!;
            tab.Changed += () =>
            {
                var state = tab.Session.Status.State;
                if (states.Count == 0 || states[^1] != state)
                {
                    states.Add(state);
                }

                if (tab.Session.Scene(Nth(0)) is { Sheet: { IsComplete: true, Cells: var cells } })
                {
                    seen.Add((cells.Get(1, 1).Number, cells.Get(0, 1).Number));
                }
            };
        };
        var window = rig.Fixture.Show(rig.Fixture.NewFile("a.xlsx", Doubled().Build()));
        await rig.EndAsync();
        Assert.Equal((string.Empty, 3, MeasurementRun.Success), (rig.Error, rig.Lines.Length, Assert.Single(rig.Exits)));

        // The first one and twenty more, each of them made and taken back.
        Assert.Equal(21, states.Count(state => state != 0));
        Assert.Equal([(7, 14), (8, 16)], seen.Order());
        var tab = window.Workspace.Active!;
        Assert.Equal((0L, false, true, false), (tab.Session.Status.State, tab.Session.Status.CanUndo, tab.Session.Status.CanRedo, tab.IsDirty));
        Assert.Equal(default, tab.EntriesIfMade!.Edit);
    }

    // The part of the worker is what it says itself, and the time the user waits holds all the others.
    [AvaloniaFact]
    public async Task ThePartsOfAnEditAreItsCost()
    {
        using var rig = new Rig("--measure-edit");
        rig.Fixture.Show(rig.Fixture.NewFile("a.csv", SampleFiles.Records(3000)));
        await rig.EndAsync();
        var first = rig.Lines[1];
        Assert.All(["key-ms", "worker-ms", "build-ms", "paint-ms"], part => Assert.True(Figure(first, part) > 0, first));
        AssertIsSum(first);
    }

    // An edit is shown before all of its formulas are calculated, and the work behind that belongs to it.
    [AvaloniaFact]
    public async Task WhatTheWorkerDoesBehindTheEditIsPartOfItsCost()
    {
        const int SlowMs = 20;
        using var rig = new Rig("--measure-edit");
        rig.Open(new SessionSeams { AfterPublish = _ => Thread.Sleep(SlowMs) });
        rig.Fixture.Show(rig.Fixture.NewFile("a.xlsx", Doubled().Build()));
        await rig.EndAsync();
        Assert.Equal((string.Empty, 3), (rig.Error, rig.Lines.Length));
        Assert.All(rig.Lines[1..], line =>
        {
            Assert.InRange(Figure(line, "rest-ms"), 0.9 * SlowMs, 100_000);
            Assert.InRange(Figure(line, "ms"), Figure(line, "rest-ms"), 100_000);
        });
        AssertIsSum(rig.Lines[1]);
    }

    // They turn on again behind the key and its frame, and the user waits for them too.
    [AvaloniaFact]
    public async Task TheButtonsThatAnEditTurnsOnArePartOfItsCost()
    {
        const int ButtonsMs = 20;
        using var rig = new Rig("--measure-edit");
        rig.Fixture.BeforeShow += window => ((ISheetsMenuWindow)window).StatesChanged += () => Thread.Sleep(ButtonsMs);
        rig.Fixture.Show(rig.Fixture.NewFile("a.xlsx", Doubled().Build()));
        await rig.EndAsync();
        Assert.Equal((string.Empty, 3), (rig.Error, rig.Lines.Length));
        Assert.All(rig.Lines[1..], line =>
        {
            Assert.InRange(Figure(line, "buttons-ms"), 0.9 * ButtonsMs, 100_000);
            Assert.InRange(Figure(line, "ms"), Figure(line, "buttons-ms"), 100_000);
        });
        AssertIsSum(rig.Lines[1]);
    }

    // Of a line of one entry: those of several have medians. Each of the six is rounded, and so is the whole.
    private static void AssertIsSum(string line)
    {
        string[] parts = ["key-ms", "worker-ms", "rest-ms", "build-ms", "paint-ms", "buttons-ms"];
        Assert.Equal(parts.Sum(part => Figure(line, part)), Figure(line, "ms"), 0.036);
    }

    // The worker gets ready while a user types, which takes longer than the few frames of the run.
    [AvaloniaFact]
    public async Task TheEditRunPressesEnterOnceTheWorkerIsReady()
    {
        using var rig = new Rig("--measure-edit");
        var ready = new List<bool>();
        rig.Fixture.BeforeShow += window => window.AddHandler(
            InputElement.KeyDownEvent, (_, _) => ready.Add(window.Workspace.Active!.Session is { IsIdle: true, HasIndexedTexts: true }), RoutingStrategies.Tunnel, true);
        rig.Fixture.Show(rig.Fixture.NewFile("a.csv", SampleFiles.Records(100_000)));
        await rig.EndAsync();
        Assert.Equal(string.Empty, rig.Error);
        Assert.Equal(Enumerable.Repeat(true, 21), ready);
    }

    // Formulas that are not calculated cost nothing, so the figure would say nothing.
    [AvaloniaTheory]
    [InlineData("--measure-edit")]
    [InlineData("--measure-edit-early")]
    public async Task AWorkbookThatIsCalculatedByHandHasNoFigure(string name)
    {
        using var rig = new Rig(name);
        rig.Fixture.Show(rig.Fixture.NewFile("a.xlsx", Doubled().Workbook(after: "<calcPr calcMode=\"manual\"/>").Build()));
        await rig.EndAsync();
        Assert.Equal(["first-page"], rig.Lines);
        Assert.Equal(("error: the formulas were not calculated\n", MeasurementRun.Failed), (rig.Error, Assert.Single(rig.Exits)));
    }

    [AvaloniaFact]
    public async Task ACalculationWithAFaultHasNoFigure()
    {
        using var rig = new Rig("--measure-edit");
        rig.Open(new SessionSeams { Now = () => throw new InvalidOperationException("n1") });
        rig.Fixture.Show(rig.Fixture.NewFile("a.xlsx", Doubled("B2*2+0*NOW()").Build()));
        await rig.EndAsync();
        Assert.Equal(["first-page"], rig.Lines);
        Assert.Equal(("error: the calculation has a fault\n", MeasurementRun.Failed), (rig.Error, Assert.Single(rig.Exits)));
    }

    // The workbook of the 50,000 rules in small: what is typed and the new row are there at the end.
    [AvaloniaFact]
    public async Task TheWorkRunOnTheRulesTypesAndInserts()
    {
        using var rig = new Rig("--measure-work");
        var window = rig.Fixture.Show(rig.Fixture.NewFile("a.xlsx", Rules().Build()));
        await rig.EndAsync();
        Assert.Equal((string.Empty, 3, MeasurementRun.Success), (rig.Error, rig.Lines.Length, Assert.Single(rig.Exits)));
        Assert.Matches("^grid-work case=many" + WorkFigures, rig.Lines[1]);
        Assert.Matches("^grid-work case=insert" + WorkFigures, rig.Lines[2]);
        Assert.All(rig.Lines[1..], line => Assert.InRange(Figure(line, "gap-median-ms"), 0.01, Figure(line, "gap-ms")));
        Assert.All(rig.Lines[1..], line => Assert.InRange(Figure(line, "shown-ms"), 0.01, Figure(line, "ms")));

        var session = window.Workspace.Active!.Session;
        Assert.Equal("none", session.Scene(Nth(1))!.Sheet.Cells.Get(1, 4).Text);
        var rules = session.Scene(Nth(0))!.Sheet.Cells;
        Assert.Equal((CellKind.Empty, "none"), (rules.KindOf(0, 0), rules.Get(1, 0).Text));
    }

    // Neither of the two files is one that was there, and what was typed is in both.
    [AvaloniaFact]
    public async Task TheWorkRunWritesBesideTheSettings()
    {
        using var files = new WindowFixture();
        using var rig = new Rig("--measure-work");
        var path = files.NewFile("a.xlsx", Doubled().Build());
        var before = File.ReadAllBytes(path);
        string[] own = [rig.Fixture.NewFile("copy.xlsx", [1]), rig.Fixture.NewFile("saved.xlsx", [2])];
        rig.Fixture.Show(path);
        await rig.EndAsync();
        Assert.Equal((string.Empty, 3), (rig.Error, rig.Lines.Length));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal([1, 2], own.Select(file => (int)Assert.Single(File.ReadAllBytes(file))));
        Assert.All(["copy", "saved"], name =>
        {
            using var written = XlsxFile.Open(File.ReadAllBytes(Assert.Single(Directory.GetFiles(rig.Fixture.Folder, $"{name}-*.xlsx"))));
            written.ReadAll();
            Assert.Equal((1234.0, 2468.0), (written.Workbook.Sheets[0].Cells.Get(1, 1).Number, written.Workbook.Sheets[0].Cells.Get(0, 1).Number));
        });
    }

    // A key that waits for the UI thread is as late as the user sees it, and not as late as it is handled.
    [AvaloniaFact]
    public async Task AKeyThatHasToWaitIsLate()
    {
        const int HeldMs = 400;
        using var rig = new Rig("--measure-work");
        var isHeld = false;
        rig.Fixture.BeforeShow += window => window.Workspace.ActiveChanged += () =>
        {
            var tab = window.Workspace.Active!;
            tab.Changed += () =>
            {
                if (tab.IsSaving && !isHeld)
                {
                    // In the turn in which the keys of the save begin, so the first one is sent meanwhile and handled behind it.
                    isHeld = true;
                    Thread.Sleep(HeldMs);
                }
            };
        };
        rig.Fixture.Show(rig.Fixture.NewFile("a.xlsx", Doubled().Build()));
        await rig.EndAsync();
        Assert.Equal((string.Empty, 3), (rig.Error, rig.Lines.Length));
        Assert.InRange(Figure(rig.Lines[2], "gap-ms"), HeldMs / 2, 100_000);
    }

    private static XlsxBuilder Rules() => new XlsxBuilder()
        .Sheet("<row r=\"1\"><c r=\"A1\" t=\"str\"><f>Lookup!E2</f><v>any</v></c></row>", name: "Rules")
        .Sheet("<row r=\"2\"><c r=\"E2\" t=\"inlineStr\"><is><t>any</t></is></c></row>", name: "Lookup");

    // B2 is the number that is typed over, B1 reads it.
    private static XlsxBuilder Doubled(string formula = "B2*2") => new XlsxBuilder().Sheet(
        $"<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>x</t></is></c><c r=\"B1\"><f>{formula}</f><v>14</v></c></row><row r=\"2\"><c r=\"B2\"><v>7</v></c></row>");

    // What is typed before the file was read to its end waits for the rest of its sheet.
    [AvaloniaFact]
    public async Task AnEarlyEditIsMadeWhileTheFileIsRead()
    {
        using var files = new WindowFixture();
        using var rig = new Rig("--measure-edit-early");
        using var rest = new ManualResetEventSlim();
        rig.Fixture.HoldBack(rest);
        var window = rig.Fixture.Show(files.NewFile("a.csv", SampleFiles.Records(3000)));
        await WaitAsync(() => window.Workspace.Active?.EntriesIfMade is { Pending.IsEmpty: false });
        Assert.False(window.Workspace.Active!.Session.HasReadAll);
        await PassAsync();
        Assert.Equal(["first-page"], rig.Lines);
        rest.Set();
        await rig.EndAsync();
        Assert.Equal((string.Empty, 2), (rig.Error, rig.Lines.Length));
        Assert.InRange(Figure(rig.Lines[1], "gap-ms"), 300, 100_000);
        Assert.False(window.Workspace.Active!.IsDirty);
    }

    [AvaloniaTheory]
    [InlineData("--measure-edit")]
    [InlineData("--measure-edit-early")]
    [InlineData("--measure-work")]
    public async Task ASheetWithoutANumberHasNoEdit(string name)
    {
        using var rig = new Rig(name);
        rig.Fixture.Show(rig.Fixture.NewFile("a.xlsx", new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><f>1+1</f><v>2</v></c></row>").Build()));
        await rig.EndAsync();
        Assert.Equal(["first-page"], rig.Lines);
        Assert.Equal(("error: the sheet has no number to change\n", MeasurementRun.Failed), (rig.Error, Assert.Single(rig.Exits)));
    }

    [AvaloniaFact]
    public async Task ASheetOfOneCellHasNoJump()
    {
        using var rig = new Rig("--measure-jump");
        rig.Fixture.Show(rig.Fixture.NewFile("a.xlsx", SampleFiles.Workbook(1)));
        await rig.EndAsync();
        Assert.Equal(["first-page"], rig.Lines);
        Assert.Equal(("error: the sheet has no other cell to jump to\n", MeasurementRun.Failed), (rig.Error, Assert.Single(rig.Exits)));
    }

    // The empty paper that stands for a frame costs next to nothing.
    [AvaloniaTheory]
    [InlineData("--measure-scroll")]
    [InlineData("--measure-jump")]
    [InlineData("--measure-edit")]
    [InlineData("--measure-work")]
    public async Task FramesThatCannotBePaintedGiveNoFigure(string name)
    {
        using var rig = new Rig(name);
        rig.Fixture.BeforeShow += window => window.FirstCellsDrawn +=
            () => window.Workspace.Active!.View.Cells.PaintGuard.Painter = (_, _, _) => throw new InvalidOperationException("n1");
        rig.Fixture.Show(rig.Fixture.NewFile("a.csv", SampleFiles.Records(3000)));
        await rig.EndAsync();
        Assert.DoesNotContain(rig.Lines, l => l != "first-page");
        Assert.Equal(("error: a frame could not be painted\n", MeasurementRun.Failed), (rig.Error, Assert.Single(rig.Exits)));
    }

    // What the limits judge is the call, the build and the painting together.
    [AvaloniaTheory]
    [InlineData("--measure-scroll", "p95-ms")]
    [InlineData("--measure-jump", "end-ms", "home-ms")]
    [InlineData("--measure-edit", "ms", "paint-ms")]
    public async Task ThePaintingIsPartOfTheCostOfAStep(string name, params string[] figures)
    {
        using var rig = new Rig(name);
        rig.Fixture.BeforeShow += window => window.FirstCellsDrawn += () => PaintSlowly(window.Workspace.Active!.View.Cells);
        rig.Fixture.Show(rig.Fixture.NewFile("a.csv", SampleFiles.Records(3000)));
        await rig.EndAsync();
        Assert.Equal((string.Empty, name == "--measure-edit" ? 3 : 2), (rig.Error, rig.Lines.Length));
        Assert.All(rig.Lines.Skip(1), line => Assert.All(figures, figure => Assert.InRange(Figure(line, figure), SlowMs, 100 * SlowMs)));
    }

    // The word of a frame that was drawn before a step can come after it.
    [AvaloniaFact]
    public async Task AFrameFromBeforeAStepIsNotItsCost()
    {
        const double Old = 1_000_000;
        using var rig = new Rig("--measure-jump");
        var sent = 0;
        rig.Fixture.BeforeShow += window => window.Workspace.ActiveChanged += () =>
        {
            // The jump tells of its selection while it is made, so this frame is the last one from before it, and its word comes before that of any later one.
            var cells = window.Workspace.Active!.View.Cells;
            cells.SelectionChanged += () =>
            {
                var number = cells.MeasuredFrames;
                Dispatcher.UIThread.Post(
                    () =>
                    {
                        if (cells.FrameMeasured is { } measured)
                        {
                            sent++;
                            measured(new FrameCost(Old, Old) { Number = number, PaintedAt = Stopwatch.GetTimestamp() });
                        }
                    },
                    DispatcherPriority.Send);
            };
        };
        rig.Fixture.Show(rig.Fixture.NewFile("a.csv", SampleFiles.Records(3000)));
        await rig.EndAsync();
        Assert.Equal((string.Empty, 2), (rig.Error, rig.Lines.Length));
        Assert.True(sent >= 40, $"{sent}");
        Assert.InRange(Figure(rig.Lines[1], "max-ms"), 0, Old / 2);
    }

    [Theory]
    [InlineData("--measure-startup", 30)]
    [InlineData("--measure-second", 150)]
    [InlineData("--measure-scroll", 150)]
    [InlineData("--measure-jump", 150)]
    [InlineData("--measure-edit", 150)]
    [InlineData("--measure-edit-early", 150)]
    [InlineData("--measure-work", 150)]
    [InlineData("--measure-memory", 150)]
    public void ARunThatWaitsForALargeFileHasMoreTime(string name, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), Measurement.TimeoutOf(SheetsOptions.Parse([name, "--settings-file", "s.json", "a.csv"])));

    [Fact]
    public void TheFiguresAreNearestRanksAndMedians()
    {
        Assert.Equal("grid-work case=save ms=12.50 shown-ms=12.25 gap-ms=9.00 gap-median-ms=3.50", Measurement.GridWorkLine("save", 12.5, 12.25, [3, 9, 1, 4]));
        double[] costs = [.. Enumerable.Range(1, 200).Select(i => i / 8.0).Reverse()];
        Assert.Equal(
            "grid-scroll p95-ms=23.75 p99-ms=24.75 max-ms=25.00 gap-p99-ms=17.50 gen2=2 gc-pause-ms=3.25",
            Measurement.GridScrollLine(costs, [16.5, 17.5, 16.25], 2, TimeSpan.FromMilliseconds(3.25)));
        Assert.Equal(
            "grid-jump end-ms=4.00 home-ms=2.50 max-ms=9.00 latency-ms=6.00",
            Measurement.GridJumpLine([3, 9, 4], [1, 2, 3, 8], [5, 6, 7]));
    }

    // The empty rows behind the last cell scroll too, and cost nothing.
    [AvaloniaFact]
    public async Task ASheetTooShortToScrollGivesNoFigure()
    {
        using var rig = new Rig("--measure-scroll", scrollSteps: 100);
        var window = rig.Fixture.Show(rig.Fixture.NewFile("a.csv", SampleFiles.Records(250)));
        await rig.EndAsync();
        Assert.Equal(["first-page"], rig.Lines);
        Assert.Equal(("error: the sheet has too few rows to scroll through\n", MeasurementRun.Failed), (rig.Error, Assert.Single(rig.Exits)));
        Assert.Equal(0, window.Workspace.Active!.View.Cells.Position.ScrollY);
    }

    // The rows of the first step are too few, and the rest is on its way.
    [AvaloniaFact]
    public async Task TheScrollWaitsForItsRows()
    {
        using var files = new WindowFixture();
        using var rig = new Rig("--measure-scroll", scrollSteps: 100);
        using var rest = new ManualResetEventSlim();
        rig.Fixture.HoldBack(rest);
        rig.Fixture.Show(files.NewFile("a.csv", SampleFiles.Records(3000)));
        await WaitAsync(() => rig.Lines.Length == 1);
        await PassAsync();
        Assert.Empty(rig.Exits);

        rest.Set();
        await rig.EndAsync();
        Assert.Equal((string.Empty, 2), (rig.Error, rig.Lines.Length));
    }

    [AvaloniaFact]
    public async Task AMeasurementLeavesTheSettingsAndTheUserAlone()
    {
        using var rig = new Rig("--measure-startup");
        var fixture = rig.Fixture;
        var store = new SheetsSettingsStore(fixture.SettingsFile);
        Assert.True(store.TrySave(store.Shell with { WindowPlacement = new WindowPlacement(100, 80, 1100, 700, false) }));
        Assert.True(store.TrySave(new SheetsSettings(ShowNavigator: true)));
        fixture.SeedRecent(fixture.NewFile("old.xlsx"));
        var before = Settings();

        // A sheet from right to left has a note, which is read out when it appears.
        var rightToLeft = new XlsxBuilder().Sheet(
            "<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>",
            before: "<sheetViews><sheetView rightToLeft=\"1\" workbookViewId=\"0\"/></sheetViews>");
        var window = fixture.Show(fixture.NewFile("a.xlsx", rightToLeft.Build()));
        await rig.EndAsync();
        Layout(window);
        Assert.Equal((1280, 860), (window.Width, window.Height));
        Assert.Equal((false, null), (window.NavigatorHost.IsOpen, window.Navigator));
        Assert.Null(window.Start.Recent);

        // Whatever would be said is not.
        var page = window.Workspace.Active!.View;
        page.Cells.GoTo(new CellRange(new CellRef(1, 0), new CellRef(1, 0)));
        var notes = Assert.IsType<NotesBar>(page.Notes);
        Assert.True(notes.IsVisible);
        Assert.Equal((0, 0), (page.Cells.Announcer.Count, notes.Announcer.Count));

        window.Width = 1000;
        window.Close();
        Pump();
        Assert.Equal(before, Settings());

        List<(string, string)> Settings() =>
            [.. Directory.EnumerateFiles(fixture.Folder, "*.json").Order(StringComparer.Ordinal).Select(f => (Path.GetFileName(f), File.ReadAllText(f)))];
    }

    private const string EditFigures = @" ms=\d+\.\d\d key-ms=\d+\.\d\d worker-ms=\d+\.\d\d rest-ms=\d+\.\d\d build-ms=\d+\.\d\d paint-ms=\d+\.\d\d buttons-ms=\d+\.\d\d gap-ms=\d+\.\d\d$";

    private const string WorkFigures = @" ms=\d+\.\d\d shown-ms=\d+\.\d\d gap-ms=\d+\.\d\d gap-median-ms=\d+\.\d\d$";

    // The painter of the app, and some time.
    private const int SlowMs = 25;

    private static void PaintSlowly(GridView cells)
    {
        var painter = cells.PaintGuard.Painter;
        cells.PaintGuard.Painter = (canvas, frame, scale) =>
        {
            Thread.Sleep(SlowMs + 5);
            painter(canvas, frame, scale);
        };
    }

    /// <summary>A figure of a line of <c>key=value</c> pairs.</summary>
    private static double Figure(string line, string key) =>
        double.Parse(line.Split(' ').Single(w => w.StartsWith(key + "=", StringComparison.Ordinal))[(key.Length + 1)..], CultureInfo.InvariantCulture);

    // Time for a line that must not come.
    private static async Task PassAsync()
    {
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Pump();
    }
}
