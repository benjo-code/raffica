using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Bars;

/// <summary>The name box and the content of the cell that has the input.</summary>
public sealed class FormulaBarTests
{
    private const string Loading = "The content of this cell is loading.";
    private const string Editable = "Shows and changes the content of the cell.";

    // The formats are General, a date, a percentage and two decimals.
    private const string Formats =
        $"<styleSheet xmlns=\"{XlsxBuilder.Main}\"><cellXfs><xf/><xf numFmtId=\"14\"/><xf numFmtId=\"10\"/><xf numFmtId=\"2\"/></cellXfs></styleSheet>";

    private static readonly string s_values = string.Concat(
        "<row r=\"1\"><c r=\"A1\" s=\"3\"><v>1234.56789</v></c></row>",
        "<row r=\"2\"><c r=\"A2\" s=\"1\"><v>46381.5</v></c></row>",
        "<row r=\"3\"><c r=\"A3\" s=\"2\"><v>0.125</v></c></row>",
        "<row r=\"4\"><c r=\"A4\" t=\"b\"><v>1</v></c></row>",
        "<row r=\"5\"><c r=\"A5\" t=\"e\"><v>#N/A</v></c></row>",
        "<row r=\"6\"><c r=\"A6\"><f>SUM(A1:A3)</f><v>3</v></c></row>",
        "<row r=\"7\"><c r=\"A7\" t=\"inlineStr\"><is><t>one\r\ntwo\nthree</t></is></c></row>",
        "<row r=\"9\"><c r=\"B9\"><f>A1+1</f><v>4</v></c></row>");

    private static byte[] Values() => new XlsxBuilder()
        .Styles(Formats)
        .Sheet(s_values, after: "<mergeCells count=\"1\"><mergeCell ref=\"B9:C10\"/></mergeCells>")
        .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>")
        .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>", name: "Secret", state: "hidden")
        .Workbook(after: "<definedNames><definedName name=\"Rate\">Sheet2!$C$90</definedName></definedNames>")
        .Build();

    /// <summary>So many rows with a formula each.</summary>
    private static byte[] Formulas(int rows, string behind = "") => new XlsxBuilder()
        .Sheet(string.Concat(Enumerable.Range(1, rows).Select(i => $"<row r=\"{i}\"><c r=\"A{i}\"><f>B{i}+1</f><v>{i}</v></c><c r=\"C{i}\"><v>{i}</v></c></row>")) + behind)
        .Build();

    private static async Task<(SheetsWindow Window, GridView Cells, FormulaBar Bar)> OpenAsync(WindowFixture fixture, byte[] content, string name = "a.xlsx", bool isRead = true)
    {
        if (fixture.BeforeShow is null)
        {
            fixture.HoldBack(static _ => null);
        }

        var window = await fixture.ShowWithAsync(fixture.NewFile(name, content));
        var view = window.Workspace.Active!.View;
        view.Cells.MacOsKeys = false;
        await WaitAsync(() => view.Cells.Scene is { } scene && (!isRead || scene.Sheet.IsComplete));
        Layout(window);
        await WaitAsync(() => view.Cells.IsFocused || window.Host.IsOpen);
        return (window, view.Cells, (FormulaBar)view.FormulaBar!);
    }

    private static void Type(SheetsWindow window, string text)
    {
        window.KeyTextInput(text);
        Pump();
    }

    private static void GoTo(GridView cells, string range)
    {
        cells.GoTo(SheetKit.Range(range));
        Pump();
    }

    private static (string? Address, string? Content) Shown(FormulaBar bar) => (bar.NameBox.Text, bar.ContentBox.Text);

    // ---- the name box ----

