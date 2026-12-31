using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Bars;

/// <summary>The bar above a text file: what it says, and what a choice in it, in the ribbon or in the command search does.</summary>
public sealed class FixBarTests
{
    private const string Prices = "id;name;price\n1;pen;1,75\n2;cup;2,25\n3;ink;none\n";

    private static readonly string[] s_choices = [SheetsCommandIds.CsvSeparator, SheetsCommandIds.CsvDecimalMark, SheetsCommandIds.CsvColumnType];

    private static async Task<(SheetsWindow Window, SheetsTab Tab, FixBar Bar)> OpenAsync(WindowFixture fixture, byte[] content, bool isRead = true)
    {
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv", content));
        var tab = window.Workspace.Active!;
        await WaitAsync(() => !isRead || tab.Session.Csv!.IsComplete);
        var bar = await DrawnAsync(window);
        await WaitAsync(() => tab.View.Cells.IsFocused || window.Host.IsOpen);
        return (window, tab, bar);
    }

    /// <summary>The bar of the file that is shown, once its cells were drawn.</summary>
    private static async Task<FixBar> DrawnAsync(SheetsWindow window)
    {
        var bar = (FixBar)window.Workspace.Active!.View.FixBar!;
        Layout(window);
        window.CaptureRenderedFrame()?.Dispose();
        await WaitAsync(() => bar.Separators is not null);
        Layout(window);
        return bar;
    }

    private static Task<(SheetsWindow Window, SheetsTab Tab, FixBar Bar)> OpenAsync(WindowFixture fixture, string content) => OpenAsync(fixture, Encoding.UTF8.GetBytes(content));

    private static void GoTo(SheetsTab tab, string cell)
    {
        tab.View.Cells.GoTo(SheetKit.Range($"{cell}:{cell}"));
        Pump();
    }

    private static string? Shown(SelectBox? box) => box!.SelectedItem is ComboBoxItem item ? (string?)item.Content : null;

