using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Raffica.Shell.Frame;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>
/// Drag to reorder the document chips (author's call 7): the drag starts after 4 DIP, shows a 2 px accent line between chips and asks for the
/// move on release; Esc, a lost capture or a change of the chips cancel it, and nothing moves before the release.
/// </summary>
public sealed class DocumentChipDragTests
{
    private sealed class Drag
    {
        public Drag()
        {
            Tabs = [new("One.docx"), new("Two.docx"), new("Three.docx"), new("Four.docx")];
            (Window, Control) = DocumentTabsTests.Show(Tabs);
            Control.Selected = Tabs[1];
            ControlHarness.Settle(Window);
            Control.MoveRequested += (tab, index) => Moves.Add((tab, index));
        }

        public Window Window { get; }

        public DocumentTabs Control { get; }

        public DocumentTab[] Tabs { get; }

        public List<(DocumentTab Tab, int Index)> Moves { get; } = [];

        public DocumentTabItem View(int index) => DocumentTabsTests.ViewOf(Control, Tabs[index]);

        public Point Start => DocumentTabsTests.Centre(Window, View(0));

        // The middle of the gap before the chip at index (between it and the one before).
        public Point GapBefore(int index)
        {
            var view = View(index);
            return view.TranslatePoint(new Point(-1, view.Bounds.Height / 2), Window)!.Value;
        }

        public void Down(Point at)
        {
            Window.MouseDown(at, MouseButton.Left);
            ControlHarness.Settle(Window);
        }

        public void MoveTo(Point at)
        {
            Window.MouseMove(at, RawInputModifiers.LeftMouseButton);
            ControlHarness.Settle(Window);
        }

        public void Up(Point at)
        {
            Window.MouseUp(at, MouseButton.Left);
            ControlHarness.Settle(Window);
        }

        public bool LineShown => Control.DropLine is { IsEffectivelyVisible: true };
    }

    [AvaloniaFact]
    public void APressAndASmallMoveStartNothing()
    {
        var drag = new Drag();
        drag.Down(drag.Start);
        drag.MoveTo(drag.Start + new Point(3, 0));

        Assert.False(drag.Control.IsDragging);
        Assert.False(drag.LineShown);

        drag.Up(drag.Start + new Point(3, 0));
        Assert.Empty(drag.Moves);
        Assert.Same(drag.Tabs[0], drag.Control.Selected);
    }

    [AvaloniaFact]
    public void FiveDipShowTheDropLineAndTheReleaseOverTheThirdGapMovesTheChip()
    {
        var drag = new Drag();

        // Nothing of the drag exists before the first press on a chip.
        Assert.False(drag.Control.HasDragState);
        Assert.Null(drag.Control.DropLine);

        drag.Down(drag.Start);
        drag.MoveTo(drag.Start + new Point(5, 0));
        Assert.True(drag.Control.IsDragging);
        Assert.True(drag.LineShown);
        var line = drag.Control.DropLine!;
        Assert.Equal(2, line.Bounds.Width, 0.01);
        ControlHarness.AssertToken("Raffica.Brush.Ink", line.Background, "drop line");

        // Over the third gap (between the third and the fourth chip) the line stands in that gap.
        var gap = drag.GapBefore(3);
        drag.MoveTo(gap);
        var lineX = line.TranslatePoint(default, drag.Window)!.Value.X;
        var fourth = drag.View(3).TranslatePoint(default, drag.Window)!.Value.X;
        Assert.Equal(fourth - 2, lineX, 0.01);

        // Nothing moved before the release.
        Assert.Empty(drag.Moves);
        Assert.Equal(drag.Tabs, drag.Control.Items);

        drag.Up(gap);
        Assert.Equal([(drag.Tabs[0], 2)], drag.Moves);
        Assert.False(drag.Control.IsDragging);
        Assert.False(drag.LineShown);
    }

    [AvaloniaFact]
    public void ADropBesideItselfMovesNothing()
    {
        var drag = new Drag();
        drag.Down(drag.Start);
        drag.MoveTo(drag.Start + new Point(10, 0));
        drag.MoveTo(drag.GapBefore(1));
        drag.Up(drag.GapBefore(1));

        Assert.Empty(drag.Moves);
    }

    [AvaloniaFact]
    public void EscCancelsTheDrag()
    {
        var drag = new Drag();
        drag.Down(drag.Start);
        drag.MoveTo(drag.GapBefore(3));
        Assert.True(drag.Control.IsDragging);

        drag.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        drag.Window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        ControlHarness.Settle(drag.Window);

        Assert.False(drag.Control.IsDragging);
        Assert.False(drag.LineShown);
        drag.Up(drag.GapBefore(3));
        Assert.Empty(drag.Moves);
    }

    [AvaloniaFact]
    public void RemovingADraggedChipCancelsTheDrag()
    {
        var drag = new Drag();
        drag.Down(drag.Start);
        drag.MoveTo(drag.GapBefore(3));
        var after = drag.GapBefore(3);
        Assert.True(drag.Control.IsDragging);

        drag.Control.Items.Remove(drag.Tabs[0]);
        ControlHarness.Settle(drag.Window);

        Assert.False(drag.Control.IsDragging);
        Assert.False(drag.LineShown);
        drag.Up(after);
        Assert.Empty(drag.Moves);
    }

    [AvaloniaFact]
    public void AnyChangeOfTheChipsCancelsTheDrag()
    {
        // A hand-over or an open while the pointer is down: the gaps are stale, so nothing is moved.
        var drag = new Drag();
        drag.Down(drag.Start);
        drag.MoveTo(drag.GapBefore(3));

        drag.Control.Items.Insert(0, new DocumentTab("Arrived.docx"));
        ControlHarness.Settle(drag.Window);

        Assert.False(drag.Control.IsDragging);
        drag.Up(drag.GapBefore(3));
        Assert.Empty(drag.Moves);
    }

    [AvaloniaFact]
    public void LosingCaptureCancelsTheDrag()
    {
        var drag = new Drag();
        IPointer? pointer = null;
        drag.View(0).AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, RoutingStrategies.Bubble, handledEventsToo: true);
        drag.Down(drag.Start);
        drag.MoveTo(drag.GapBefore(3));
        Assert.True(drag.Control.IsDragging);
        Assert.NotNull(pointer);

        pointer!.Capture(null);
        ControlHarness.Settle(drag.Window);

        Assert.False(drag.Control.IsDragging);
        Assert.False(drag.LineShown);
        drag.Up(drag.GapBefore(3));
        Assert.Empty(drag.Moves);
    }
}
