using Avalonia.Headless.XUnit;
using Raffica.Hosting;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Model;
using Raffica.Sheets.Settings;
using Raffica.Sheets.Tests.Support;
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

        public Rig(string measure, string? second = null, int scrollSteps = 12)
        {
            string[] arguments = second is null ? [measure] : [measure, second];
            Fixture.Arguments = arguments;
            Fixture.BeforeShow = window =>
            {
                _run = new Measurement(
                    SheetsOptions.Parse(["--settings-file", Fixture.SettingsFile, .. arguments, "a.csv"]), window, _output, Exits.Add, Timeout.InfiniteTimeSpan, scrollSteps, _error);
                _run.Start();
            };
        }

        public WindowFixture Fixture { get; } = new();

        public List<int> Exits { get; } = [];

        public string[] Lines => _output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);

        public string Error => _error.ToString();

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
    [InlineData("--measure-startup", null)]
    [InlineData("--measure-second", @"^second-page ms=\d+\.\d\d$")]
    [InlineData("--measure-scroll", @"^scroll p99-ms=\d+\.\d\d max-ms=\d+\.\d\d$")]
    [InlineData("--measure-memory", @"^memory-bytes [1-9]\d+$")]
    public async Task EachSwitchPrintsItsLine(string name, string? line)
    {
        using var files = new WindowFixture();
        using var rig = new Rig(name, name == "--measure-second" ? files.NewFile("b.xlsx") : null);
        var window = rig.Fixture.Show(files.NewFile("a.csv", SampleFiles.Records(3000)));
        await rig.EndAsync();

        Assert.Equal((string.Empty, line is null ? 1 : 2), (rig.Error, rig.Lines.Length));
        Assert.Equal("first-page", rig.Lines[0]);
        if (line is not null)
        {
            Assert.Matches(line, rig.Lines[1]);
        }

        Assert.Equal([MeasurementRun.Success], rig.Exits);
        Assert.Equal(name == "--measure-second" ? 2 : 1, window.Workspace.Tabs.Count);

        // Twelve notches down and none up.
        Assert.Equal(name == "--measure-scroll" ? 12 * 60 : 0, window.Workspace.Active!.View.Cells.Position.ScrollY);
    }

    [Theory]
    [InlineData("--measure-startup")]
    [InlineData("--measure-second")]
    [InlineData("--measure-scroll")]
    [InlineData("--measure-memory")]
    public void AMeasurementNeedsASettingsFile(string name)
    {
        string[] arguments = name == "--measure-second" ? [name, "b.csv"] : [name];
        Assert.Contains("--settings-file", Refusal([.. arguments, "a.csv"]), StringComparison.Ordinal);
        Assert.Contains("one file", Refusal([.. arguments, "--settings-file", "s.json"]), StringComparison.Ordinal);
        Assert.Contains("one file", Refusal([.. arguments, "--settings-file", "s.json", "a.csv", "c.csv"]), StringComparison.Ordinal);
        Assert.Contains("cannot be combined", Refusal([.. arguments, "--settings-file", "s.json", name == "--measure-memory" ? "--measure-scroll" : "--measure-memory", "a.csv"]), StringComparison.Ordinal);

        var options = SheetsOptions.Parse([.. arguments, "--settings-file", "s.json", "a.csv"]);
        Assert.Equal((name, true, arguments.ElementAtOrDefault(1)), (options.MeasureSwitch, options.IsMeasuring, options.SecondFile));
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
        rig.Fixture.HoldBack(step => step.Sheet == 1 ? rest : null);
        var window = rig.Fixture.Show(rig.Fixture.NewFile("a.xlsx", SampleFiles.Workbook(0, 3)));
        await WaitAsync(() => window.Workspace.Active?.View.Cells.LastFrame is not null);
        await PassAsync();
        Assert.True(window.Workspace.Active!.View.Cells.FrameBuilds > 0);
        Assert.Empty(rig.Lines);

        window.Workspace.Active.ShowSheet(1);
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

        using var second = new Rig("--measure-second", path);
        second.Fixture.Show(files.NewFile("a.csv"));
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
        using var rig = new Rig("--measure-second", path);
        rig.Fixture.Show(path);
        await rig.EndAsync();
        Assert.Equal(("error: the second file could not be opened (InvalidOperationException)\n", MeasurementRun.Failed), (rig.Error, Assert.Single(rig.Exits)));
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

    // Time for a line that must not come.
    private static async Task PassAsync()
    {
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Pump();
    }
}
