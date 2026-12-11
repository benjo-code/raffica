using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

public sealed class AppFrameLayoutTests
{
    private static Border Block(double height = 10) => new() { Height = height };

    private static (Window Window, AppFrame Frame, Border Title, Border Tabs, Border Band, Border Doc, Border Status) Show(bool compact = false)
    {
        var title = Block();
        var tabs = Block();
        var band = Block();
        var doc = new Border();
        var status = Block();
        var frame = new AppFrame
        {
            TitleBar = title,
            TabRow = tabs,
            Band = band,
            Document = doc,
            StatusBar = status,
            IsCompact = compact,
        };
        var window = ControlHarness.Show(frame, ThemeMode.Light);
        return (window, frame, title, tabs, band, doc, status);
    }

    [AvaloniaFact]
    public void RowsHaveTheSpecHeights()
    {
        var (_, frame, title, tabs, _, doc, status) = Show();

        Assert.Equal(36, Row(title).Height, 0.01);
        Assert.Equal(32, Row(tabs).Height, 0.01);
        Assert.Equal(92, ControlHarness.Part<Border>(frame, "PART_BandRow").Bounds.Height, 0.01);
        Assert.Equal(30, Row(status).Height, 0.01);
        Assert.Equal(320 - 36 - 32 - 92 - 6 - 30, doc.Bounds.Height, 0.01);
        Assert.Equal(320, frame.Bounds.Height, 0.01);

        frame.IsCompact = true;
        ControlHarness.Settle((Window)TopLevel.GetTopLevel(frame)!);
        Assert.Equal(40, ControlHarness.Part<Border>(frame, "PART_BandRow").Bounds.Height, 0.01);
    }

    [AvaloniaFact]
    public void TheChromeAboveTheDocumentIs166()
    {
        // B1 spec 4.3: title bar 36, tab row 32, the band sheet 92 (with its edge) and the 6 px of board between the band and the document.
        var (window, frame, _, _, _, doc, _) = Show();
        var sheet = ControlHarness.Part<Border>(frame, "PART_BandRow");

        Assert.Equal(166, doc.TranslatePoint(default, window)!.Value.Y, 0.01);
        Assert.Equal(6, sheet.TranslatePoint(default, window)!.Value.X, 0.01);
        Assert.Equal(480 - 12, sheet.Bounds.Width, 0.01);
        Assert.Equal(sheet.TranslatePoint(new Point(0, sheet.Bounds.Height), window)!.Value.Y + 6, doc.TranslatePoint(default, window)!.Value.Y, 0.01);
        Assert.Equal(0, doc.TranslatePoint(default, window)!.Value.X, 0.01);
        Assert.Equal(480, doc.Bounds.Width, 0.01);
    }

    [AvaloniaFact]
    public void NoLineSeparatesTheTitleBarFromTheTabRow()
    {
        // B1: the title bar and the tab row are both the board (the boards draw no line between them); the 1 px rule under the title bar was D's.
        var (_, frame, title, _, _, _, _) = Show();
        var row = ControlHarness.Part<Border>(frame, "PART_TitleBarRow");

        var drawn = ControlHarness.Descendants(row).OfType<Border>().Where(b => !ReferenceEquals(b, row) && !ReferenceEquals(b, title) && !title.IsVisualAncestorOf(b)).ToList();
        Assert.Empty(drawn);
        Assert.Equal(36, row.Bounds.Height, 0.01);
    }

    [AvaloniaFact]
    public void NotificationAndStatusCollapseWhenNull()
    {
        var (window, frame, _, _, _, doc, status) = Show();
        Assert.Equal(320 - 36 - 32 - 92 - 6 - 30, doc.Bounds.Height, 0.01);

        frame.StatusBar = null;
        ControlHarness.Settle(window);
        Assert.Equal(320 - 36 - 32 - 92 - 6, doc.Bounds.Height, 0.01);

        var note = Block(40);
        frame.Notification = note;
        ControlHarness.Settle(window);
        Assert.Equal(320 - 36 - 32 - 92 - 6 - 40, doc.Bounds.Height, 0.01);

        frame.Notification = null;
        frame.StatusBar = status;
        ControlHarness.Settle(window);
        Assert.Equal(320 - 36 - 32 - 92 - 6 - 30, doc.Bounds.Height, 0.01);
    }

    [AvaloniaFact]
    public void TabRowAndBandCollapseWhenNullAndTheTitleBarKeepsItsRow()
    {
        var (window, frame, _, tabs, band, doc, _) = Show();

        frame.TabRow = null;
        frame.Band = null;
        ControlHarness.Settle(window);

        // The start view of an app has no tab row and no band: the document row starts right under the 36 px title bar.
        Assert.Equal(36, doc.TranslatePoint(new Point(0, 0), window)!.Value.Y, 0.01);
        Assert.Equal(320 - 36 - 30, doc.Bounds.Height, 0.01);

        frame.TabRow = tabs;
        frame.Band = band;
        ControlHarness.Settle(window);
        Assert.Equal(36 + 32 + 92 + 6, doc.TranslatePoint(new Point(0, 0), window)!.Value.Y, 0.01);
    }

