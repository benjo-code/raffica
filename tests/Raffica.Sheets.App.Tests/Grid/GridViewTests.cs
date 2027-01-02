using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using SkiaSharp;
using Xunit;
using static Raffica.SheetsApp.Tests.Grid.SheetKit;

namespace Raffica.SheetsApp.Tests.Grid;

public sealed class GridViewTests : IDisposable
{
    private const double WindowWidth = 700;
    private const double WindowHeight = 500;

    private static readonly Point s_middle = new(300, 210);

    private readonly List<Window> _windows = [];

    public void Dispose()
    {
        foreach (var window in _windows)
        {
            window.Close();
        }
    }

    // Wheel.

    [AvaloniaFact]
    public void AWheelNotchScrollsThreeRows()
    {
        var (window, view) = Show(new SheetKit().Fill(2_000).Scene());

        window.MouseWheel(s_middle, new Vector(0, -1));
        Assert.Equal((0, 3 * Row), Scroll(view));
        Assert.Equal((3, 0), First(view, window));

        // A touchpad gives parts of a notch, and none of them is lost.
        for (var i = 0; i < 10; i++)
        {
            window.MouseWheel(s_middle, new Vector(0, -0.01));
        }

        Assert.Equal(66, Scroll(view).Y, 1e-9);
        window.MouseWheel(s_middle, new Vector(0, 50));
        Assert.Equal((0, 0), Scroll(view));
        window.MouseWheel(s_middle, new Vector(0, double.NaN));
        Assert.Equal((0, 0), Scroll(view));
    }

    [AvaloniaFact]
    public void ShiftWheelScrollsSideways()
    {
        var (window, view) = Show(new SheetKit().Set("AZ2000", 1).Scene());

        window.MouseWheel(s_middle, new Vector(0, -2), RawInputModifiers.Shift);
        Assert.Equal((120, 0), Scroll(view));

        // A wheel that tilts, and a system that turned the wheel itself because of the key.
        window.MouseWheel(s_middle, new Vector(-1, 0));
        Assert.Equal((180, 0), Scroll(view));
        window.MouseWheel(s_middle, new Vector(1, 0), RawInputModifiers.Shift);
        Assert.Equal((120, 0), Scroll(view));
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(-1)]
    public void ControlWheelKeepsTheCellUnderThePointer(int notches)
    {
        var (window, view) = Show(new SheetKit().Set("AZ3000", 1).Scene());
        view.ScrollBy(640, 20_000);
        Render(window);
        var point = new Point(37.5 + (5.5 * Column), 20 + (7.5 * Row));
        var before = Under(view, point);

        window.MouseWheel(point, new Vector(0, notches), RawInputModifiers.Control);
        Render(window);

        Assert.Equal(notches > 0 ? 125 : 90, view.Position.Zoom);
        var after = Under(view, point);
        Assert.Equal(before.Cell, after.Cell);
        Assert.Equal(before.X, after.X, 0.02);
        Assert.Equal(before.Y, after.Y, 0.05);
    }

    [AvaloniaFact]
    public void PartsOfANotchAddUpToAZoomStep()
    {
        var (window, view) = Show(new SheetKit().Fill(100).Scene());

        window.MouseWheel(s_middle, new Vector(0, 0.5), RawInputModifiers.Control);
        Assert.Equal(100, view.Position.Zoom);
        window.MouseWheel(s_middle, new Vector(0, 0.5), RawInputModifiers.Control);
        Assert.Equal(125, view.Position.Zoom);

        // Scrolling in between begins a new step.
        window.MouseWheel(s_middle, new Vector(0, 0.75), RawInputModifiers.Control);
        window.MouseWheel(s_middle, new Vector(0, -1));
        window.MouseWheel(s_middle, new Vector(0, 0.75), RawInputModifiers.Control);
        Assert.Equal(125, view.Position.Zoom);

        window.MouseWheel(s_middle, new Vector(0, 1_000), RawInputModifiers.Control);
        Assert.Equal(400, view.Position.Zoom);
        window.MouseWheel(s_middle, new Vector(0, -1_000), RawInputModifiers.Control);
        Assert.Equal(10, view.Position.Zoom);
    }

    // Measuring.

