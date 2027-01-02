using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Documents;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Bars;

/// <summary>What is said about a sheet that is not shown as the file has it.</summary>
public sealed class SheetNotesTests
{
    private const string RightToLeft = "<sheetViews><sheetView rightToLeft=\"1\" workbookViewId=\"0\"/></sheetViews>";
    private const string OneRow = "<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>";
    private const string OneRule = "1 color rule of this sheet is not applied.";
    private const string NotDrawn = "Parts of this sheet could not be drawn.";
    private const string LeftToRight = "This sheet runs from right to left. It is shown from left to right.";

    /// <summary>Icon sets that Sheets does not know.</summary>
    private static string Rules(int count) => "<conditionalFormatting sqref=\"A1:A9\">"
        + string.Concat(Enumerable.Range(1, count).Select(i => $"<cfRule type=\"iconSet\" priority=\"{i}\"><iconSet iconSet=\"None\"><cfvo type=\"num\" val=\"0\"/><cfvo type=\"num\" val=\"1\"/><cfvo type=\"num\" val=\"2\"/></iconSet></cfRule>"))
        + "</conditionalFormatting>";

    private static async Task<(SheetsWindow Window, SheetsTab Tab)> OpenAsync(WindowFixture fixture, XlsxBuilder workbook)
    {
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", workbook.Build()));
        var tab = window.Workspace.Active!;
        await WaitAsync(() => tab.Session.Outline.IsComplete && tab.View.Cells.Scene?.Sheet.IsComplete == true);
        Layout(window);
        return (window, tab);
    }

    private static string? Shown(SheetsTab tab) => tab.View.Notes is NotesBar { IsVisible: true } bar ? bar.Text : null;

    private static async Task DrawAsync(SheetsWindow window, SheetsTab tab)
    {
        var failures = tab.View.Cells.PaintGuard.Failures;
        tab.View.Cells.InvalidateVisual();
        Layout(window);
        window.CaptureRenderedFrame()?.Dispose();
        await Task.Delay(20, TestContext.Current.CancellationToken);
        Pump();
        Assert.True(tab.View.Cells.PaintGuard.Failures > failures);
    }