    private static void Choose(SelectBox? box, string label)
    {
        box!.SelectedIndex = box.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => (string?)i.Content == label);
        Pump();
    }

    private static CommandDefinition CommandOf(SheetsWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    private static string? Texts(SheetsTab tab, int row, int column) => tab.View.Cells.Scene!.Sheet.Cells.Get(row, column).Text;

    // ---- what it says and shows ----

    [AvaloniaFact]
    public async Task TheBarShowsWhatTheFileIs()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        Assert.Equal("UTF-8, separated by semicolons, decimal comma. 1 of 3 columns has a type, 2 are text.", bar.Sentence);
        Assert.Equal(("Semicolon", "Comma", "Number"), (Shown(bar.Separators), Shown(bar.DecimalMarks), Shown(bar.Types)));
        Assert.True(bar.IsVisible);

        // The cells have the keyboard and keep it.
        Assert.True(tab.View.Cells.IsFocused);
        Assert.False(tab.Session.Csv!.Options.Separator.HasValue);
        Assert.Null(window.Status.Message);
    }

    [AvaloniaFact]
    public async Task RowsBehindTheLastOneOfASheetAreCounted()
    {
        using var fixture = new WindowFixture();
        fixture.BeforeShow = window =>
        {
            var opener = window.Flow.Opener;
            window.Flow.Opener = (path, isCsv, csv, token) => opener(path, isCsv, (csv ?? new CsvOptions()) with { MaxRows = 50 }, token);
        };
        var (_, _, bar) = await OpenAsync(fixture, SampleFiles.Records(61));
        Assert.EndsWith(" 1 is text. 12 rows were not loaded: a sheet holds 50.", bar.Sentence, StringComparison.Ordinal);
    }

    // The place of the cells must not change while the text does.
    [AvaloniaFact]
    public async Task TheCellsStayWhereTheyAreWhileTheFileIsRead()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(rest);

        // Nothing but its room is there before the first rows are drawn.
        (bool IsEmpty, Rect Place)? before = null;
        fixture.BeforeShow += shown => shown.Workspace.ActiveChanged += () =>
        {
            shown.UpdateLayout();
            before = (((FixBar)shown.Workspace.Active!.View.FixBar!).Separators is null, PlaceOfCells(shown));
        };
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv", SampleFiles.Records(1_000)));
        var bar = await DrawnAsync(window);
        Assert.Equal((true, PlaceOfCells(window)), before);
        Assert.Equal(44, bar.Bounds.Height);
        Assert.Equal("UTF-8, separated by semicolons, decimal comma. Still reading.", bar.Sentence);

        rest.Set();
        await WaitAsync(() => bar.Sentence.EndsWith(" 1 of 2 columns has a type, 1 is text.", StringComparison.Ordinal));
        Layout(window);
        Assert.Equal(before!.Value.Place, PlaceOfCells(window));

        static Rect PlaceOfCells(SheetsWindow window)
        {
            var cells = window.Workspace.Active!.View.Cells;
            return new Rect(cells.TranslatePoint(default, window)!.Value, cells.Bounds.Size);
        }
    }

    [AvaloniaFact]
    public async Task AReadThatBreaksIsSaidInPlaceOfStillReading()
    {
        using var fixture = new WindowFixture();
        byte[] content = [.. SampleFiles.Records(3_000), .. Encoding.UTF8.GetBytes("1;" + new string('x', 40_000) + "\n")];
        var (window, tab, bar) = await OpenAsync(fixture, content, isRead: false);
        await WaitAsync(() => window.Host.IsOpen);
        Assert.Equal("UTF-8, separated by semicolons, decimal comma. The file could not be read to the end.", bar.Sentence);
        Assert.False(bar.Types!.IsEnabled);
        Assert.Equal("The file could not be read to the end, so its columns keep their types.", AutomationProperties.GetHelpText(bar.Types));
        Assert.True(bar.Separators!.IsEnabled);
        Assert.Null(tab.View.Notes);
    }

    [AvaloniaTheory]
    [InlineData("en", 1280)]
    [InlineData("de", 1280)]
    [InlineData("en", 800)]
    [InlineData("de", 800)]
    public async Task EveryPartHasItsRoom(string language, int width)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        window.Width = width;
        tab.View.Cells.GoTo(SheetKit.Range("XFD1:XFD1"));
        Layout(window);

        Control[] parts = [.. bar.GetVisualDescendants().OfType<Control>().Where(c => c is SelectBox or TextBlock { IsHitTestVisible: true } or Button)];
        Assert.True(parts.Length >= 8);
        foreach (var part in parts)
        {
            var place = new Rect(part.TranslatePoint(default, bar)!.Value, part.Bounds.Size);
            Assert.True(new Rect(bar.Bounds.Size).Contains(place), $"{part.GetType().Name} at {place} in {bar.Bounds.Size}");
        }

        Control[] row = [.. parts.Where(p => p is SelectBox).Append(bar.CloseButton!)];
        Assert.All(row, a => Assert.All(row.Where(b => b != a), b => Assert.False(PlaceOf(a).Intersects(PlaceOf(b)))));

        // The widest choice is not cut.
        foreach (var box in new[] { bar.Separators!, bar.DecimalMarks!, bar.Types! })
        {
            box.IsDropDownOpen = true;
            Pump();
            var widest = box.Items.Cast<ComboBoxItem>().Max(i =>
            {
                var text = new TextBlock { Text = (string)i.Content!, FontSize = box.FontSize, FontFamily = box.FontFamily };
                text.Measure(Size.Infinity);
                return text.DesiredSize.Width;
            });
            box.IsDropDownOpen = false;
            Pump();
            Assert.True(widest + 34 <= box.Bounds.Width, $"{widest} in {box.Bounds.Width}");
        }

        Rect PlaceOf(Control c) => new(c.TranslatePoint(default, bar)!.Value, c.Bounds.Size);
    }

    /// <summary>The longest there is: numbers of the most digits, the longest words and every warning that can stand together.</summary>
    private static CsvDetails Longest(CsvDetails csv, bool isWindows1252, bool hasWarnings) => csv with
    {
        Format = csv.Format with { Separator = '|', Kind = isWindows1252 ? CsvEncodingKind.Windows1252 : CsvEncodingKind.Utf8 },
        Columns =
        [
            .. Enumerable.Repeat(new CsvColumn(ColumnType.Number, DateStyle.None), 8_888),
            .. Enumerable.Repeat(new CsvColumn(ColumnType.Text, DateStyle.None), 7_496),
        ],
        RowsNotLoaded = hasWarnings ? 888_888_888 : 0,
        FellBackToWindows1252 = hasWarnings && isWindows1252,
        HasInvalidBytes = hasWarnings && !isWindows1252,
    };

    private static TextBlock BlockOf(FixBar bar, string start) => bar.GetVisualDescendants().OfType<TextBlock>().Single(b => b.TextWrapping == TextWrapping.Wrap && b.Text?.StartsWith(start, StringComparison.Ordinal) == true);

    [AvaloniaTheory]
    [InlineData("en", false)]
    [InlineData("de", false)]
    [InlineData("en", true)]
    [InlineData("de", true)]
    public async Task NoWordOfTheLongestSentenceIsCut(string language, bool isWindows1252)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        var csv = tab.Session.Csv!;
        var change = new ColumnChange(16_383, 8_888_888, 88_888);
        foreach (var hasWarnings in new[] { false, true })
        {
            bar.Show(Longest(csv, isWindows1252, hasWarnings), 16_383, change: change);
            TextBlock[] blocks = [BlockOf(bar, FixBarText.Of(change)), .. hasWarnings ? [BlockOf(bar, "888")] : Array.Empty<TextBlock>()];
            var heights = new List<double>();
            for (var width = 800; width <= 2_000; width += 20)
            {
                window.Width = width;
                Layout(window);
                foreach (var block in blocks)
                {
                    var lines = block.TextLayout.TextLines;
                    Assert.True(lines.Sum(l => l.Length) >= block.Text!.Length && !lines.Any(l => l.HasCollapsed), $"cut at {width} after {lines.Sum(l => l.Length)} of {block.Text.Length} in {block.Bounds.Width}, bar {bar.Bounds.Width}");
                    Assert.True(lines.Sum(l => l.Height) <= block.Bounds.Height, $"{lines.Count} lines in {block.Bounds.Height} at {width}");
                    Assert.True(new Rect(bar.Bounds.Size).Contains(new Rect(block.TranslatePoint(default, bar)!.Value, block.Bounds.Size)), $"outside the bar at {width}");
                }

                heights.Add(bar.Bounds.Height);
            }

            // A wider window never has a higher bar, and the default one has a low one.
            Assert.Equal(heights.OrderDescending(), heights);
            Assert.True(hasWarnings || heights[(1280 - 800) / 20] == 44, $"{heights[24]} at 1280");
        }
    }

    [AvaloniaFact]
    public async Task AWarningGetsALineOfItsOwnThatStays()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        var csv = tab.Session.Csv!;
        Assert.Equal((44, 1), (Height(), bar.GetVisualDescendants().OfType<TextBlock>().Count(b => b.Text == bar.Sentence)));

        bar.Show(csv with { HasInvalidBytes = true }, 0);
        var high = Height();
        Assert.InRange(high, 60, 80);
        var warning = BlockOf(bar, "Some bytes");
        Assert.True(warning.TranslatePoint(default, bar)!.Value.Y >= bar.Separators!.TranslatePoint(new Point(0, bar.Separators!.Bounds.Height), bar)!.Value.Y);

        // The tooltip has the whole, and a screen reader finds each part once.
        const string Whole = "UTF-8, separated by semicolons, decimal comma. 1 of 3 columns has a type, 2 are text. Some bytes are not UTF-8 and are shown as \uFFFD.";
        var first = BlockOf(bar, "UTF-8");
        Assert.Equal((Whole, Whole), (bar.Sentence, ToolTip.GetTip(first)));
        AutomationPeer[] texts = [ControlAutomationPeer.CreatePeerForElement(first), ControlAutomationPeer.CreatePeerForElement(warning)];
        Assert.Equal(Whole, string.Join(' ', texts.Select(t => t.GetName())));
        Assert.All(texts, t => Assert.True(t.IsControlElement()));

        // The cells do not move up again while the file is read the same way.
        bar.Show(csv, 1);
        Assert.Equal(high, Height());
        bar.Show(csv with { Options = csv.Options with { Separator = ',' } }, 1);
        Assert.Equal(44, Height());

        double Height()
        {
            Layout(window);
            return bar.Bounds.Height;
        }
    }

    [AvaloniaFact]
    public async Task ItCanBeClosedAndComesBackWithItsCommand()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        var command = CommandOf(window, SheetsCommandIds.CsvBar);
        var top = tab.View.Cells.Bounds.Height;
        Assert.True(command.IsChecked);

        bar.CloseButton!.Focus();
        Click(bar.CloseButton);
        Layout(window);
        Assert.False(bar.IsVisible);
        Assert.False(command.IsChecked);
        Assert.True(tab.View.Cells.Bounds.Height > top);
        Assert.True(tab.View.Cells.IsFocused);

        // It stays closed whatever the file does.
        await tab.ReopenCsvAsync(tab.Session.Csv!.Options);
        Pump();
        Assert.False(bar.IsVisible);

        window.RunCommand(SheetsCommandIds.CsvBar);
        Layout(window);
        Assert.Same(bar, tab.View.FixBar);
        Assert.True(bar.IsVisible && command.IsChecked);
        Assert.True(tab.View.Cells.IsFocused);
        window.RunCommand(SheetsCommandIds.CsvBar);
        Assert.False(bar.IsVisible);
    }

    [AvaloniaFact]
    public async Task NothingIsReadOutOnceTheTabIsClosed()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        bar.Announcer.Say("before");
        window.Workspace.Close(tab);
        bar.Announcer.Say("after");
        Assert.Equal("before", bar.Announcer.Last);
    }

    [AvaloniaFact]
    public async Task EscGivesTheKeyboardBackToTheCells()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        bar.Types!.Focus();
        Press(window, PhysicalKey.Escape);
        Assert.True(tab.View.Cells.IsFocused);
        Assert.True(bar.IsVisible);
    }

    // ---- separator and decimal mark ----

    [AvaloniaFact]
    public async Task AnotherSeparatorReadsTheFileAgainAndKeepsTheRow()
    {
        using var fixture = new WindowFixture();
        var (_, tab, bar) = await OpenAsync(fixture, SampleFiles.Records(1_000));
        GoTo(tab, "A700");
        var scroll = tab.View.Cells.Position.ScrollY;
        Assert.True(scroll > 0);

        Choose(bar.Separators, "Comma");
        await WaitAsync(() => tab.Session.Csv is { Format.Separator: ',', IsComplete: true } && tab.View.Cells.Scene!.Sheet.IsComplete);
        Pump();
        Assert.Equal("1;n1", Texts(tab, 1, 0));
        Assert.Equal((new CellRef(699, 0), scroll), (tab.View.Cells.Position.Selection.Input, tab.View.Cells.Position.ScrollY));
        Assert.Equal("Comma", Shown(bar.Separators));
        Assert.StartsWith("UTF-8, one column, ", bar.Sentence, StringComparison.Ordinal);

        // Only what was chosen counts as chosen: the mark is still found by itself.
        Assert.Equal((',', null), (tab.Session.Csv!.Options.Separator, tab.Session.Csv.Options.DecimalMark));
    }

    [AvaloniaFact]
    public async Task AnotherSeparatorDuringTheReadLeavesNoRowOfTheOldOne()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        var isHeld = true;
        fixture.HoldBack(step => isHeld && step.StopRow > ReadSteps.First ? rest : null);
        var (_, tab, bar) = await OpenAsync(fixture, SampleFiles.Records(5_000), isRead: false);
        Assert.False(tab.Session.Csv!.IsComplete);
        isHeld = false;
        Choose(bar.Separators, "Vertical bar");
        rest.Set();
        await WaitAsync(() => tab.Session.Csv is { Format.Separator: '|', IsComplete: true } && tab.View.Cells.Scene!.Sheet.IsComplete);
        var sheet = tab.View.Cells.Scene!.Sheet;
        Assert.Equal(1, sheet.UsedColumns);
        for (var row = 1; row <= 5_000; row++)
        {
            Assert.Equal($"{row};n{row}", sheet.Cells.Get(row, 0).Text);
        }
    }

    // The second choice comes before the first one has read anything: it must not take it back.
    [AvaloniaFact]
    public async Task TwoQuickChoicesBothCount()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, "a;b|c;d\n1;2|3;4,5\n");
        var opener = window.Flow.Opener;
        using var gate = new ManualResetEventSlim();
        window.Flow.Opener = async (path, isCsv, csv, token) =>
        {
            await Task.Run(() => gate.Wait(token), token);
            return await opener(path, isCsv, csv, token);
        };
        Choose(bar.Separators, "Vertical bar");
        Assert.Equal("Vertical bar", Shown(bar.Separators));
        Assert.False(bar.Types!.IsEnabled);
        Assert.Equal("|", CommandOf(window, SheetsCommandIds.CsvSeparator).Picker!.SelectedId!());
        Choose(bar.DecimalMarks, "Point");
        Assert.Equal(("Vertical bar", "Point"), (Shown(bar.Separators), Shown(bar.DecimalMarks)));
        gate.Set();
        await WaitAsync(() => tab.Session.Csv is { IsComplete: true, Options: { Separator: '|', DecimalMark: '.' } });
        await WaitAsync(() => bar.Types.IsEnabled);
        Assert.Equal("1;2", Texts(tab, 1, 0));
    }

    [AvaloniaFact]
    public async Task TheMarkThatSeparatesTheColumnsIsOffWithItsReason()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, "a;b\n1,5;x\n2,5;y\n");
        Assert.All(bar.DecimalMarks!.Items.Cast<ComboBoxItem>(), i => Assert.True(i.IsEnabled));

        // A comma was chosen as the mark, and then as the separator: the later choice takes the earlier one back.
        window.RunCommand(SheetsCommandIds.CsvDecimalMark, ".");
        await WaitAsync(() => tab.Session.Csv is { IsComplete: true, Options.DecimalMark: '.' });
        window.RunCommand(SheetsCommandIds.CsvDecimalMark, ",");
        await WaitAsync(() => tab.Session.Csv is { IsComplete: true, Options.DecimalMark: ',' });
        Pump();
        Choose(bar.Separators, "Comma");
        await WaitAsync(() => tab.Session.Csv is { IsComplete: true, Format.Separator: ',' });
        Pump();
        Assert.False(window.Host.IsOpen);
        Assert.Null(tab.Session.Csv!.Options.DecimalMark);

        var comma = bar.DecimalMarks.Items.Cast<ComboBoxItem>().Single(i => (string?)i.Content == "Comma");
        Assert.False(comma.IsEnabled);
        Assert.Equal("This character already separates the columns.", AutomationProperties.GetHelpText(comma));
        Assert.Equal("This character already separates the columns.", ToolTip.GetTip(comma));
        var offered = CommandOf(window, SheetsCommandIds.CsvDecimalMark).Picker!.Items();
        Assert.Equal([(".", null), (",", "This character already separates the columns.")], offered.Select(i => (i.Id, i.DisabledReason)));

        var session = tab.Session;
        window.RunCommand(SheetsCommandIds.CsvDecimalMark, ",");
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Pump();
        Assert.Same(session, tab.Session);
    }

    [AvaloniaFact]
    public async Task AFileThatIsGoneKeepsWhatIsShown()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        var (session, scene, sentence) = (tab.Session, tab.View.Cells.Scene, bar.Sentence);
        await WaitAsync(() => tab.Session.Outline.IsComplete);
        File.Delete(tab.Path!);

        Choose(bar.Separators, "Tab");
        await WaitAsync(() => window.Host.IsOpen);
        Assert.Contains(Card(window).GetVisualDescendants().OfType<TextBlock>(), t => t.Text == OpenErrors.Reason(OpenError.NotFound));
        Assert.Same(session, tab.Session);
        Assert.Same(scene, tab.View.Cells.Scene);
        Assert.Equal(("Semicolon", sentence), (Shown(bar.Separators), bar.Sentence));
        Assert.True(bar.Types!.IsEnabled);
        Assert.Equal(";", CommandOf(window, SheetsCommandIds.CsvSeparator).Picker!.SelectedId!());
    }

    [AvaloniaTheory]
    [InlineData(SheetsCommandIds.CsvSeparator, null)]
    [InlineData(SheetsCommandIds.CsvSeparator, ";")]
    [InlineData(SheetsCommandIds.CsvSeparator, "x")]
    [InlineData(SheetsCommandIds.CsvSeparator, "")]
    [InlineData(SheetsCommandIds.CsvDecimalMark, ";")]
    [InlineData(SheetsCommandIds.CsvColumnType, "Empty")]
    [InlineData(SheetsCommandIds.CsvColumnType, "1")]
    [InlineData(SheetsCommandIds.CsvColumnType, "Number")]
    public async Task AValueThatIsNoChoiceOrTheOneThatHoldsDoesNothing(string id, string? value)
    {
        using var fixture = new WindowFixture();
        var (window, tab, _) = await OpenAsync(fixture, Prices);
        var (session, csv) = (tab.Session, tab.Session.Csv);
        window.RunCommand(id, value);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Pump();
        Assert.Same(session, tab.Session);
        Assert.Same(csv, tab.Session.Csv);
    }

    // The first letter of a choice picks it in a closed list, also one that is off.
    [AvaloniaFact]
    public async Task TheLetterOfAChoiceThatIsOffChangesNothing()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, "a,b\n1.5,x\n2.5,y\n");
        var session = tab.Session;
        bar.DecimalMarks!.Focus();
        window.KeyTextInput("c");
        Pump();
        Assert.Equal("Point", Shown(bar.DecimalMarks));
        Assert.Same(session, tab.Session);
    }

    // Every notch would read the file again and forget the types set by hand.
    [AvaloniaFact]
    public async Task TheWheelChangesNoClosedList()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        GoTo(tab, "B2");
        var (session, csv) = (tab.Session, tab.Session.Csv);
        foreach (var box in new[] { bar.Separators!, bar.DecimalMarks!, bar.Types! })
        {
            var shown = Shown(box);
            box.Focus();
            foreach (var notch in new[] { -1, 1, 1 })
            {
                window.MouseWheel(box.TranslatePoint(new Point(20, 10), window)!.Value, new Vector(0, notch));
                Assert.Equal(shown, Shown(box));
            }

            Pump();
            Assert.Same(session, tab.Session);
            Assert.Same(csv, tab.Session.Csv);
        }
    }

    // ---- the type of a column ----

    [AvaloniaFact]
    public async Task ATypeCountsAsChosenWhileItIsApplied()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        var picker = CommandOf(window, SheetsCommandIds.CsvColumnType).Picker!;
        GoTo(tab, "C3");

        // Nothing is pumped in between, so no word of the worker has arrived.
        Take("Number");
        Take("Text");
        Take("Number");
        tab.View.Cells.GoTo(SheetKit.Range("B2:B2"));
        Assert.Equal("Text", Shown(bar.Types));
        tab.View.Cells.GoTo(SheetKit.Range("C2:C2"));
        Take("Bool");

        // The last one wins.
        await WaitAsync(() => tab.LastChange == new ColumnChange(2, 0, 3));
        Pump();
        Assert.Equal((ColumnType.Bool, ColumnType.Text), (tab.Session.Csv!.Columns[2].Type, tab.Session.Csv.Columns[1].Type));
        Assert.Equal("Bool", picker.SelectedId!());
        Assert.Equal("Column C: no value converted, 3 left as text.", bar.Announcer.Last);

        void Take(string id)
        {
            bar.Types!.SelectedIndex = bar.Types.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => (string?)i.Tag == id);
            Assert.Equal((id, id), ((string?)((ComboBoxItem)bar.Types.SelectedItem!).Tag, picker.SelectedId!()));
        }
    }

    // ---- with the bar closed ----

    [AvaloniaFact]
    public async Task WithTheBarClosedTheStatusBarSaysWhatATypeChangeDid()
    {
        const string Counts = "Column C: 2 values converted, 1 left as text.";
        using var fixture = new WindowFixture { KeyTips = true };
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        GoTo(tab, "C2");
        await SetAsync(ColumnType.Number);
        Assert.Null(window.Status.Hint);

        window.RunCommand(SheetsCommandIds.CsvBar);
        await SetAsync(ColumnType.Text);
        Assert.Equal(("Column C: 3 values converted.", null), (window.Status.Hint, window.Status.Message));
        await SetAsync(ColumnType.Number);
        Assert.Equal((Counts, Counts), (window.Status.Hint, tab.View.Cells.Announcer.Last));
        Assert.Equal(1, bar.Announcer.Count);

        // The key tips have the same place for a while.
        Press(window, PhysicalKey.AltLeft);
        Assert.NotEqual(Counts, window.Status.Hint);
        Press(window, PhysicalKey.Escape);
        Assert.Equal(Counts, window.Status.Hint);

        // It is about the column and not about the cell.
        GoTo(tab, "A1");
        Assert.Equal(Counts, window.Status.Hint);

        // The bar says it itself.
        window.RunCommand(SheetsCommandIds.CsvBar);
        Assert.Null(window.Status.Hint);
        Assert.StartsWith(Counts, bar.Sentence, StringComparison.Ordinal);

        window.RunCommand(SheetsCommandIds.CsvBar);
        GoTo(tab, "C2");
        await SetAsync(ColumnType.Text);
        Assert.NotNull(window.Status.Hint);
        await tab.ReopenCsvAsync(tab.Session.Csv!.Options);
        Pump();
        Assert.Null(window.Status.Hint);

        async Task SetAsync(ColumnType type)
        {
            await WaitAsync(() => tab.Session.Csv!.IsComplete);
            var before = tab.LastChange;
            window.RunCommand(SheetsCommandIds.CsvColumnType, type.ToString());
            await WaitAsync(() => !ReferenceEquals(tab.LastChange, before));
            Assert.Equal(type, tab.Session.Csv!.Columns[2].Type);
            Pump();
        }
    }

    [AvaloniaFact]
    public async Task ALaterRefusalCoversTheCountsInTheStatusBarAndAnotherTabHasNone()
    {
        using var fixture = new WindowFixture();
        var (window, tab, _) = await OpenAsync(fixture, Prices);
        window.RunCommand(SheetsCommandIds.CsvBar);
        GoTo(tab, "C2");

        // An earlier refusal goes, one that comes while the type is changed stays.
        window.Status.Message = "earlier";
        window.RunCommand(SheetsCommandIds.CsvColumnType, "Number");
        window.Status.Message = "later";
        await WaitAsync(() => window.Status.Hint == "Column C: 2 values converted, 1 left as text.");
        Assert.Equal(("later", false), (window.Status.Message, window.Status.IsHintShown));
        GoTo(tab, "B2");
        Assert.True(window.Status.IsHintShown);

        GoTo(tab, "C2");
        window.Status.Message = "earlier";
        window.RunCommand(SheetsCommandIds.CsvColumnType, "Text");
        await WaitAsync(() => window.Status.Hint == "Column C: 3 values converted.");
        Assert.True(window.Status.IsHintShown);
        await window.OpenFilesAsync([fixture.NewFile("b.csv")]);
        Pump();
        Assert.Equal((null, null), (window.Status.Hint, window.Status.Message));
    }

    [AvaloniaFact]
    public async Task ATypeChangeShowsHowManyStayedText()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        GoTo(tab, "C3");
        Assert.Equal("Text", Shown(bar.Types));

        Choose(bar.Types, "Number");
        await WaitAsync(() => bar.Sentence.StartsWith("Column C: 2 values converted, 1 left as text. ", StringComparison.Ordinal));
        Assert.EndsWith(" 2 of 3 columns have a type, 1 is text.", bar.Sentence, StringComparison.Ordinal);
        Assert.Equal("Number", Shown(bar.Types));
        Assert.Equal("Column C: 2 values converted, 1 left as text.", bar.Announcer.Last);
        var cells = tab.View.Cells.Scene!.Sheet.Cells;
        Assert.Equal((CellValue.Num(1.75), "none", "price"), (cells.Get(1, 2), cells.Get(3, 2).Text, cells.Get(0, 2).Text));
        Assert.Equal(new CellRef(2, 2), tab.View.Cells.Position.Selection.Input);

        // Read again, the file is what it says itself.
        window.RunCommand(SheetsCommandIds.CsvDecimalMark, ".");
        await WaitAsync(() => tab.Session.Csv is { IsComplete: true, Options.DecimalMark: '.' });
        Pump();
        Assert.StartsWith("UTF-8, ", bar.Sentence, StringComparison.Ordinal);
        Assert.Equal("Text", Shown(bar.Types));
        Assert.Equal(1, bar.Announcer.Count);
    }

    [AvaloniaFact]
    public async Task TheTypeFollowsTheActiveColumn()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, "id;name;none;day\n1;pen;;2026-12-24\n2;cup;;2026-12-25\n");
        var type = CommandOf(window, SheetsCommandIds.CsvColumnType);
        foreach (var (cell, shown, name) in new[] { ("B2", "Text", "Type of column B"), ("D1", "Date", "Type of column D"), ("A3", "Number", "Type of column A") })
        {
            GoTo(tab, cell);
            Assert.Equal((shown, name), (Shown(bar.Types), AutomationProperties.GetName(bar.Types!)));
            Assert.Equal(shown, type.Picker!.SelectedLabel!());
            Assert.True(type.IsEnabled);
        }

        // A column without values has no type yet, but can get one.
        GoTo(tab, "C1");
        Assert.Equal((-1, "Empty"), (bar.Types!.SelectedIndex, bar.Types.PlaceholderText));
        Assert.Equal("Empty", type.Picker!.SelectedLabel!());
        Assert.DoesNotContain("Empty", type.Picker.Items().Select(i => i.Label));

        GoTo(tab, "E1");
        Assert.False(bar.Types.IsEnabled || type.IsEnabled);
        Assert.Equal("The text file does not have this column.", AutomationProperties.GetHelpText(bar.Types));
        Assert.Equal("The text file does not have this column.", type.CurrentDisabledReason);

        // The button in the ribbon says it as well, without being asked.
        window.Ribbon.ActiveTab = window.Ribbon.Definition!.Tabs.Single(t => t.Letter == SheetsCommandCatalog.DataLetter);
        Layout(window);
        var picker = window.Ribbon.Band.GetVisualDescendants().OfType<RibbonPicker>().Single(p => p.Command == type);
        Assert.False(picker.IsEnabled);
        GoTo(tab, "D2");
        Assert.True(picker.IsEnabled);
        Assert.Equal("Date", picker.PlaceholderText);
        GoTo(tab, "B2");
        Assert.Equal("Text", picker.PlaceholderText);
    }

    [AvaloniaFact]
    public async Task TheTypeWaitsForTheEndOfTheFile()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(rest);
        var (window, _, bar) = await OpenAsync(fixture, SampleFiles.Records(1_000), isRead: false);
        var type = CommandOf(window, SheetsCommandIds.CsvColumnType);
        Assert.False(bar.Types!.IsEnabled || type.IsEnabled);
        Assert.Equal("The type can be changed once the file has been read to the end.", ToolTip.GetTip(bar.Types));
        Assert.Equal("The type can be changed once the file has been read to the end.", type.CurrentDisabledReason);
        rest.Set();
        await WaitAsync(() => bar.Types.IsEnabled);
        Assert.True(type.IsEnabled);
        Assert.Null(ToolTip.GetTip(bar.Types));
    }

    [AvaloniaFact]
    public async Task TheOpenedCsvStaysClean()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        var content = File.ReadAllBytes(tab.Path!);
        GoTo(tab, "C2");
        Choose(bar.Types, "Number");
        await WaitAsync(() => bar.Sentence.StartsWith("Column C", StringComparison.Ordinal));
        var session = tab.Session;
        window.Workspace.Close(tab);
        await WaitAsync(() => session.Stopped.IsCompleted);
        var workbook = session.StoppedWorkbook;
        Assert.False(workbook.IsDirty || workbook.Styles.IsDirty || workbook.Sheets[0].IsDirty);
        Assert.Equal(content, File.ReadAllBytes(tab.Path!));
    }

    // ---- one path for the bar, the ribbon and the search ----

    [AvaloniaFact]
    public async Task RibbonAndBarOfferTheSame()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        foreach (var (id, box) in s_choices.Zip([bar.Separators!, bar.DecimalMarks!, bar.Types!]))
        {
            var picker = CommandOf(window, id).Picker!;
            Assert.Equal(box.Items.Cast<ComboBoxItem>().Select(i => i.Content), picker.Items().Select(i => i.Label));
            Assert.Equal(Shown(box), picker.SelectedLabel!());
        }

        window.ChooseFromSearch(CommandOf(window, SheetsCommandIds.CsvColumnType));
        Layout(window);
        var list = window.Ribbon.Band.GetVisualDescendants().OfType<RibbonPicker>().Single(p => p.Command.Id == SheetsCommandIds.CsvColumnType);
        Assert.True(list.IsDropDownOpen);
        list.SelectedIndex = 0;
        await WaitAsync(() => bar.Sentence.StartsWith("Column A: 3 values converted. ", StringComparison.Ordinal));
        Assert.Equal(("Text", "1"), (Shown(bar.Types), Texts(tab, 1, 0)));
    }

    [AvaloniaFact]
    public async Task AChoiceWithTheKeyboardIsTakenOnce()
    {
        using var fixture = new WindowFixture();
        var (window, tab, bar) = await OpenAsync(fixture, Prices);
        var reads = 0;
        var opener = window.Flow.Opener;
        window.Flow.Opener = (path, isCsv, csv, token) =>
        {
            reads++;
            return opener(path, isCsv, csv, token);
        };
        bar.Separators!.Focus();
        Press(window, PhysicalKey.ArrowDown);
        Assert.True(bar.Separators.IsDropDownOpen);
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal(0, reads);
        Press(window, PhysicalKey.Enter);
        await WaitAsync(() => tab.Session.Csv is { IsComplete: true, Format.Separator: ',' });
        Pump();
        Assert.Equal(1, reads);
        Assert.True(bar.Separators.IsFocused);
    }

    [AvaloniaFact]
    public async Task TheChoicesAreOffWithAReasonForAWorkbookFile()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx"));
        var tab = window.Workspace.Active!;
        Assert.Null(tab.View.FixBar);
        foreach (var id in s_choices.Append(SheetsCommandIds.CsvBar))
        {
            var command = CommandOf(window, id);
            Assert.False(command.IsEnabled);
            Assert.Equal("This is only for text files, for example CSV files.", command.CurrentDisabledReason);
        }

        Assert.False(CommandOf(window, SheetsCommandIds.CsvBar).IsChecked);
        Assert.All(s_choices, id => Assert.Null(CommandOf(window, id).Picker!.SelectedId!()));
    }

    [AvaloniaFact]
    public async Task TheBarOfOneTabIsNotTheBarOfAnother()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv", Encoding.UTF8.GetBytes(Prices)), fixture.NewFile("b.csv", "x,y\n1.5,2\n"u8.ToArray()));
        var (first, second) = (window.Workspace.Tabs[0], window.Workspace.Tabs[1]);
        window.Workspace.Select(second);
        var other = await DrawnAsync(window);
        window.Workspace.Select(first);
        var bar = await DrawnAsync(window);
        await WaitAsync(() => first.Session.Csv!.IsComplete && second.Session.Csv!.IsComplete);
        Pump();
        Assert.NotSame(bar, other);
        Assert.Equal(("Semicolon", "Comma"), (Shown(bar.Separators), Shown(other.Separators)));
        var separator = CommandOf(window, SheetsCommandIds.CsvSeparator).Picker!;
        Assert.Equal(";", separator.SelectedId!());

        Click(bar.CloseButton!);
        Choose(bar.Types, "Text");
        await WaitAsync(() => first.Session.Csv!.Columns[0].Type == ColumnType.Text);
        window.Workspace.Select(second);
        Layout(window);
        Assert.True(other.IsVisible && CommandOf(window, SheetsCommandIds.CsvBar).IsChecked);
        Assert.Equal((",", "Number"), (separator.SelectedId!(), Shown(other.Types)));
        Assert.StartsWith("UTF-8, separated by commas, decimal point. 2 of 2 ", other.Sentence, StringComparison.Ordinal);
        window.Workspace.Select(first);
        Assert.False(bar.IsVisible || CommandOf(window, SheetsCommandIds.CsvBar).IsChecked);
    }
}