    [AvaloniaTheory]
    [InlineData("A6", true)]
    [InlineData("A7", false)]
    public async Task TheContentStandsAtTheHeightOfTheName(string cell, bool isOneLine)
    {
        using var fixture = new WindowFixture();
        var (window, cells, bar) = await OpenAsync(fixture, Values());
        cells.GoTo(SheetKit.Range($"{cell}:{cell}"));
        Layout(window);
        var (name, content) = (Text(bar.NameBox), Text(bar.ContentBox));
        if (isOneLine)
        {
            Assert.InRange(content.Center.Y, name.Center.Y - 1, name.Center.Y + 1);
        }
        else
        {
            // Of several lines the first one is shown.
            Assert.InRange(content.Top, bar.ContentBox.TranslatePoint(default, bar)!.Value.Y, name.Top + 1);
        }

        Rect Text(TextBox box)
        {
            var text = box.GetVisualDescendants().OfType<TextPresenter>().Single();
            return new Rect(text.TranslatePoint(default, bar)!.Value, text.Bounds.Size);
        }
    }

    [AvaloniaFact]
    public async Task F5FocusesTheNameBoxAndEnterGoesThere()
    {
        using var fixture = new WindowFixture();
        var (window, cells, bar) = await OpenAsync(fixture, Values());
        Assert.Equal("A1", bar.NameBox.Text);
        Press(window, PhysicalKey.F5);
        Assert.True(bar.NameBox.IsFocused);
        Assert.Equal("A1", bar.NameBox.SelectedText);

        // What is typed replaces the address and reaches nothing else.
        Type(window, "b12:c14");
        Assert.Equal(("b12:c14", SheetKit.Cell("A1")), (bar.NameBox.Text, cells.Position.Selection.Input));
        Press(window, PhysicalKey.Enter);
        Assert.True(cells.IsFocused);
        Assert.Equal((SheetKit.Range("B12:C14"), "B12"), (cells.Position.Selection.Primary, bar.NameBox.Text));

        Press(window, PhysicalKey.F5);
        Type(window, "rate");
        Press(window, PhysicalKey.Enter);
        await WaitAsync(() => cells.Scene is not null && window.Workspace.Active!.ActiveSheet == Nth(1));
        Assert.Equal((SheetKit.Cell("C90"), "C90", true), (cells.Position.Selection.Input, bar.NameBox.Text, cells.IsFocused));

        // Nothing typed is no question.
        Press(window, PhysicalKey.F5);
        Press(window, PhysicalKey.Delete);
        Press(window, PhysicalKey.Enter);
        Assert.Equal(("C90", true, null), (bar.NameBox.Text, cells.IsFocused, window.Status.Message));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheCommandReachesTheNameBoxFromTheRibbonAndTheSearch(bool isSearched)
    {
        using var fixture = new WindowFixture();
        var (window, _, bar) = await OpenAsync(fixture, Values());
        var command = window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == SheetsCommandIds.GoTo);
        window.ShowStart();
        Layout(window);
        if (isSearched)
        {
            window.Bar.Search.FocusAndSelect();
            window.ChooseFromSearch(command);
        }
        else
        {
            window.HideStart();
            Layout(window);
            Click(window.Ribbon.Band.GetVisualDescendants().OfType<RibbonButton>().Single(b => b.Definition.Id == SheetsCommandIds.GoTo));
        }

        Layout(window);
        Assert.False(window.IsStartShown);
        Assert.True(bar.NameBox.IsFocused);
    }

    [AvaloniaFact]
    public async Task EscapeGivesTheFocusBackToTheGrid()
    {
        using var fixture = new WindowFixture();
        var (window, cells, bar) = await OpenAsync(fixture, Values());
        Press(window, PhysicalKey.F5);
        Type(window, "Missing!A1");
        Press(window, PhysicalKey.Enter);
        Assert.NotNull(window.Status.Message);
        Press(window, PhysicalKey.Escape);
        Assert.Equal((true, "A1", null), (cells.IsFocused, bar.NameBox.Text, window.Status.Message));

        // In the content they are the keys of an entry: Enter goes on.
        foreach (var (key, then) in new[] { (PhysicalKey.Escape, "A1"), (PhysicalKey.Enter, "A2") })
        {
            bar.ContentBox.Focus();
            Assert.False(cells.IsFocused);
            Press(window, key);
            Assert.True(cells.IsFocused);
            Assert.Equal((SheetKit.Cell(then), 0L), (cells.Position.Selection.Input, window.Workspace.Active!.Session.Status.State));
        }

        GoTo(cells, "A1");

        // What was typed and left goes when the cells have the keyboard again.
        Press(window, PhysicalKey.F5);
        Type(window, "D4");
        cells.Focus();
        Pump();
        Assert.Equal("A1", bar.NameBox.Text);
    }

