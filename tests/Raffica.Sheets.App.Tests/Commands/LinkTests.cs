using System.Security;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Commands;

/// <summary>Links of cells, and the commands that act on the cells.</summary>
public sealed class LinkTests
{
    private const string LinkType = XlsxBuilder.Rel + "/hyperlink";

    /// <summary>
    /// Sheet1 has 1,000 rows with a link in B2, Sheet2 has 1,000 rows, the sheet "It's" two and "Secret" is hidden. The names are Rate (Sheet2!$C$900) and Total (a formula).
    /// </summary>
    private static byte[] WithLink(string? target, string? location = null)
    {
        var id = target is null ? null : " r:id=\"rIdLink\"";
        var place = location is null ? null : $" location=\"{SecurityElement.Escape(location)}\"";
        var builder = new XlsxBuilder()
            .Sheet(Rows(1_000), after: $"<hyperlinks><hyperlink ref=\"B2\"{id}{place}/></hyperlinks>")
            .Sheet(Rows(1_000))
            .Sheet(Rows(2), name: "It's")
            .Sheet(Rows(2), name: "Secret", state: "hidden")
            .Workbook(after: "<definedNames><definedName name=\"Rate\">Sheet2!$C$900</definedName><definedName name=\"Total\">SUM(Sheet2!$A$1:$A$9)</definedName></definedNames>");
        if (target is not null)
        {
            var link = $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rIdLink\" Type=\"{LinkType}\" Target=\"{SecurityElement.Escape(target)}\" TargetMode=\"External\"/></Relationships>";
            builder.Entry("xl/worksheets/_rels/sheet1.xml.rels", System.Text.Encoding.UTF8.GetBytes(link));
        }

        return builder.Build();
    }

    private static string Rows(int count) => string.Concat(Enumerable.Range(1, count).Select(i => $"<row r=\"{i}\"><c r=\"A{i}\"><v>{i}</v></c></row>"));

    private static async Task<(SheetsWindow Window, GridView Cells)> OpenAsync(WindowFixture fixture, byte[] workbook)
    {
        var window = await fixture.ShowWithAsync(fixture.NewFile("links.xlsx", workbook));
        var cells = window.Workspace.Active!.View.Cells;
        cells.MacOsKeys = false;
        await WaitAsync(() => cells.Scene!.Sheet.IsComplete);
        Layout(window);
        window.CaptureRenderedFrame()?.Dispose();
        return (window, cells);
    }

    // B2, whose column begins behind the row numbers.
    private static Point LinkIn(GridView cells, SheetsWindow window) => cells.TranslatePoint(new Point(130, 50), window)!.Value;

    private static void Click(SheetsWindow window, Point point, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.MouseDown(point, MouseButton.Left, modifiers);
        window.MouseUp(point, MouseButton.Left, modifiers);
        Pump();
    }