    [AvaloniaFact]
    public void AFrameIsTimedOnlyWhileSomebodyAsks()
    {
        var (window, view) = Show(new SheetKit().Fill(2_000).Scene());
        view.ScrollBy(0, 60);
        Render(window);
        WindowFixture.Pump();
        Assert.Equal(0, view.MeasuredFrames);

        var costs = new List<FrameCost>();
        view.FrameMeasured = costs.Add;
        var before = Stopwatch.GetTimestamp();
        view.ScrollBy(0, 60);
        Assert.Empty(costs);
        Render(window);
        WindowFixture.Pump();
        var cost = Assert.Single(costs);
        Assert.Equal(1, view.MeasuredFrames);
        Assert.Equal(1, cost.Number);
        Assert.True(cost is { BuildMs: > 0, PaintMs: > 0 }, $"{cost}");
        Assert.InRange(cost.PaintedAt, before, Stopwatch.GetTimestamp());
        Assert.True(cost.BuildMs + cost.PaintMs <= Stopwatch.GetElapsedTime(before, cost.PaintedAt).TotalMilliseconds, $"{cost}");

        // The same frame again: nothing is built for it.
        view.InvalidateVisual();
        Render(window);
        WindowFixture.Pump();
        Assert.Equal((2, 2, 0), (costs.Count, costs[^1].Number, costs[^1].BuildMs));

        view.FrameMeasured = null;
        view.ScrollBy(0, 60);
        Render(window);
        WindowFixture.Pump();
        Assert.Equal((2, 2), (costs.Count, view.MeasuredFrames));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AJumpIsTheMoveOfItsKeys(bool macOs)
    {
        // One window after the other: the keys go to the control that has the keyboard, whichever window they are sent to.
        var typed = new List<(GridSelection, (double, double))>();
        using (var grid = new GridWindow(Sheet(), macOs))
        {
            foreach (var key in new[] { PhysicalKey.End, PhysicalKey.Home })
            {
                grid.Press(key, grid.Command);
                typed.Add((grid.Selection, grid.Scroll));
            }
        }

        using var jumped = new GridWindow(Sheet(), macOs);
        foreach (var toEnd in new[] { true, false })
        {
            Assert.True(jumped.View.Jump(toEnd));
            Assert.Equal(typed[toEnd ? 0 : 1], (jumped.Selection, jumped.Scroll));
            Assert.Equal(Cell(toEnd ? "F2000" : "A1"), jumped.Selection.Active);

            // There already.
            Assert.False(jumped.View.Jump(toEnd));
        }

        static SheetScene Sheet() => new SheetKit().Fill(2_000).Set("F9", 1).Scene();
    }

    // Zoom.

    [Fact]
    public void TheZoomStepsAreThoseOfTheWheelAndTheCommands()
    {
        int[] steps = [10, 25, 50, 75, 90, 100, 125, 150, 200, 300, 400];
        for (var i = 0; i < steps.Length; i++)
        {
            Assert.Equal(steps[Math.Min(i + 1, steps.Length - 1)], ZoomSteps.Next(steps[i]));
            Assert.Equal(steps[Math.Max(i - 1, 0)], ZoomSteps.Previous(steps[i]));
        }

        Assert.Equal((125, 100), (ZoomSteps.Next(110), ZoomSteps.Previous(110)));
        Assert.Equal((10, 10), (ZoomSteps.Next(1), ZoomSteps.Previous(1)));
        Assert.Equal((400, 400), (ZoomSteps.Next(999), ZoomSteps.Previous(999)));
    }

    [AvaloniaFact]
    public void AZoomWithoutAPointKeepsTheFirstCell()
    {
        var (window, view) = Show(new SheetKit().Set("KZ3000", 1).Scene());
        view.ScrollBy(5 * Column, 1_000 * Row);

        foreach (var percent in new[] { 300, 25, 110, 400, 10, 100 })
        {
            view.ZoomTo(percent);
            Assert.Equal(percent, view.Position.Zoom);
            Assert.Equal((1_000, 5), First(view, window));
        }

        Assert.Equal((5 * Column, 1_000 * Row), Rounded(view));
        view.ZoomTo(3);
        Assert.Equal(10, view.Position.Zoom);
        view.ZoomTo(100_000);
        Assert.Equal(400, view.Position.Zoom);
    }

    // Scroll bars.

    [AvaloniaTheory]
    [InlineData(100, 1.0)]
    [InlineData(110, 1.25)]
    [InlineData(75, 1.5)]
    public void TheThumbReachesTheLastRowOfAMillion(int zoom, double scaling)
    {
        var last = new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1);
        var kit = new SheetKit().Height(7, 33.3);
        kit.Sheet.SetValue(last, CellValue.Num(1));
        var (window, view) = Show(kit.Scene());
        window.SetRenderScaling(scaling);
        view.ZoomTo(zoom);
        Render(window);

        var bar = Bar(view, Orientation.Vertical);
        var thumb = bar.GetVisualDescendants().OfType<Thumb>().Single();
        var grip = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window)!.Value;
        window.MouseDown(grip, MouseButton.Left);
        window.MouseMove(new Point(grip.X, grip.Y + 100));
        Render(window);
        Assert.InRange(First(view, window).Row, 100_000, 900_000);
        window.MouseMove(new Point(grip.X, 5_000));
        window.MouseUp(new Point(grip.X, 5_000), MouseButton.Left);
        Render(window);

        var frame = view.LastFrame!;
        var header = frame.Regions.Single(r => r.Kind == RegionKind.RowHeaders).Cells[^1];
        Assert.Equal(last.Row, header.Cell.Row);
        Assert.Equal(frame.Height, header.Bounds.Bottom, 0.001);