    [AvaloniaFact]
    public void TabsOnlyHidesTheBandRowAndAPeekLaysItOverTheDocument()
    {
        var (window, frame, _, _, band, doc, _) = Show();
        var bandRow = ControlHarness.Part<Border>(frame, "PART_BandRow");
        var tabRow = ControlHarness.Part<Border>(frame, "PART_TabRowRow");
        Assert.True(tabRow.ZIndex > bandRow.ZIndex, "the tab row is drawn above the band row");

        frame.IsTabsOnly = true;
        ControlHarness.Settle(window);
        Assert.False(bandRow.IsEffectivelyVisible);
        Assert.Equal(36 + 32, doc.TranslatePoint(default, window)!.Value.Y, 0.01);
        Assert.Equal(320 - 36 - 32 - 30, doc.Bounds.Height, 0.01);

        frame.IsBandPeeking = true;
        ControlHarness.Settle(window);
        Assert.True(bandRow.IsEffectivelyVisible);
        Assert.Equal(36 + 32, bandRow.TranslatePoint(default, window)!.Value.Y, 0.01);
        Assert.Equal(92, bandRow.Bounds.Height, 0.01);
        Assert.Equal(36 + 32, doc.TranslatePoint(default, window)!.Value.Y, 0.01);
        Assert.Equal(320 - 36 - 32 - 30, doc.Bounds.Height, 0.01);
        Assert.True(bandRow.ZIndex > ControlHarness.Part<ContentPresenter>(frame, "PART_Document").ZIndex, "the peeking band lies over the document");
        Assert.True(tabRow.ZIndex > bandRow.ZIndex, "the tab row stays above the peeking band");
        Assert.True(band.IsEffectivelyVisible);

        frame.IsCompact = true;
        ControlHarness.Settle(window);
        Assert.Equal(40, bandRow.Bounds.Height, 0.01);

        frame.IsBandPeeking = false;
        frame.IsTabsOnly = false;
        frame.IsCompact = false;
        ControlHarness.Settle(window);
        Assert.True(bandRow.IsEffectivelyVisible);
        Assert.Equal(36 + 32 + 92 + 6, doc.TranslatePoint(default, window)!.Value.Y, 0.01);
    }

    [AvaloniaFact]
    public void AClosedPaneCollapsesItsSlotAndItsRule()
    {
        var left = new Pane { Title = "Navigation", Width = 100, Content = new Border() };
        var right = new Pane { Title = "Comments", Width = 120, Content = new Border() };
        var frame = new AppFrame { TitleBar = Block(), Document = new Border(), LeftPane = left, RightPane = right };
        var window = ControlHarness.Show(frame, ThemeMode.Light);
        var document = ControlHarness.Part<Control>(frame, "PART_Document");
        var leftSlot = ControlHarness.Part<Control>(frame, "PART_LeftPaneRow");
        var rightSlot = ControlHarness.Part<Control>(frame, "PART_RightPaneRow");
        Assert.True(leftSlot.IsVisible && rightSlot.IsVisible);
        Assert.Equal(480 - leftSlot.Bounds.Width - rightSlot.Bounds.Width, document.Bounds.Width, 0.01);

        left.IsOpen = false;
        right.IsOpen = false;
        ControlHarness.Settle(window);

        Assert.False(leftSlot.IsVisible);
        Assert.False(rightSlot.IsVisible);
        Assert.Equal(0, document.Bounds.X, 0.01);
        Assert.Equal(480, document.Bounds.Width, 0.01);

        left.IsOpen = true;
        ControlHarness.Settle(window);
        Assert.True(leftSlot.IsVisible);
        Assert.Equal(leftSlot.Bounds.Width, document.Bounds.X, 0.01);

        // Taking a pane out of the slot, and putting a new one in, follows the same rule.
        frame.LeftPane = null;
        ControlHarness.Settle(window);
        Assert.False(leftSlot.IsVisible);
        var other = new Pane { Title = "Other", Width = 80, Content = new Border(), IsOpen = false };
        frame.LeftPane = other;
        ControlHarness.Settle(window);
        Assert.False(leftSlot.IsVisible);
        other.IsOpen = true;
        ControlHarness.Settle(window);
        Assert.True(leftSlot.IsVisible);
    }

    // The height of the grid row that holds the control (the row, not the control: a control may be smaller than its row).
    private static Rect Row(Control c) => ((Control)c.Parent!).Bounds;
}