    private static CommandDefinition CommandOf(SheetsWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    private static CellRef Cell(string text) => CellRef.TryParse(text, out var cell) ? cell : throw new ArgumentException("Not a cell.", nameof(text));

    private static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("Not a range.", nameof(text));

    // ---- a click ----

    [AvaloniaFact]
    public async Task APlainClickOnALinkOnlySelects()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, WithLink("https://example.org/a"));
        window.Bar.Search.FocusAndSelect();
        Assert.False(cells.IsKeyboardFocusWithin);
        Click(window, LinkIn(cells, window));
        Assert.True(cells.IsKeyboardFocusWithin);
        Assert.Equal((Cell("B2"), false, null), (cells.Position.Selection.Active, window.Host.IsOpen, window.Status.Message));
        Assert.Empty(fixture.Addresses);
    }

    [AvaloniaTheory]
    [InlineData("https://example.org/a?b=c", null, "https://example.org/a?b=c")]
    [InlineData("https://example.org/a", "part2", "https://example.org/a#part2")]
    [InlineData("https://example.org/a", "part two", "https://example.org/a")]
    [InlineData("mailto:somebody@example.org", null, "mailto:somebody@example.org")]
    public async Task AControlClickAsksWithTheAddress(string target, string? location, string address)
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, WithLink(target, location));
        Click(window, LinkIn(cells, window), RawInputModifiers.Control);
        var card = Card(window);
        Assert.Equal(address, Named<TextBlock>(card, "PART_Address").Text);
        Assert.Empty(fixture.Addresses);
        Press(window, PhysicalKey.Escape);
        Assert.Equal((false, 0), (window.Host.IsOpen, fixture.Addresses.Count));

        // A click elsewhere between them, or the test is fast enough for a double click.
        Click(window, LinkIn(cells, window) + new Point(0, 100));
        Click(window, LinkIn(cells, window), RawInputModifiers.Control);
        var open = Named<Button>(Card(window), "PART_Open");
        await WaitAsync(() => open.IsEnabled);
        Assert.Empty(fixture.Addresses);
        WindowFixture.Click(open);
        await WaitAsync(() => fixture.Addresses.Count > 0);
        Assert.Equal(address, Assert.Single(fixture.Addresses).OriginalString);
        Layout(window);
        Assert.True(cells.IsKeyboardFocusWithin);
    }

    [AvaloniaTheory]
    [InlineData("file:///C:/Windows/notepad.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("C:\\Windows\\notepad.exe")]
    [InlineData("other.xlsx")]
    [InlineData("\\\\server\\share\\a.xlsx")]
    [InlineData("ms-excel:ofe|u|https://example.org/a.xlsx")]
    [InlineData("")]
    public async Task ALinkThatIsNoWebOrMailAddressIsRefusedWithAReason(string target)
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, WithLink(target));
        Click(window, LinkIn(cells, window), RawInputModifiers.Control);
        Assert.Equal(("Sheets opens web and mail addresses only. This link was not opened.", false), (window.Status.Message, window.Host.IsOpen));
        Assert.Empty(fixture.Addresses);

        // The reason is about this click and goes with the next move.
        Press(window, PhysicalKey.ArrowDown);
        Assert.Null(window.Status.Message);
    }

    // ---- places of the workbook ----

    [AvaloniaTheory]
    [InlineData(null, "Sheet2!A500", 1, "A500")]
    [InlineData(null, "'It''s'!$A$1:$B$2", 2, "A1:B2")]
    [InlineData(null, "C700:D701", 0, "C700:D701")]
    [InlineData(null, "rate", 1, "C900")]
    [InlineData("#Sheet2!B3", null, 1, "B3")]
    [InlineData("", "Sheet2!B3", 1, "B3")]
    public async Task ALinkInsideTheWorkbookGoesThere(string? target, string? location, int sheet, string range)
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, WithLink(target, location));
        Click(window, LinkIn(cells, window), RawInputModifiers.Control);
        Assert.Equal((Nth(sheet), false, null), (window.Workspace.Active!.ActiveSheet, window.Host.IsOpen, window.Status.Message));
        await WaitAsync(() => cells.Scene is not null);
        Assert.Equal(Range(range), cells.Position.Selection.Primary);
        Layout(window);
        window.CaptureRenderedFrame()?.Dispose();
        Assert.False(cells.LastFrame!.ActiveRect.IsEmpty);
        Assert.Empty(fixture.Addresses);
    }

    // The second press lands on the place that the first one went to.
    [AvaloniaFact]
    public async Task ADoubleClickFollowsALinkOnce()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, WithLink(null, "C700:D701"));
        Click(window, LinkIn(cells, window), RawInputModifiers.Control);
        Click(window, LinkIn(cells, window), RawInputModifiers.Control);
        Assert.Equal((Range("C700:D701"), 0), (cells.Position.Selection.Primary, cells.Position.Selection.Others.Count));
        window.MouseDown(LinkIn(cells, window), MouseButton.Left);
        Assert.False(cells.IsDragging);
        window.MouseUp(LinkIn(cells, window), MouseButton.Left);

        // Another click elsewhere is one of its own.
        var elsewhere = LinkIn(cells, window) + new Point(0, 100);
        Click(window, elsewhere);
        Assert.NotEqual(Range("C700:D701"), cells.Position.Selection.Primary);
    }

    [AvaloniaTheory]
    [InlineData("Missing!A1", "The place this link goes to was not found.")]
    [InlineData("Total", "The place this link goes to was not found.")]
    [InlineData("A0", "The place this link goes to was not found.")]
    [InlineData("Secret!A1", "That sheet is hidden, so it is not shown.")]
    public async Task APlaceThatCannotBeShownHasAReason(string location, string reason)
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, WithLink(null, location));
        var before = cells.Position.Selection;
        Click(window, LinkIn(cells, window), RawInputModifiers.Control);
        Assert.Equal((Nth(0), reason), (window.Workspace.Active!.ActiveSheet, window.Status.Message));
        Assert.Same(before, cells.Position.Selection);
    }

    [AvaloniaFact]
    public async Task APlaceOnASheetThatIsNotReadYetIsShownWhenItIs()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(step => step.Sheet == Nth(1) ? rest : null);
        var (window, cells) = await OpenAsync(fixture, WithLink(null, "Sheet2!B800"));
        Click(window, LinkIn(cells, window), RawInputModifiers.Control);
        Assert.Equal((Nth(1), null), (window.Workspace.Active!.ActiveSheet, cells.Scene));
        rest.Set();
        await WaitAsync(() => cells.Scene?.Sheet.IsComplete == true);
        window.CaptureRenderedFrame()?.Dispose();
        Assert.Equal((Cell("B800"), false), (cells.Position.Selection.Active, cells.LastFrame!.ActiveRect.IsEmpty));
    }

    // ---- the command ----

    [AvaloniaFact]
    public async Task OpenLinkSaysWhyItIsOff()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(rest);
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", WithLink("https://example.org/")));
        var (cells, command) = (window.Workspace.Active!.View.Cells, CommandOf(window, SheetsCommandIds.OpenLink));
        cells.MacOsKeys = false;
        cells.GoTo(Range("B2"));
        window.CaptureRenderedFrame()?.Dispose();
        Assert.Equal((false, "The links are there once the sheet has been read to its end."), (command.IsEnabled, command.DisabledReason!()));

        // Until then a click with the key only selects.
        Click(window, LinkIn(cells, window), RawInputModifiers.Control);
        Assert.Equal((false, Cell("B2")), (window.Host.IsOpen, cells.Position.Selection.Active));

        var button = window.Ribbon.Band.GetVisualDescendants().OfType<RibbonButton>().Single(b => b.Definition.Id == SheetsCommandIds.OpenLink);
        Assert.False(button.IsEffectivelyEnabled);
        rest.Set();
        await WaitAsync(() => cells.Scene!.Sheet.IsComplete);
        Assert.Equal((true, null), (command.IsEnabled, command.DisabledReason!()));
        Assert.True(button.IsEffectivelyEnabled);

        // The button follows the cell.
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal((false, "There is no link in this cell."), (button.IsEffectivelyEnabled, command.DisabledReason!()));
        Press(window, PhysicalKey.ArrowUp);
        Assert.True(button.IsEffectivelyEnabled);

        window.RunCommand(SheetsCommandIds.OpenLink);
        Assert.Equal("https://example.org/", Named<TextBlock>(Card(window), "PART_Address").Text);
        Press(window, PhysicalKey.Escape);
        window.ChooseFromSearch(command);
        Assert.Equal("https://example.org/", Named<TextBlock>(Card(window), "PART_Address").Text);
        Press(window, PhysicalKey.Escape);
        Assert.Empty(fixture.Addresses);
    }

    [AvaloniaFact]
    public async Task TheCommandsOfTheCellsSayWhyTheyAreOff()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(
            fixture.NewFile("none.xlsx", SampleFiles.WithChartSheet("hidden")),
            fixture.NewFile("chart.xlsx", SampleFiles.WithChartSheet("visible")),
            fixture.NewFile("broken.xlsx", SampleFiles.BrokenBehind(-3, 0, 300)));
        foreach (var id in new[] { SheetsCommandIds.SelectAll, SheetsCommandIds.OpenLink })
        {
            var command = CommandOf(window, id);
            window.Workspace.Select(window.Workspace.Tabs[0]);
            Assert.Equal((false, "This workbook has no sheet of cells to show."), (command.IsEnabled, command.DisabledReason!()));
            window.Workspace.Select(window.Workspace.Tabs[1]);
            window.Workspace.Active!.ShowSheet(Nth(1));
            Assert.Equal((false, "Charts are not shown yet."), (command.IsEnabled, command.DisabledReason!()));
            window.Workspace.Select(window.Workspace.Tabs[2]);
            window.Workspace.Active!.ShowSheet(Nth(1));
            await WaitAsync(() => window.Workspace.Active.Session.FailureOf(Nth(1)) is not null);
            Pump();
            Assert.Equal((false, "This sheet could not be read."), (command.IsEnabled, command.DisabledReason!()));
        }
    }

    [AvaloniaFact]
    public async Task ASheetThatWasNotReadToItsEndHasNoLinks()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("broken.xlsx", SampleFiles.BrokenBehind(1_000)));
        await WaitAsync(() => window.Host.IsOpen);
        Press(window, PhysicalKey.Escape);
        Assert.Equal("The sheet could not be read to its end, so its links are missing.", CommandOf(window, SheetsCommandIds.OpenLink).DisabledReason!());
        Assert.Null(CommandOf(window, SheetsCommandIds.SelectAll).DisabledReason!());
    }

    [AvaloniaFact]
    public async Task SelectAllIsTheSameFromEverywhere()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, WithLink(null, "A1"));
        var all = CommandOf(window, SheetsCommandIds.SelectAll);
        var command = Application.Current!.PlatformSettings!.HotkeyConfiguration.CommandModifiers == KeyModifiers.Meta ? RawInputModifiers.Meta : RawInputModifiers.Control;
        foreach (var way in new Action[]
        {
            () => Press(window, PhysicalKey.A, command),
            () => window.RunCommand(SheetsCommandIds.SelectAll),
            () => all.Run!(),
            () => window.ChooseFromSearch(all),
        })
        {
            cells.GoTo(Range("A5"));
            way();
            Assert.Equal(Range("A1:A1000"), cells.Position.Selection.Primary);
            way();
            Assert.Equal(new CellRange(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1)), cells.Position.Selection.Primary);
        }

        // On Start it comes back to the workbook first, whose cells have the keyboard then.
        window.ShowStart();
        window.RunCommand(SheetsCommandIds.SelectAll);
        Layout(window);
        Assert.Equal((false, true), (window.IsStartShown, cells.IsKeyboardFocusWithin));
    }

    // ---- the command search ----

    // The arrow keys and Page Down belong to the cells again once a command was chosen: the user searched for it from there.
    [AvaloniaFact]
    public async Task ACommandOfTheSearchGivesTheKeyboardBackToTheCells()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, WithLink("https://example.org/"));
        window.Bar.Search.FocusAndSelect();
        window.ChooseFromSearch(CommandOf(window, SheetsCommandIds.SelectAll));
        Layout(window);
        Assert.True(cells.IsKeyboardFocusWithin);
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal(Cell("A2"), cells.Position.Selection.Active);

        // From Start the workbook comes back first.
        window.ShowStart();
        Layout(window);
        window.Bar.Search.FocusAndSelect();
        window.ChooseFromSearch(CommandOf(window, SheetsCommandIds.ZoomIn));
        Layout(window);
        Assert.Equal((false, true), (window.IsStartShown, cells.IsKeyboardFocusWithin));
    }

    [AvaloniaFact]
    public async Task ACardOpenedFromTheSearchGivesTheKeyboardBackToTheCells()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, WithLink("https://example.org/"));
        cells.GoTo(Range("B2"));
        foreach (var id in new[] { SheetsCommandIds.OpenLink, SheetsCommandIds.About })
        {
            window.Bar.Search.FocusAndSelect();
            window.ChooseFromSearch(id == SheetsCommandIds.About ? window.Start.AboutCommand! : CommandOf(window, id));
            Layout(window);
            _ = Card(window);
            Press(window, PhysicalKey.Escape);
            Layout(window);
            Assert.Equal((false, true), (window.Host.IsOpen, cells.IsKeyboardFocusWithin));
        }
    }

    // Nothing of the workbook happens for a command that is off or one of the window on Start, so the keyboard stays where it is.
    [AvaloniaFact]
    public async Task TheSearchKeepsTheKeyboardWhenTheCellsAreNotMeant()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, WithLink(null, "A1"));
        cells.GoTo(Range("A5"));
        window.Bar.Search.FocusAndSelect();
        window.ChooseFromSearch(CommandOf(window, SheetsCommandIds.OpenLink));
        Layout(window);
        Assert.True(window.Bar.Search.IsKeyboardFocusWithin);

        window.ShowStart();
        Layout(window);
        window.Bar.Search.FocusAndSelect();
        window.ChooseFromSearch(window.Start.AboutCommand!);
        Layout(window);
        Assert.Equal((true, true), (window.IsStartShown, window.Host.IsOpen));
        Press(window, PhysicalKey.Escape);
        Layout(window);
        Assert.Equal((true, false), (window.IsStartShown, cells.IsKeyboardFocusWithin));
    }

    // The search field is a text box and keeps the keyboard when a document arrives, so it must not have it any more by then.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileOpenedFromTheSearchOnStartGetsTheKeyboard(bool hasDocument)
    {
        using var fixture = new WindowFixture();
        var window = hasDocument ? await fixture.ShowWithAsync(fixture.NewFile("before.xlsx")) : fixture.Show();
        window.ShowStart();
        Layout(window);
        var file = fixture.NewFile("links.xlsx", WithLink(null, "A1"));
        var picked = new TaskCompletionSource<IReadOnlyList<string>>();
        window.FilePicker = _ => picked.Task;
        window.Bar.Search.FocusAndSelect();
        window.ChooseFromSearch(CommandOf(window, SheetsCommandIds.Open));
        Layout(window);
        picked.SetResult([file]);
        await WaitAsync(() => window.Workspace.Active?.Path == file);
        var cells = window.Workspace.Active!.View.Cells;
        await WaitAsync(() => cells.Scene?.Sheet.IsComplete == true);
        Layout(window);
        Pump();
        Assert.Equal((false, true), (window.IsStartShown, cells.IsKeyboardFocusWithin));
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal(Cell("A2"), cells.Position.Selection.Active);
    }

    [AvaloniaTheory]
    [InlineData(SheetsCommandIds.Open)]
    [InlineData(SheetsCommandIds.Settings)]
    [InlineData(SheetsCommandIds.About)]
    public void WhatIsCancelledOnStartLeavesTheKeyboardThere(string id)
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.FilePicker = _ => Task.FromResult<IReadOnlyList<string>>([]);
        window.Bar.Search.FocusAndSelect();
        window.ChooseFromSearch(CommandOf(window, id));
        Layout(window);
        Assert.Equal(id != SheetsCommandIds.Open, window.Host.IsOpen);
        if (window.Host.IsOpen)
        {
            Press(window, PhysicalKey.Escape);
            Layout(window);
        }

        Assert.Equal((true, false), (window.IsStartShown, window.Host.IsOpen));
        Assert.True(window.Start.IsKeyboardFocusWithin);
    }

    // They take the keyboard after the cells got it.
    [AvaloniaFact]
    public async Task GoToCellAndTheNavigatorTakeTheKeyboardFromTheSearch()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, WithLink(null, "A1"));
        Choose(SheetsCommandIds.GoTo);
        Assert.Same(((Raffica.Sheets.Bars.FormulaBar)window.Workspace.Active!.View.FormulaBar!).NameBox, window.FocusManager!.GetFocusedElement());

        Choose(SheetsCommandIds.Navigator);
        Assert.Equal((true, true), (window.NavigatorHost.IsOpen, window.NavigatorHost.IsKeyboardFocusWithin));

        // Closed the same way it gives the keyboard to the cells.
        Choose(SheetsCommandIds.Navigator);
        Assert.Equal((false, true), (window.NavigatorHost.IsOpen, cells.IsKeyboardFocusWithin));

        void Choose(string id)
        {
            window.Bar.Search.FocusAndSelect();
            window.ChooseFromSearch(CommandOf(window, id));
            Layout(window);
        }
    }

    // ---- the keys of the window ----

    [AvaloniaFact]
    public async Task TheGridLeavesTheKeysOfTheWindowAlone()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx"), fixture.NewFile("b.xlsx"));
        var (first, second) = (window.Workspace.Tabs[0], window.Workspace.Tabs[1]);
        Assert.Same(second, window.Workspace.Active);
        Layout(window);
        Press(window, PhysicalKey.Tab, RawInputModifiers.Control);
        Assert.Same(first, window.Workspace.Active);
        Layout(window);
        Assert.True(first.View.Cells.IsKeyboardFocusWithin);
        Press(window, PhysicalKey.Tab);
        Assert.Equal((Cell("B1"), true), (first.View.Cells.Position.Selection.Active, first.View.Cells.IsKeyboardFocusWithin));
        Press(window, PhysicalKey.F6);
        Layout(window);
        Assert.False(first.View.Cells.IsKeyboardFocusWithin);
    }

    // AltGr with a letter types a character, also with the letter of a command.
    [AvaloniaFact]
    public async Task AltGrRunsNoCommandOfTheWindow()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, WithLink(null, "A1"));
        cells.GoTo(Range("A5"));
        var before = cells.Position.Selection;
        foreach (var modifier in new[] { RawInputModifiers.Control, RawInputModifiers.Meta })
        {
            Press(window, PhysicalKey.A, modifier | RawInputModifiers.Alt);
        }

        Assert.Same(before, cells.Position.Selection);
    }

    // The table of the grid and the catalog of the window never want the same key.
    [Fact]
    public void NoKeyOfTheGridIsAKeyOfACommand()
    {
        foreach (var mac in new[] { false, true })
        {
            foreach (var key in Enum.GetValues<Key>())
            {
                for (var modifiers = 0; modifiers < 16; modifiers++)
                {
                    Assert.True(
                        GridKeys.For(key, (KeyModifiers)modifiers, mac) is null || SheetsCommandCatalog.Find(key, (KeyModifiers)modifiers, mac ? KeyModifiers.Meta : KeyModifiers.Control) is null,
                        $"{(KeyModifiers)modifiers}+{key}");
                }
            }
        }
    }

    [AvaloniaFact]
    public async Task StartupLooksForNoLink()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, WithLink("https://example.org/"));
        Assert.Equal((0, false, null), (cells.LinkLookups, cells.IsDragScrolling, window.Status.Message));
    }
}