    [AvaloniaTheory]
    [InlineData("en", 1, OneRule)]
    [InlineData("en", 3, "3 color rules of this sheet are not applied.")]
    [InlineData("de", 1, "1 Farbregel dieses Blatts wird nicht angewendet.")]
    [InlineData("de", 3, "3 Farbregeln dieses Blatts werden nicht angewendet.")]
    public async Task ASkippedRuleIsSaidOnce(string language, int rules, string expected)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, new XlsxBuilder().Sheet(OneRow, after: Rules(rules)).Sheet(OneRow, after: Rules(1)).Sheet(OneRow));
        Assert.Equal(expected, Shown(tab));
        var bar = (NotesBar)tab.View.Notes!;
        Assert.True(tab.View.Cells.IsFocused);

        bar.CloseButton.Focus();
        Click(bar.CloseButton);
        Layout(window);
        Assert.Null(Shown(tab));
        Assert.True(tab.View.Cells.IsFocused);

        // Another sheet has its own, and coming back says nothing twice.
        tab.ShowSheet(Nth(2));
        Assert.Null(Shown(tab));
        tab.ShowSheet(Nth(1));
        Assert.NotNull(Shown(tab));
        Assert.Same(bar, tab.View.Notes);
        tab.ShowSheet(Nth(0));
        Layout(window);
        window.CaptureRenderedFrame()?.Dispose();
        Pump();
        Assert.Null(Shown(tab));
        tab.ShowSheet(Nth(1));
        Assert.NotNull(Shown(tab));
    }

    [AvaloniaFact]
    public async Task ASheetFromRightToLeftIsSaid()
    {
        using var fixture = new WindowFixture();
        var (_, tab) = await OpenAsync(fixture, new XlsxBuilder().Sheet(OneRow, before: RightToLeft, after: Rules(1)));
        Assert.Equal($"{OneRule} {LeftToRight}", Shown(tab));
    }

    [AvaloniaFact]
    public async Task ANoteIsReadOutOnceWhenItAppears()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, new XlsxBuilder().Sheet(OneRow, before: RightToLeft).Sheet(OneRow, after: Rules(1)).Sheet(OneRow));
        var bar = (NotesBar)tab.View.Notes!;
        Assert.Equal((LeftToRight, 1), (bar.Announcer.Last, bar.Announcer.Count));

        // One that joins is said alone.
        var painter = tab.View.Cells.PaintGuard.Painter;
        tab.View.Cells.PaintGuard.Painter = static (_, _, _) => throw new InvalidOperationException();
        await DrawAsync(window, tab);
        // Only this sheet fails: a painter that kept throwing gives the next sheet a note of its own whenever a frame of it is drawn.
        tab.View.Cells.PaintGuard.Painter = painter;
        Assert.Equal((NotDrawn, 2), (bar.Announcer.Last, bar.Announcer.Count));

        // What stood already is not said again, neither with its sheet nor with its tab.
        tab.ShowSheet(Nth(2));
        tab.ShowSheet(Nth(0));
        await window.OpenFilesAsync([fixture.NewFile("b.xlsx")]);
        Layout(window);
        window.Workspace.Select(tab);
        Layout(window);
        Assert.NotNull(Shown(tab));
        Assert.Equal(2, bar.Announcer.Count);

        // In a tab that is not shown nobody would hear it, so it waits.
        window.Workspace.Select(window.Workspace.Tabs[1]);
        Layout(window);
        tab.ShowSheet(Nth(1));
        Assert.Equal(2, bar.Announcer.Count);
        window.Workspace.Select(tab);
        Layout(window);
        Assert.Equal(3, bar.Announcer.Count);
        Assert.StartsWith(OneRule, bar.Announcer.Last, StringComparison.Ordinal);

        window.Workspace.Close(tab);
        bar.Announcer.Say("after");
        Assert.StartsWith(OneRule, bar.Announcer.Last, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task AFrameThatCannotBePaintedIsSaidOnce()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, new XlsxBuilder().Sheet(OneRow, before: RightToLeft).Sheet(OneRow));
        window.CaptureRenderedFrame()?.Dispose();
        Click(((NotesBar)tab.View.Notes!).CloseButton);
        Assert.Null(Shown(tab));

        // One that was not said before opens the bar again, alone.
        var cells = tab.View.Cells;
        var painter = cells.PaintGuard.Painter;
        cells.PaintGuard.Painter = static (_, _, _) => throw new InvalidOperationException();
        await DrawAsync(window, tab);
        Assert.Equal(NotDrawn, Shown(tab));
        Click(((NotesBar)tab.View.Notes!).CloseButton);
        await DrawAsync(window, tab);
        Assert.Null(Shown(tab));

        // The sheet beside it was painted.
        cells.PaintGuard.Painter = painter;
        tab.ShowSheet(Nth(1));
        Layout(window);
        window.CaptureRenderedFrame()?.Dispose();
        Pump();
        Assert.Null(Shown(tab));
        cells.PaintGuard.Painter = static (_, _, _) => throw new InvalidOperationException();
        await DrawAsync(window, tab);
        Assert.Equal(NotDrawn, Shown(tab));
    }

    [AvaloniaFact]
    public async Task ASheetThatEndsEarlySaysSoAndTheOthersDoNot()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.BrokenBehind(1_000, -300)));
        var tab = window.Workspace.Active!;
        await WaitAsync(() => window.Host.IsOpen && tab.Session.Scene(Nth(1))?.Sheet.IsComplete == true);
        Assert.Equal("The rest of this sheet could not be read, so rows are missing.", Shown(tab));
        tab.ShowSheet(Nth(1));
        Assert.Null(Shown(tab));
    }

    // Its cells have no rows at all, and the words in their place say why.
    [AvaloniaFact]
    public async Task ASheetOfWhichNothingWasReadHasNoNote()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.BrokenBehind(-3, 0)));
        var tab = window.Workspace.Active!;
        await WaitAsync(() => tab.Session.FailureOf(Nth(1)) is not null);
        tab.ShowSheet(Nth(1));
        Pump();
        Assert.Equal(SheetsStrings.SheetNotRead, tab.View.Statement);
        Assert.Null(tab.View.Notes);
    }

    [AvaloniaFact]
    public async Task ASheetWithNothingToSayHasNoBar()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, new XlsxBuilder().Sheet(OneRow));
        window.CaptureRenderedFrame()?.Dispose();
        Pump();
        Assert.Null(tab.View.Notes);
        var scene = tab.Session.Scene(Nth(0))!;
        Assert.Empty(SheetNotes.Of(tab.Session.Outline.Sheets[0], scene));
        Assert.Equal(
            [SheetNoteKind.NotDrawn, SheetNoteKind.RowsMissing],
            SheetNotes.Of(tab.Session.Outline.Sheets[0], scene, isDrawnInPart: true, isLost: true).Select(n => n.Kind));
    }
}