        view.ScrollBy(double.PositiveInfinity, 0);
        Render(window);
        var column = view.LastFrame!.Regions.Single(r => r.Kind == RegionKind.ColumnHeaders).Cells[^1];
        Assert.Equal(last.Col, column.Cell.Col);
        Assert.Equal(frame.Width, column.Bounds.Right, 0.001);
        Assert.Equal(Bar(view, Orientation.Horizontal).Maximum, Bar(view, Orientation.Horizontal).Value);
    }

    [AvaloniaFact]
    public void TheBarsStandBesideTheGridAndFollowIt()
    {
        var (window, view) = Show(new SheetKit().Fill(500).Scene());
        var (vertical, horizontal) = (Bar(view, Orientation.Vertical), Bar(view, Orientation.Horizontal));

        Assert.Equal((view.LastFrame!.Width, view.LastFrame.Height), ((float)vertical.Bounds.X, (float)horizontal.Bounds.Y));
        Assert.Equal(new Point(WindowWidth, vertical.Bounds.Height), vertical.Bounds.BottomRight);
        Assert.Equal(new Point(horizontal.Bounds.Width, WindowHeight), horizontal.Bounds.BottomRight);
        Assert.Equal(view.LastFrame.Height - Top, vertical.ViewportSize, 0.001);

        // The sheet with 50 rows to spare.
        Assert.Equal((550 * Row) - vertical.ViewportSize, vertical.Maximum, 0.001);

        view.ScrollBy(100, 400);
        Assert.Equal((100, 400), (horizontal.Value, vertical.Value));
        vertical.Value = 1_000;
        Assert.Equal((100, 1_000), Scroll(view));

        // A sheet that fits has nothing to scroll.
        window.Height = 2_000;
        var small = new SheetKit();
        view.Show(small.Scene(), null);
        Render(window);
        Assert.Equal((false, true, 0), (vertical.IsEnabled, horizontal.IsEnabled, vertical.Value));
    }

    // Captures and positions.

    [AvaloniaFact]
    public void ANewCaptureKeepsScrollSelectionAndZoom()
    {
        var kit = new SheetKit().Fill(200);
        var (window, view) = Show(kit.Scene(200));
        view.ZoomTo(150);
        view.GoTo(Range("B5:C9"));
        view.ScrollBy(33, 101);
        var before = view.Position;
        var first = First(view, window);

        kit.Fill(5_000);
        view.Update(kit.Scene());

        Assert.Equal((before.ScrollX, before.ScrollY, before.Zoom), (view.Position.ScrollX, view.Position.ScrollY, view.Position.Zoom));
        Assert.Same(before.Selection, view.Position.Selection);
        Assert.Equal(first, First(view, window));
        Assert.Equal(5_050, Rows(view));
    }

    [AvaloniaFact]
    public void ARowThatIsReadLaterAndHigherMovesNothingInView()
    {
        // Row 100 of a sheet of which 60 rows were read, reached with the wheel.
        var kit = new SheetKit().Fill(60);
        var (window, view) = Show(kit.Scene(60));
        view.ScrollBy(0, (80 * Row) + 5);
        Assert.Equal((80, 0), First(view, window));

        kit.Fill(1_000).Height(70, 60).Height(71, 0, isHidden: true);
        view.Update(kit.Scene());

        Assert.Equal((80, 0), First(view, window));
        Assert.Equal((80 * Row) + 5 + 60 - Row, Scroll(view).Y, 1e-6);
    }

    [AvaloniaFact]
    public async Task AFileOpensAtItsSavedPosition()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "saved.xlsx");
        var rows = string.Concat(Enumerable.Range(1, 3_000).Select(r => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{r}\"{(r % 10 == 0 ? " ht=\"30\" customHeight=\"1\"" : null)}><c r=\"A{r}\"><v>{r}</v></c></row>")));
        const string View = "<sheetViews><sheetView zoomScale=\"75\" workbookViewId=\"0\"><pane xSplit=\"1\" ySplit=\"2\" topLeftCell=\"D2500\" activePane=\"bottomRight\" state=\"frozen\"/>"
            + "<selection pane=\"bottomRight\" activeCell=\"F2510\" sqref=\"F2510\"/></sheetView></sheetViews>";
        await File.WriteAllBytesAsync(path, new XlsxBuilder().Sheet(rows, before: View).Build(), TestContext.Current.CancellationToken);

        using var session = await WorkbookSession.OpenAsync(path, false, null, CultureInfo.InvariantCulture, new DateOnly(2026, 12, 25), TestContext.Current.CancellationToken);
        await WindowFixture.WaitAsync(() => session.Outline.IsComplete);
        var (window, view) = Show(session.Scene(Nth(0))!);

        Assert.Equal((2_499, 3), First(view, window));
        Assert.Equal(75, view.Position.Zoom);
        Assert.Equal(new CellRange(Cell("F2510"), Cell("F2510")), view.Position.Selection.Primary);
        Assert.False(view.LastFrame!.ActiveRect.IsEmpty);
    }

    [AvaloniaFact]
    public void TheSavedPositionWaitsForItsRows()
    {
        var kit = new SheetKit().Fill(200);
        kit.Sheet.View = kit.Sheet.View with { ScrollStart = Cell("C1001"), ActiveCell = Cell("A1") };
        var (window, view) = Show(kit.Scene(200), height: 1_500);

        // The grid ends 50 rows behind the start, and the view shows more.
        Assert.InRange(First(view, window).Row, 900, 999);

        // Rows in front of it get other heights when they are read; the zoom changes meanwhile.
        kit.Fill(900).Height(500, 100).Height(501, 7.3);
        view.Update(kit.Scene(900));
        view.ZoomTo(50);
        kit.Fill(4_000).Height(999, 100);
        view.Update(kit.Scene());

        Render(window);
        Assert.Equal(GridGeometry.Of(kit.Scene().Sheet, 0.5, 7).Rows.Offset(1_000), Scroll(view).Y, 1e-6);
        Assert.Equal(2, FirstBox(view, RegionKind.ColumnHeaders).Cell.Col);

        // Nothing of the row before is painted, not even a line.
        var rows = view.LastFrame!.Regions.Single(r => r.Kind == RegionKind.RowHeaders);
        Assert.Equal(1_000, rows.Cells.First(box => MathF.Round(box.Bounds.Bottom) > Top / 2).Cell.Row);

        // The active cell is not in view, and nothing scrolled to it.
        Assert.True(view.LastFrame!.ActiveRect.IsEmpty);
    }

    // The rows that the view was saved at are not there yet, and what is under the pointer is only the end of those that are.
    [AvaloniaFact]
    public void AZoomAtThePointerKeepsTheSavedPosition()
    {
        var kit = new SheetKit().Fill(200);
        kit.Sheet.View = kit.Sheet.View with { ScrollStart = Cell("C1001") };
        var (window, view) = Show(kit.Scene(200), height: 1_500);

        window.MouseWheel(s_middle, new Vector(0, -1), RawInputModifiers.Control);
        Assert.Equal(90, view.Position.Zoom);
        window.MouseWheel(s_middle, new Vector(0, 1), RawInputModifiers.Control);
        kit.Fill(4_000);
        view.Update(kit.Scene());

        Assert.Equal((1_000, 2), First(view, window));

        // At the end of a sheet that is all there the pointer decides as everywhere else.
        view.ScrollBy(0, double.PositiveInfinity);
        window.Height = 1_800;
        Render(window);
        var before = Under(view, s_middle);
        window.MouseWheel(s_middle, new Vector(0, 1), RawInputModifiers.Control);
        Render(window);
        var after = Under(view, s_middle);
        Assert.Equal(before.Cell, after.Cell);
        Assert.Equal(before.Y, after.Y, 0.05);
    }

    [AvaloniaFact]
    public void AScrollGivesUpTheSavedPosition()
    {
        var kit = new SheetKit().Fill(200);
        kit.Sheet.View = kit.Sheet.View with { ScrollStart = Cell("C1001") };
        var (window, view) = Show(kit.Scene(200), height: 1_500);
        var most = First(view, window).Row;

        // Also a scroll that is at the end already.
        window.MouseWheel(s_middle, new Vector(0, -1));
        kit.Fill(4_000);
        view.Update(kit.Scene());

        Assert.Equal((most, 2), First(view, window));
    }

    [AvaloniaFact]
    public void AFileWithoutAPositionOpensAtItsFirstCell()
    {
        var kit = new SheetKit().Fill(50);
        kit.Sheet.Merges.Add(Range("B2:C3"));
        var (window, view) = Show(kit.Scene());
        Assert.Equal((0, 0), First(view, window));
        Assert.Equal((default, 100), (view.Position.Selection.Active, view.Position.Zoom));

        // A cell that is not shown can be the active one, and so can one inside a merge.
        kit.Height(30, 15, isHidden: true);
        kit.Sheet.View = kit.Sheet.View with { ActiveCell = Cell("A31") };
        view.Show(kit.Scene(), null);
        Render(window);
        Assert.Equal((Cell("A31"), true), (view.Position.Selection.Active, view.LastFrame!.ActiveRect.IsEmpty));
        kit.Sheet.View = kit.Sheet.View with { ActiveCell = Cell("C3") };
        view.Show(kit.Scene(), null);
        Render(window);
        Assert.Equal((2 * Column, 2 * Row), (view.LastFrame!.ActiveRect.Width, view.LastFrame.ActiveRect.Height));
    }

    [AvaloniaFact]
    public void APositionBringsASheetBackAsItWas()
    {
        var kit = new SheetKit().Fill(200);
        kit.Sheet.View = kit.Sheet.View with { ScrollStart = Cell("A501") };
        var other = new SheetKit().Fill(10);
        var (window, view) = Show(kit.Scene(200));
        view.ZoomTo(200);
        view.GoTo(Range("A300:B301"));
        view.ScrollBy(10, -1_003);
        var (position, first) = (view.Position, First(view, window));

        view.Show(other.Scene(), null);
        Assert.Equal((0, 0), First(view, window));

        // Meanwhile more rows were read, one in front of the view with another height.
        kit.Fill(1_000).Height(150, 90);
        view.Show(kit.Scene(), position);

        Assert.Equal(first, First(view, window));
        Assert.Equal((position.Zoom, position.ScrollX), (view.Position.Zoom, view.Position.ScrollX));
        Assert.Same(position.Selection, view.Position.Selection);

        // A position that does not say what it was measured in is taken as it is.
        view.Show(kit.Scene(), new GridPosition(GridSelection.At(Cell("B2")), 0, 40 * Row, 100));
        Assert.Equal((40, 0), First(view, window));
    }

    [AvaloniaTheory]
    [InlineData(0, 0)]
    [InlineData(12, 2)]
    public void TheCellsInViewAreToldWithoutTheFrozenOnes(int rows, int columns)
    {
        var kit = new SheetKit().Set("AZ3000", 1);
        kit.Sheet.View = kit.Sheet.View with { FrozenRows = rows, FrozenColumns = columns };
        var (window, view) = Show(kit.Scene());
        var told = new List<CellRange>();
        view.InView = told.Add;
        view.ScrollBy(10 * Column, 1_000 * Row);
        Render(window);

        // The headers behind the frozen ones are those of the cells in view.
        var (left, top) = (view.LastFrame!.Regions.Last(r => r.Kind == RegionKind.ColumnHeaders).Cells, view.LastFrame!.Regions.Last(r => r.Kind == RegionKind.RowHeaders).Cells);
        var range = told[^1];
        Assert.Equal((1_000 + rows, 10 + columns), (range.First.Row, range.First.Col));
        Assert.Equal((top[0].Cell.Row, left[0].Cell.Col), (range.First.Row, range.First.Col));
        Assert.InRange(range.Last.Row - top[^1].Cell.Row, 0, 1);
        Assert.InRange(range.Last.Col - left[^1].Cell.Col, 0, 1);

        // Without a new frame nothing is said.
        var count = told.Count;
        Render(window);
        Assert.Equal(count, told.Count);
    }

    [AvaloniaFact]
    public void AWindowSmallerThanTheFrozenPanesLosesNoScrollPosition()
    {
        var kit = new SheetKit().Set("AZ3000", 1);
        kit.Sheet.View = kit.Sheet.View with { FrozenRows = 12, FrozenColumns = 5 };
        var (window, view) = Show(kit.Scene());
        view.ScrollBy(10 * Column, 1_000 * Row);
        var (position, first) = (view.Position, BodyFirst(view, window));
        Assert.Equal((1_012, 15), first);

        (window.Width, window.Height) = (200, 150);
        Render(window);
        Assert.DoesNotContain(view.LastFrame!.Regions, r => r.Kind == RegionKind.Body);

        // Nothing can be scrolled, so nothing is; a zoom and a new capture change the measure and not the place.
        window.MouseWheel(new Point(100, 60), new Vector(-1, -1));
        Assert.Equal((position.ScrollX, position.ScrollY), Scroll(view));
        window.MouseWheel(new Point(100, 60), new Vector(0, 1), RawInputModifiers.Control);
        view.Update(kit.Scene());
        window.MouseWheel(new Point(100, 60), new Vector(0, -1), RawInputModifiers.Control);

        (window.Width, window.Height) = (WindowWidth, WindowHeight);
        Assert.Equal(first, BodyFirst(view, window));
        Assert.Equal((position.ScrollX, position.ScrollY), Rounded(view));

        // The zoom alone can take the room as well.
        window.MouseWheel(s_middle, new Vector(0, 5), RawInputModifiers.Control);
        Render(window);
        Assert.DoesNotContain(view.LastFrame!.Regions, r => r.Kind == RegionKind.Body);
        view.ZoomTo(100);
        Assert.Equal(first, BodyFirst(view, window));
    }

    [AvaloniaFact]
    public void ALargerWindowAtTheEndMovesNothingForGood()
    {
        var (window, view) = Show(new SheetKit().Fill(500).Scene());
        view.ScrollBy(0, double.PositiveInfinity);
        var first = First(view, window);

        window.Height += 300;
        Assert.Equal(first.Row - 15, First(view, window).Row);
        window.Height -= 300;
        Assert.Equal(first, First(view, window));
    }

    // Going somewhere.

    [AvaloniaFact]
    public void GoToSelectsAndShowsARange()
    {
        var kit = new SheetKit().Set("AZ3000", 1);
        kit.Sheet.Merges.Add(Range("C100:D101"));
        var (window, view) = Show(kit.Scene());
        var (selections, positions) = (0, 0);
        view.SelectionChanged += () => selections++;
        view.PositionChanged += () => positions++;

        view.GoTo(Range("D101:E110"));
        Render(window);

        // With the whole merge, and the input at its start.
        Assert.Equal((Range("C100:E110"), Cell("C100")), (view.Position.Selection.Primary, view.Position.Selection.Start ?? view.Position.Selection.Active));
        Assert.Equal((2 * Column, 2 * Row), (view.LastFrame!.ActiveRect.Width, view.LastFrame.ActiveRect.Height));
        Assert.Equal((1, 1), (selections, positions));

        // In view already.
        view.GoTo(Range("C99:C99"));
        Assert.Equal((2, 1), (selections, positions));
        Assert.Equal(GridSelection.At(Cell("C99")).Primary, view.Position.Selection.Primary);
    }

    [AvaloniaFact]
    public void GoToWaitsForARowThatIsNotRead()
    {
        var kit = new SheetKit().Fill(200);
        var (window, view) = Show(kit.Scene(200));
        view.GoTo(Range("B1500:B1500"));

        kit.Fill(1_000);
        view.Update(kit.Scene(1_000));
        Render(window);
        Assert.True(view.LastFrame!.ActiveRect.IsEmpty);
        kit.Fill(3_000);
        view.Update(kit.Scene(2_000));
        Render(window);
        Assert.False(view.LastFrame!.ActiveRect.IsEmpty);

        // Once it was shown the view belongs to the user again.
        view.ScrollBy(0, -10_000);
        view.Update(kit.Scene());
        Render(window);
        Assert.True(view.LastFrame!.ActiveRect.IsEmpty);

        // And a scroll while it waits ends the wait.
        view.Show(kit.Scene(200), null);
        view.GoTo(Range("B3040:B3040"));
        view.ScrollBy(0, -10_000);
        var place = Scroll(view);
        view.Update(kit.Scene());
        Assert.Equal(place, Scroll(view));
    }

    [AvaloniaFact]
    public void GoToBeforeTheViewHasASizeIsDoneWhenItHas()
    {
        var view = new GridView(Shaper());
        view.Show(new SheetKit().Fill(2_000).Scene(), null);
        view.GoTo(Range("A900:A900"));

        var window = Open(view);

        Assert.False(view.LastFrame!.ActiveRect.IsEmpty);
        Assert.InRange(First(view, window).Row, 870, 899);
    }

    // Frames.

    [AvaloniaFact]
    public void AFrameIsBuiltOnlyWhenSomethingChanged()
    {
        var kit = new SheetKit().Fill(500);
        var (window, view) = Show(kit.Scene());
        var builds = view.FrameBuilds;

        Assert.Equal(0, Built(() => { }));
        Assert.Equal(0, Built(view.InvalidateVisual));
        Assert.Equal(0, Built(() => view.ScrollBy(0, 0)));
        Assert.Equal(0, Built(() => view.ScrollBy(-50, -50)));
        Assert.Equal(0, Built(() => view.ZoomTo(100)));
        Assert.Equal(1, Built(() => view.ScrollBy(0, 100)));
        Assert.Equal(1, Built(() =>
        {
            // Several changes before the next picture.
            view.ScrollBy(0, 100);
            view.ScrollBy(10, 100);
            view.ZoomTo(125);
            view.GoTo(Range("B3:C4"));
            view.Update(kit.Scene());
        }));
        Assert.Equal(1, Built(() => view.GoTo(Range("B4:B4"))));
        Assert.Equal(1, Built(() => window.Width -= 50));
        Assert.Equal(1, Built(() => view.Update(kit.Scene())));

        // Other sizes of the pixels alone move the lines.
        Assert.Equal(1, Built(() => window.SetRenderScaling(1.5)));

        // Three steps to the same device pixel are one place, and the next one is another.
        view.ScrollBy(0, 200 - Scroll(view).Y);
        Assert.Equal(1, Built(() => { }));
        Assert.Equal(0, Built(() => view.ScrollBy(0, 0.1)));
        Assert.Equal(0, Built(() => view.ScrollBy(0, 0.1)));
        Assert.Equal(200.2, Scroll(view).Y, 1e-9);
        Assert.Equal(1, Built(() => view.ScrollBy(0, 0.5)));

        int Built(Action change)
        {
            change();
            Render(window);
            Render(window);
            var built = view.FrameBuilds - builds;
            builds = view.FrameBuilds;
            return built;
        }
    }

    [AvaloniaFact]
    public void RowsNotReadAreShownAsLoading()
    {
        var kit = new SheetKit().Fill(5);
        var (window, view) = Show(kit.Scene(5));

        Assert.All(Body(view).Cells, box => Assert.Equal(box.Cell.Row >= 5, box.IsLoading));
        Assert.Contains(Body(view).Cells, box => box.IsLoading);
        var inside = ((int)(Left + (2.5 * Column)), Top + (7 * Row) + 8);
        Assert.Equal(GridPalette.Light.Loading, Pixel(window, inside));

        view.Update(kit.Scene());
        Assert.Equal(GridPalette.Light.Background, Pixel(window, inside));
        Assert.DoesNotContain(Body(view).Cells, box => box.IsLoading);
    }

    // The place of the frame is a whole number of device pixels, so what is scrolled keeps its shape.
    [AvaloniaFact]
    public void AScrollByPartsOfAPixelMovesAllLinesTogether()
    {
        var (window, view) = Show(new SheetKit().Fill(3_000).Scene());
        window.SetRenderScaling(1.25);
        view.ZoomTo(110);
        view.ScrollBy(0, 20_000);
        var distances = Distances();
        for (var i = 0; i < 40; i++)
        {
            view.ScrollBy(0, 0.13);
            Assert.Equal(distances, Distances());
        }

        Dictionary<int, double> Distances()
        {
            Render(window);
            var boxes = view.LastFrame!.Regions.Single(r => r.Kind == RegionKind.RowHeaders).Cells;
            return boxes.Where(b => b.Cell.Row is > 915 and < 925).ToDictionary(b => b.Cell.Row, b => Whole(b) - Whole(boxes.Single(c => c.Cell.Row == 920)));
        }

        static double Whole(CellBox box) => Math.Round(box.Bounds.Bottom * 1.25, MidpointRounding.AwayFromZero);
    }

    [AvaloniaFact]
    public void TheViewDrawsTheSheetOnWhitePaper()
    {
        var kit = new SheetKit().Fill(100);
        kit.Set("C3", 1);
        var (window, view) = Show(kit.Scene());
        view.GoTo(Range("F9:F9"));

        var palette = GridPalette.Light;
        Assert.Equal(palette.Background, Pixel(window, (Left + (2 * Column) + 5, Top + (2 * Row) + 8)));
        Assert.Equal(palette.GridLine, Pixel(window, (Left + (3 * Column) - 1, Top + (2 * Row) + 8)));
        Assert.Equal(palette.HeaderBackground, Pixel(window, (3, 3)));
        Assert.Equal(palette.HeaderSelected, Pixel(window, (Left + (5 * Column) + 4, 4)));
        Assert.Equal(0, view.PaintGuard.Failures);
    }

    [AvaloniaFact]
    public void AFailedPaintIsCountedByTheView()
    {
        var (window, view) = Show(new SheetKit().Fill(100).Scene());
        view.PaintGuard.Painter = (_, _, _) => throw new InvalidOperationException();
        view.InvalidateVisual();

        Assert.Equal(GridPalette.Light.Background, Pixel(window, (3, 3)));
        Assert.True(view.PaintGuard.Failures > 0);
    }

    [AvaloniaFact]
    public void AnOperationOutlivesItsSceneAndTheView()
    {
        var (window, view) = Show(new SheetKit().Fill(100).Scene());
        var operation = new GridDrawOperation(new Rect(0, 0, 600, 400), view.LastFrame!, view.PaintGuard, null);
        var before = Paint();

        view.Show(new SheetKit().Scene(), null);
        Render(window);
        window.Content = null;
        window.Close();
        GC.Collect();
        GC.WaitForPendingFinalizers();

        Assert.Equal(before, Paint());
        Assert.Equal(0, view.PaintGuard.Failures);

        byte[] Paint()
        {
            using var bitmap = new SKBitmap(600, 400);
            using var canvas = new SKCanvas(bitmap);
            operation.Paint(canvas);
            return bitmap.Bytes;
        }
    }

    // Events.

    [AvaloniaFact]
    public void TheFirstFrameIsReportedOnce()
    {
        var view = new GridView(Shaper());
        var count = 0;
        view.FirstFrameDrawn += () =>
        {
            Assert.True(Dispatcher.UIThread.CheckAccess());
            count++;
        };
        var window = Open(view);
        WindowFixture.Pump();
        Assert.Equal(0, count);

        view.Show(new SheetKit().Fill(10).Scene(), null);
        Render(window);
        view.ScrollBy(0, 40);
        Render(window);
        WindowFixture.Pump();
        Assert.Equal(1, count);
    }

    // An empty sheet, rows that are still to come, the headers and a painting that failed are no cells.
    [AvaloniaFact]
    public void TheFirstCellsAreReportedOnce()
    {
        var view = new GridView(Shaper());
        var (frames, cells) = (0, 0);
        view.FirstFrameDrawn += () => frames++;
        view.FirstCellsDrawn += () =>
        {
            Assert.True(Dispatcher.UIThread.CheckAccess());
            cells++;
        };
        var window = Open(view);
        view.Show(new SheetKit().Scene(), null);
        Render(window);
        WindowFixture.Pump();
        view.Show(new SheetKit().Fill(10).Scene(loadedRows: 0), null);
        Render(window);
        WindowFixture.Pump();
        Assert.Equal((1, 0), (frames, cells));
        Assert.Equal(0, view.CellsDrawnAt);

        var kit = new SheetKit().Fill(100);
        var painter = view.PaintGuard.Painter;
        view.PaintGuard.Painter = (_, _, _) => throw new InvalidOperationException();
        view.Show(kit.Scene(), null);
        Render(window);
        WindowFixture.Pump();
        Assert.Equal(0, cells);

        var before = Stopwatch.GetTimestamp();
        view.PaintGuard.Painter = painter;
        long drawnAt = 0;
        for (var i = 0; i < 3; i++)
        {
            view.ScrollBy(0, 40);
            Render(window);
            WindowFixture.Pump();
            if (i == 0)
            {
                drawnAt = view.CellsDrawnAt;
                Assert.InRange(drawnAt, before, Stopwatch.GetTimestamp());
            }
        }

        Assert.Equal((1, 1, drawnAt), (frames, cells, view.CellsDrawnAt));
    }

    [AvaloniaFact]
    public void AWheelStepSaysWhetherSomethingMoved()
    {
        var (_, view) = Show(new SheetKit().Fill(100).Scene());
        Assert.False(view.ScrollByWheel(1));
        Assert.True(view.ScrollByWheel(-1));
        Assert.Equal(60, view.Position.ScrollY);
        view.ScrollBy(0, 1_000_000);
        Assert.False(view.ScrollByWheel(-1));
        Assert.True(view.ScrollByWheel(1));
    }

    // Until the last row with something in it stands at the bottom; the empty rows behind it do not count.
    [AvaloniaFact]
    public void TheRoomBelowEndsWithTheLastCell()
    {
        var (_, view) = Show(new SheetKit().Fill(100).Scene());
        var room = view.ScrollRoomBelow;
        Assert.InRange(room, 1, (100 * SheetKit.Row) - 100);
        view.ScrollBy(0, 60);
        Assert.Equal(room - 60, view.ScrollRoomBelow, 3);
        view.ScrollBy(0, 1_000_000);
        Assert.Equal(0, view.ScrollRoomBelow);
        view.Clear();
        Assert.Equal(0, view.ScrollRoomBelow);

        (_, view) = Show(new SheetKit().Fill(3).Scene());
        Assert.Equal(0, view.ScrollRoomBelow);
    }

    // The render thread can draw after the last window of a test or of the app is gone: a new dispatcher must not be made there.
    [AvaloniaFact]
    public async Task ADrawnFrameNeverTouchesTheStaticDispatcher()
    {
        var field = typeof(Dispatcher).GetField("s_uiThread", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("Avalonia changed the static UI dispatcher: update this test.");
        var view = new GridView(Shaper());
        var count = 0;
        view.FirstFrameDrawn += () => count++;
        var live = field.GetValue(null);
        object? made;
        field.SetValue(null, null);
        try
        {
            await Task.Run(() => view.OnDrawn(null), TestContext.Current.CancellationToken).ConfigureAwait(true);
            made = field.GetValue(null);
        }
        finally
        {
            field.SetValue(null, live);
        }

        Assert.Null(made);
        WindowFixture.Pump();
        Assert.Equal(1, count);
    }

    [AvaloniaFact]
    public void PositionChangedSaysThatThePositionIsAnotherOne()
    {
        var kit = new SheetKit().Fill(500);
        var (window, view) = Show(kit.Scene());
        var (positions, selections) = (0, 0);
        view.PositionChanged += () => positions++;
        view.SelectionChanged += () => selections++;

        view.ScrollBy(0, 100);
        Assert.Equal(1, positions);
        view.ScrollBy(-10, 0);
        Assert.Equal(1, positions);
        view.ZoomTo(125);
        Assert.Equal(2, positions);
        view.ZoomTo(125);
        view.Update(kit.Scene());
        window.Height -= 60;
        Render(window);
        Assert.Equal((2, 0), (positions, selections));

        // Another sheet is another place and another selection.
        view.Show(kit.Scene(), null);
        Assert.Equal((3, 1), (positions, selections));
    }

    [AvaloniaFact]
    public void AViewThatLosesItsSheetIsAsNew()
    {
        var (window, view) = Show(new SheetKit().Fill(2_000).Scene());
        window.MouseWheel(s_middle, new Vector(0, -10));
        view.GoTo(new CellRange(new CellRef(500, 1), new CellRef(500, 1)));
        var said = 0;
        view.PositionChanged += () => said++;
        view.SelectionChanged += () => said++;

        view.Clear();
        window.UpdateLayout();
        window.CaptureRenderedFrame()?.Dispose();
        Assert.Equal((null, null, 2), (view.Scene, view.LastFrame, said));
        Assert.Equal((GridSelection.At(default), 0.0, null), (view.Position.Selection, view.Position.ScrollY, view.Position.Sizes));
        Assert.All(view.GetVisualDescendants().OfType<ScrollBar>(), bar => Assert.Equal((false, 0.0, 0.0), (bar.IsEnabled, bar.Maximum, bar.Value)));
        window.MouseWheel(s_middle, new Vector(0, -10));
        view.Clear();
        Assert.Equal((0.0, 2), (view.Position.ScrollY, said));

        view.Update(new SheetKit().Fill(100).Scene());
        window.MouseWheel(s_middle, new Vector(0, -1));
        Assert.Equal(3 * Row, view.Position.ScrollY);
    }

    [AvaloniaFact]
    public void AViewWithoutASheetDoesNothing()
    {
        var view = new GridView(Shaper());
        var window = Open(view);
        view.ScrollBy(10, 10);
        view.ZoomTo(200);
        view.GoTo(Range("B2:B2"));
        window.MouseWheel(s_middle, new Vector(0, -1));
        window.MouseWheel(s_middle, new Vector(0, 1), RawInputModifiers.Control);
        Render(window);

        Assert.Equal((null, null, 0), (view.Scene, view.LastFrame, view.FrameBuilds));
        Assert.Equal((0, 0, 100), (view.Position.ScrollX, view.Position.ScrollY, view.Position.Zoom));

        // The first capture may come as an update.
        var scene = new SheetKit().Fill(10).Scene();
        view.Update(scene);
        Render(window);
        Assert.Same(scene, view.Scene);
        Assert.Equal(1, view.FrameBuilds);
    }

    // The kit.

    private (Window Window, GridView View) Show(SheetScene scene, double height = WindowHeight)
    {
        var view = new GridView(Shaper());
        view.Show(scene, null);
        return (Open(view, height), view);
    }

    private Window Open(GridView view, double height = WindowHeight)
    {
        var window = new Window { Width = WindowWidth, Height = height, Content = view, SizeToContent = SizeToContent.Manual };
        _windows.Add(window);
        window.Show();
        Render(window);
        return window;
    }

    private static WriteableBitmap Render(Window window)
    {
        WindowFixture.Pump();
        return window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame");
    }

    private static SKColor Pixel(Window window, (int X, int Y) at)
    {
        using var locked = Render(window).Lock();
        var bytes = new byte[4];
        Marshal.Copy(locked.Address + (at.Y * locked.RowBytes) + (at.X * 4), bytes, 0, 4);
        return locked.Format == PixelFormat.Rgba8888 ? new SKColor(bytes[0], bytes[1], bytes[2], bytes[3]) : new SKColor(bytes[2], bytes[1], bytes[0], bytes[3]);
    }

    private static ScrollBar Bar(GridView view, Orientation orientation) => view.GetVisualDescendants().OfType<ScrollBar>().Single(b => b.Orientation == orientation);

    private static (double X, double Y) Scroll(GridView view) => (view.Position.ScrollX, view.Position.ScrollY);

    /// <summary>The scroll without what a way there and back leaves behind the comma.</summary>
    private static (double X, double Y) Rounded(GridView view) => (Math.Round(view.Position.ScrollX, 6), Math.Round(view.Position.ScrollY, 6));

    private static int Rows(GridView view) => (int)Math.Round((Bar(view, Orientation.Vertical).Maximum + Bar(view, Orientation.Vertical).ViewportSize) / (Row * view.Position.Zoom / 100.0));

    private static GridRegion Body(GridView view) => view.LastFrame!.Regions.Single(r => r.Kind == RegionKind.Body);

    private static CellBox FirstBox(GridView view, RegionKind headers) => view.LastFrame!.Regions.Last(r => r.Kind == headers).Cells[0];

    /// <summary>The first cell in view, counted from zero.</summary>
    private static (int Row, int Col) First(GridView view, Window window)
    {
        Render(window);
        return (FirstBox(view, RegionKind.RowHeaders).Cell.Row, FirstBox(view, RegionKind.ColumnHeaders).Cell.Col);
    }

    /// <summary>The first cell behind the frozen ones.</summary>
    private static (int Row, int Col) BodyFirst(GridView view, Window window)
    {
        Render(window);
        var body = Body(view).Clip;
        Assert.Contains(view.LastFrame!.Regions, r => r.Kind == RegionKind.Corner);
        var hit = GridHit.At(view.LastFrame!, new SKPoint(body.Left + 20, body.Top + 8));
        return (hit.Cell.Row, hit.Cell.Col);
    }

    /// <summary>The cell under a point, and where in the cell the point is as a share of its size.</summary>
    private static (CellRef Cell, double X, double Y) Under(GridView view, Point point)
    {
        var frame = view.LastFrame!;
        var cell = GridHit.At(frame, new SKPoint((float)point.X, (float)point.Y)).Cell;
        var column = frame.Regions.Single(r => r.Kind == RegionKind.ColumnHeaders).Cells.Single(c => c.Cell.Col == cell.Col).Bounds;
        var row = frame.Regions.Single(r => r.Kind == RegionKind.RowHeaders).Cells.Single(c => c.Cell.Row == cell.Row).Bounds;
        return (cell, (point.X - column.Left) / column.Width, (point.Y - row.Top) / row.Height);
    }
}