    [AvaloniaFact]
    public async Task ATargetOnAHiddenSheetIsRefusedWithAReason()
    {
        using var fixture = new WindowFixture();
        var (window, cells, bar) = await OpenAsync(fixture, Values());
        Press(window, PhysicalKey.F5);
        foreach (var (typed, reason) in new[]
        {
            ("Secret!A1", "That sheet is hidden, so it is not shown."),
            ("Missing!A1", "There is no such place in this workbook."),
            ("XFE1", "There is no such place in this workbook."),
        })
        {
            bar.NameBox.SelectAll();
            Type(window, typed);
            Press(window, PhysicalKey.Enter);
            Assert.Equal(reason, window.Status.Message);

            // It stays, to be corrected.
            Assert.Equal((true, typed, typed), (bar.NameBox.IsFocused, bar.NameBox.Text, bar.NameBox.SelectedText));
        }

        Assert.Equal((Nth(0), SheetKit.Cell("A1")), (window.Workspace.Active!.ActiveSheet, cells.Position.Selection.Input));
        Type(window, "A1");
        Press(window, PhysicalKey.Enter);
        Assert.Equal((null, true), (window.Status.Message, cells.IsFocused));
    }

    [AvaloniaFact]
    public async Task AWorkbookWithoutASheetOfCellsHasNoPlaceToGoTo()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.WithChartSheet("hidden")));
        var command = window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == SheetsCommandIds.GoTo);
        Assert.Equal((false, SheetsStrings.NoSheetOfCells), (command.IsEnabled, command.CurrentDisabledReason));
        var bar = (FormulaBar)window.Workspace.Active!.View.FormulaBar!;
        Assert.Equal((string.Empty, SheetsStrings.NoSheetOfCells), (bar.ContentBox.Text, AutomationProperties.GetHelpText(bar.ContentBox)));
    }

    // The first click is for a new place, the next one puts the caret into the text.
    [AvaloniaFact]
    public async Task AClickIntoTheNameBoxSelectsTheAddress()
    {
        using var fixture = new WindowFixture();
        var (window, cells, bar) = await OpenAsync(fixture, Values());
        GoTo(cells, "XFD1048576");
        Layout(window);
        var at = bar.NameBox.TranslatePoint(new Point(20, 14), window)!.Value;
        Press();
        Assert.Equal((true, "XFD1048576"), (bar.NameBox.IsFocused, bar.NameBox.SelectedText));
        await Task.Delay(600, TestContext.Current.CancellationToken);
        Press();
        Assert.Equal((true, string.Empty), (bar.NameBox.IsFocused, bar.NameBox.SelectedText));

        void Press()
        {
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Pump();
        }
    }

    [AvaloniaFact]
    public async Task KeysInTheBoxesDoNotReachTheGrid()
    {
        using var fixture = new WindowFixture();
        var (window, cells, bar) = await OpenAsync(fixture, Values());
        GoTo(cells, "A3");
        foreach (var box in new[] { bar.NameBox, bar.ContentBox })
        {
            box.Focus();
            foreach (var key in new[] { PhysicalKey.ArrowDown, PhysicalKey.ArrowRight, PhysicalKey.Home, PhysicalKey.End, PhysicalKey.PageDown, PhysicalKey.Space })
            {
                Press(window, key);
                Press(window, key, RawInputModifiers.Shift);
                if (key != PhysicalKey.PageDown)
                {
                    Press(window, key, RawInputModifiers.Control);
                }
            }

            Press(window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Equal((true, box.Text), (box.IsFocused, box.SelectedText));
            Assert.Equal(SheetKit.Range("A3"), cells.Position.Selection.Primary);
        }

        // The keys that go from sheet to sheet are those of the window, in the boxes too. They end the entry, so the keyboard is in the cells then.
        Press(window, PhysicalKey.PageDown, RawInputModifiers.Control);
        Assert.Equal((Nth(1), true), (window.Workspace.Active!.ActiveSheet, cells.IsFocused));
        bar.NameBox.Focus();
        Press(window, PhysicalKey.PageUp, RawInputModifiers.Control);
        Assert.Equal((Nth(0), SheetKit.Range("A3")), (window.Workspace.Active.ActiveSheet, cells.Position.Selection.Primary));
        Assert.True(bar.NameBox.IsFocused);

        // Tab goes from one box to the other and then to the next cell.
        bar.NameBox.Focus();
        Press(window, PhysicalKey.Tab);
        Assert.True(bar.ContentBox.IsFocused);
        Press(window, PhysicalKey.Tab);
        Assert.Equal((true, SheetKit.Range("B3")), (cells.IsFocused, cells.Position.Selection.Primary));
    }

    [AvaloniaFact]
    public async Task ThePaneGivesTheKeyboardToTheCellsAndNotToTheNameBox()
    {
        using var fixture = new WindowFixture();
        var (window, cells, _) = await OpenAsync(fixture, Values());
        window.LeftIndex.Focus();
        window.Status.FocusFirst();
        Assert.False(cells.IsFocused);
        Assert.True(window.DocumentPane.FocusFirst());
        Assert.True(cells.IsFocused);
    }

    // ---- the content ----

    [AvaloniaFact]
    public async Task TheFormulaBarShowsTheFormulaOfTheActiveCell()
    {
        using var fixture = new WindowFixture();
        var (window, cells, bar) = await OpenAsync(fixture, Values());
        for (var i = 0; i < 5; i++)
        {
            Press(window, PhysicalKey.ArrowDown);
        }

        await WaitAsync(() => bar.ContentBox.Text == "=SUM(A1:A3)");
        Assert.Equal("A6", bar.NameBox.Text);

        // A merge has the content of its first cell.
        GoTo(cells, "C10");
        await WaitAsync(() => bar.ContentBox.Text == "=A1+1");
        Assert.Equal("B9", bar.NameBox.Text);
    }

    [AvaloniaTheory]
    [InlineData("en", "", "A1", "1234.56789")]
    [InlineData("en", "", "A2", "12/25/2026  12:00:00")]
    [InlineData("en", "", "A3", "12.5%")]
    [InlineData("en", "", "A4", "TRUE")]
    [InlineData("en", "", "A5", "#N/A")]
    [InlineData("en", "", "A7", "one two three")]
    [InlineData("en", "", "A8", "")]
    [InlineData("de", "de-DE", "A1", "1234,56789")]
    [InlineData("de", "de-DE", "A2", "25.12.2026  12:00:00")]
    [InlineData("de", "de-DE", "A4", "TRUE")]
    [InlineData("de", "de-DE", "A5", "#N/A")]
    [InlineData("de", "", "A1", "1234.56789")]
    public async Task ACellWithoutAFormulaShowsItsWholeValue(string language, string region, string cell, string expected)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        fixture.BeforeShow += window => window.Flow.Opener = (path, isCsv, csv, token) =>
            WorkbookSession.OpenAsync(path, isCsv, csv, CultureInfo.GetCultureInfo(region), new DateOnly(2026, 12, 25), token);
        var (_, cells, bar) = await OpenAsync(fixture, Values());
        GoTo(cells, cell);
        Assert.Equal((cell, expected), Shown(bar));
    }

    // Shift and an arrow move the corner of the range; what is typed would go into the cell it was begun in.
    [AvaloniaFact]
    public async Task ARangeShowsTheCellItWasBegunIn()
    {
        using var fixture = new WindowFixture();
        var (window, cells, bar) = await OpenAsync(fixture, Values());
        GoTo(cells, "A3");
        Press(window, PhysicalKey.ArrowDown, RawInputModifiers.Shift);
        Assert.Equal(SheetKit.Range("A3:A4"), cells.Position.Selection.Primary);
        Assert.Equal(("A3", "12.5%"), Shown(bar));
        Press(window, PhysicalKey.Enter);
        Assert.Equal(("A4", "TRUE"), Shown(bar));
    }

    // The scene has the formulas: a held arrow key asks nobody.
    [AvaloniaFact]
    public async Task AFormulaShowsWhileTheWorkerIsBusy()
    {
        using var fixture = new WindowFixture();
        using var rest = new ManualResetEventSlim();
        fixture.HoldBack(rest);
        var (window, cells, bar) = await OpenAsync(fixture, Formulas(1_000), isRead: false);
        for (var i = 0; i < 60; i++)
        {
            Press(window, PhysicalKey.ArrowDown);
            Assert.Equal(($"A{i + 2}", $"=B{i + 2}+1", Editable), (bar.NameBox.Text, bar.ContentBox.Text, AutomationProperties.GetHelpText(bar.ContentBox)));
        }

        // The rows that arrive change nothing of it.
        GoTo(cells, "C61");
        var contents = new List<string?>();
        bar.ContentBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
            {
                contents.Add(bar.ContentBox.Text);
            }
        };
        rest.Set();
        await WaitAsync(() => cells.Scene!.Sheet.IsComplete);
        Assert.Equal(("C61", "61", Editable), (bar.NameBox.Text, bar.ContentBox.Text, AutomationProperties.GetHelpText(bar.ContentBox)));
        Assert.Empty(contents);
    }

    // Two sheets are damaged. The first one is told with a card, the second one in the bars.
    [AvaloniaFact]
    public async Task EveryDamagedSheetIsNamedInTheBars()
    {
        using var fixture = new WindowFixture();
        using var second = new ManualResetEventSlim();
        fixture.HoldBack(step => step.Sheet == Nth(1) && step.StopRow > ReadSteps.First ? second : null);
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.BrokenBehind(300, 300)));
        await WaitAsync(() => window.Host.IsOpen);
        window.Host.Close();
        var tab = window.Workspace.Active!;
        var (cells, bar) = (tab.View.Cells, (FormulaBar)tab.View.FormulaBar!);
        tab.ShowSheet(Nth(1));
        await WaitAsync(() => cells.Scene is not null);
        GoTo(cells, "A400:A500");
        Assert.Equal((Loading, "The selected rows are still being read."), (AutomationProperties.GetHelpText(bar.ContentBox), window.Status.Context));
        second.Set();
        await WaitAsync(() => tab.Session.FailureOf(Nth(1)) is not null);
        await WaitAsync(() => AutomationProperties.GetHelpText(bar.ContentBox) != Loading);
        Assert.Equal(
            ("The content of this cell could not be read.", "Some of the selected rows could not be read."),
            (AutomationProperties.GetHelpText(bar.ContentBox), window.Status.Context));
        Assert.False(window.Host.IsOpen);
    }

    [AvaloniaFact]
    public async Task ASheetThatArrivesTakesNothingFromWhoIsTyping()
    {
        using var fixture = new WindowFixture();
        using var rest = new ManualResetEventSlim();
        fixture.HoldBack(rest, heldSheet: 1);
        var (window, cells, bar) = await OpenAsync(fixture, SampleFiles.Workbook(30, 30), isRead: false);
        window.Workspace.Active!.ShowSheet(Nth(1));
        Pump();
        Assert.Null(cells.Scene);
        Press(window, PhysicalKey.F5);
        Type(window, "C12");
        rest.Set();
        await WaitAsync(() => cells.Scene is not null && bar.ContentBox.Text == "1");
        Assert.Equal(("C12", true), (bar.NameBox.Text, bar.NameBox.IsFocused));
        Press(window, PhysicalKey.Enter);
        Assert.Equal((SheetKit.Cell("C12"), "C12", true), (cells.Position.Selection.Input, bar.NameBox.Text, cells.IsFocused));
    }

    // While the arrows are held a line of it is enough, and laying out the whole of the longest text takes longer than a frame.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALongTextIsWholeOnceItIsLookedAt(bool isFocused)
    {
        using var fixture = new WindowFixture();
        var later = new List<Action>();
        fixture.BeforeShow += window => window.RunLater = (run, _) =>
        {
            later.Add(run);
            return new Undo(() => later.Remove(run));
        };
        var text = "x" + string.Concat(Enumerable.Repeat("😀", 16_000));
        var content = new XlsxBuilder().Sheet($"<row r=\"1\"><c r=\"A1\"><v>1</v></c></row><row r=\"2\"><c r=\"A2\" t=\"inlineStr\"><is><t>{text}</t></is></c></row>").Build();
        fixture.HoldBack(static _ => null);
        var (window, cells, bar) = await OpenAsync(fixture, content);
        later.Clear();
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal(text[..1_999], bar.ContentBox.Text);

        // Another cell in the meantime: nothing of it comes later.
        Press(window, PhysicalKey.ArrowUp);
        Assert.Equal((0, "1"), (later.Count, bar.ContentBox.Text));
        Press(window, PhysicalKey.ArrowDown);
        if (isFocused)
        {
            bar.ContentBox.Focus();
            Pump();
            Assert.Empty(later);
        }
        else
        {
            Assert.Single(later)();
        }

        Assert.Equal(text, bar.ContentBox.Text);
        Assert.Equal(Editable, AutomationProperties.GetHelpText(bar.ContentBox));
        bar.ContentBox.SelectAll();
        Assert.Equal(text, bar.ContentBox.SelectedText);
    }

    // Tab into the box selects what it shows, and that must not be the beginning alone.
    [AvaloniaFact]
    public async Task ALongTextIsSelectedAsAWholeByTab()
    {
        using var fixture = new WindowFixture();
        fixture.BeforeShow += window => window.RunLater = static (_, _) => new Undo(static () => { });
        var text = new string('x', 9_001);
        var (window, _, bar) = await OpenAsync(fixture, new XlsxBuilder().Sheet($"<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>{text}</t></is></c></row>").Build());
        Assert.Equal(2_000, bar.ContentBox.Text!.Length);
        bar.FocusNameBox(NavigationMethod.Tab);
        Press(window, PhysicalKey.Tab);
        Assert.True(bar.ContentBox.IsFocused);
        Assert.Equal((9_001, 9_001), (bar.ContentBox.Text!.Length, bar.ContentBox.SelectedText.Length));
    }

    [AvaloniaFact]
    public async Task ACellThatIsNotReadYetSaysSoUntilItIs()
    {
        using var fixture = new WindowFixture();
        using var rest = new ManualResetEventSlim();
        fixture.HoldBack(rest);
        var (window, cells, bar) = await OpenAsync(fixture, Formulas(1_000), isRead: false);
        GoTo(cells, "C900");
        Assert.Equal(("C900", string.Empty, Loading), (bar.NameBox.Text, bar.ContentBox.Text, AutomationProperties.GetHelpText(bar.ContentBox)));

        // The rows that arrive take nothing from who is typing.
        Press(window, PhysicalKey.F5);
        Type(window, "A9");
        rest.Set();
        await WaitAsync(() => bar.ContentBox.Text == "900");
        Assert.Equal(("A9", true, Editable), (bar.NameBox.Text, bar.NameBox.IsFocused, AutomationProperties.GetHelpText(bar.ContentBox)));
    }

    [AvaloniaFact]
    public async Task ACellBehindTheEndOfADamagedSheetCouldNotBeRead()
    {
        using var fixture = new WindowFixture();
        var (window, cells, bar) = await OpenAsync(fixture, Formulas(300, "<row r=\"301\"><c r=\"A301\" t=\"s\"><v>99</v></c></row>"), isRead: false);
        await WaitAsync(() => window.Host.IsOpen);
        window.Host.Close();
        Pump();
        GoTo(cells, "A400");
        Assert.Equal((string.Empty, "The content of this cell could not be read."), (bar.ContentBox.Text, AutomationProperties.GetHelpText(bar.ContentBox)));
        GoTo(cells, "A2");
        await WaitAsync(() => AutomationProperties.GetHelpText(bar.ContentBox) != Loading);
        Assert.Equal(cells.Scene!.Sheet.LoadedRows > 1 ? "=B2+1" : string.Empty, bar.ContentBox.Text);
    }

    [AvaloniaFact]
    public async Task ATextFileReadAgainShowsWhatTheCellHoldsNow()
    {
        using var fixture = new WindowFixture();
        var (window, cells, bar) = await OpenAsync(fixture, SampleFiles.Records(5), "a.csv");
        GoTo(cells, "A2");
        Assert.Equal(("A2", "1"), Shown(bar));
        var tab = window.Workspace.Active!;
        await tab.ReopenCsvAsync(tab.Session.Csv!.Options with { Separator = ',' });
        Pump();
        GoTo(cells, "A2");
        Assert.Equal(("A2", "1;n1"), Shown(bar));
    }

    [AvaloniaFact]
    public async Task ASheetWithoutCellsHasAnEmptyBarThatStillGoesPlaces()
    {
        using var fixture = new WindowFixture();
        var (window, cells, bar) = await OpenAsync(fixture, SampleFiles.WithChartSheet("visible"));
        window.Workspace.Active!.ShowSheet(Nth(1));
        Pump();
        Assert.Equal((string.Empty, string.Empty), Shown(bar));
        Press(window, PhysicalKey.F5);
        Type(window, "a!A2");
        Press(window, PhysicalKey.Enter);
        await WaitAsync(() => cells.Scene is not null);
        Assert.Equal(("A2", "2"), Shown(bar));
    }

    // ---- both ----

    [AvaloniaFact]
    public async Task AScreenReaderHearsTheNamesAndThatTheContentCanBeChanged()
    {
        using var fixture = new WindowFixture();
        var (_, _, bar) = await OpenAsync(fixture, Values());
        var (name, content) = (ControlAutomationPeer.CreatePeerForElement(bar.NameBox), ControlAutomationPeer.CreatePeerForElement(bar.ContentBox));
        Assert.Equal(("Name box", "Formula bar"), (name.GetName(), content.GetName()));
        Assert.Equal((false, false), (name.GetProvider<IValueProvider>()!.IsReadOnly, content.GetProvider<IValueProvider>()!.IsReadOnly));
        Assert.Equal("1234.56789", content.GetProvider<IValueProvider>()!.Value);
        Assert.Equal(Editable, content.GetHelpText());

        // Its text can be selected to be copied.
        bar.ContentBox.SelectAll();
        Assert.Equal("1234.56789", bar.ContentBox.SelectedText);
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task TheLongestAddressFitsAndTheContentTakesTheRest(string language)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var (window, cells, bar) = await OpenAsync(fixture, Values());
        window.Width = 800;
        GoTo(cells, "XFD1048576");
        Layout(window);
        var scroll = bar.NameBox.GetVisualDescendants().OfType<ScrollViewer>().Single();
        Assert.True(scroll.Extent.Width <= scroll.Viewport.Width, $"{scroll.Extent.Width} in {scroll.Viewport.Width}");
        Assert.True(bar.ContentBox.Bounds.Width > 500);
        Assert.Equal(34, bar.Bounds.Height);
    }

    private sealed class Undo(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
}
