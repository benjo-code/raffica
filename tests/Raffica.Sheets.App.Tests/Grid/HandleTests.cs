using System.Globalization;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Editing;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Grid;

/// <summary>The fill handle and the edge of the selection: filling, moving and copying with the pointer.</summary>
public sealed class HandleTests
{
    /// <summary>What ends a drag without an edit.</summary>
    public enum DragStop
    {
        Escape,
        CaptureLost,
        Deactivated,
        AnotherSheet,
        AnArrowKey,
        AnEntry,
        ReleasedUnseen,
    }

    private static List<CellDrag> Record(GridWindow grid)
    {
        var made = new List<CellDrag>();
        grid.View.DragMade += made.Add;
        return made;
    }

    // The middle of the small square at the corner.
    private static Point Corner(GridWindow grid, string cell) => grid.At(cell, 1, 1) - new Point(1, 1);

    private static void Select(GridWindow grid, string range)
    {
        grid.View.GoTo(SheetKit.Range(range));
        grid.Render();
    }

    private static void Release(GridWindow grid, Point at, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        grid.Window.MouseUp(at, MouseButton.Left, modifiers);
        Pump();
    }

    [AvaloniaTheory]
    [InlineData("A2:B3", "B6", "A2:B6")]
    [InlineData("A2:B3", "E3", "A2:E3")]
    [InlineData("C4:C5", "C2", "C2:C5")]
    [InlineData("C4:C5", "A4", "A4:C5")]

    // Further down than to the right.
    [InlineData("A2:B3", "C9", "A2:B9")]
    [InlineData("A2:B3", "G4", "A2:G3")]
    public void TheCornerFillsOneWay(string source, string over, string target)
    {
        using var grid = new GridWindow(new SheetKit().Fill(30).Set("H30", 1).Scene());
        var made = Record(grid);
        Select(grid, source);
        grid.Window.MouseMove(Corner(grid, source[3..]));
        Assert.Equal(StandardCursorType.Cross, grid.View.CursorTypeNow);
        grid.Window.MouseDown(Corner(grid, source[3..]), MouseButton.Left);
        grid.DragTo(grid.At(over));
        Assert.Equal((SheetKit.Range(target), SheetKit.Range(source)), (grid.View.Outline, grid.Selection.Primary));
        Release(grid, grid.At(over));
        Assert.Equal(new CellDrag(CellDragKind.Fill, SheetKit.Range(source), SheetKit.Range(target)), Assert.Single(made));
        Assert.Null(grid.View.Outline);
    }

    [AvaloniaTheory]
    [InlineData("A2:B3", "B2", "D6", "C6:D7")]
    [InlineData("C4:C5", "C4", "A1", "A1:A2")]

    // It stops at the first row and column.
    [InlineData("B2:C5", "C5", "A1", "A1:B4")]
    public void TheEdgeMoves(string source, string grab, string over, string target)
    {
        using var grid = new GridWindow(new SheetKit().Fill(30).Set("H30", 1).Scene());
        var made = Record(grid);
        Select(grid, source);

        // The right edge, in the middle of a row.
        var from = grid.At(grab, 1) - new Point(1, 0);
        grid.Window.MouseMove(from);
        Assert.Equal(StandardCursorType.SizeAll, grid.View.CursorTypeNow);
        grid.Window.MouseDown(from, MouseButton.Left);
        grid.DragTo(grid.At(over));
        Assert.Equal(SheetKit.Range(target), grid.View.Outline);
        Release(grid, grid.At(over));
        Assert.Equal(new CellDrag(CellDragKind.Move, SheetKit.Range(source), SheetKit.Range(target)), Assert.Single(made));
    }

    // Ctrl, on a Mac the option key, held at the end. It may be pressed on the way.
    [AvaloniaTheory]
    [InlineData(false, RawInputModifiers.Control, true)]
    [InlineData(false, RawInputModifiers.Alt, false)]
    [InlineData(true, RawInputModifiers.Alt, true)]
    [InlineData(true, RawInputModifiers.Control, false)]
    public void AKeyMakesACopy(bool macOs, RawInputModifiers modifiers, bool isCopy)
    {
        using var grid = new GridWindow(new SheetKit().Fill(30).Set("H30", 1).Scene(), macOs);
        var made = Record(grid);
        Select(grid, "A2:B3");
        var from = grid.At("B2", 1) - new Point(1, 0);
        grid.Window.MouseDown(from, MouseButton.Left);
        grid.DragTo(grid.At("D6"));
        Assert.Equal(StandardCursorType.SizeAll, grid.View.CursorTypeNow);
        grid.Window.MouseMove(grid.At("D7"), RawInputModifiers.LeftMouseButton | modifiers);
        Assert.Equal(isCopy ? StandardCursorType.DragCopy : StandardCursorType.SizeAll, grid.View.CursorTypeNow);
        Release(grid, grid.At("D7"), modifiers);
        Assert.Equal(new CellDrag(isCopy ? CellDragKind.Copy : CellDragKind.Move, SheetKit.Range("A2:B3"), SheetKit.Range("C7:D8")), Assert.Single(made));
    }

    [AvaloniaTheory]
    [InlineData(DragStop.Escape)]
    [InlineData(DragStop.CaptureLost)]
    [InlineData(DragStop.Deactivated)]
    [InlineData(DragStop.AnotherSheet)]
    [InlineData(DragStop.AnArrowKey)]
    [InlineData(DragStop.AnEntry)]
    [InlineData(DragStop.ReleasedUnseen)]
    public void WhatStopsADragMakesNoEdit(DragStop stop)
    {
        using var grid = new GridWindow(new SheetKit().Fill(30).Scene());
        var made = Record(grid);
        IPointer? pointer = null;
        grid.View.AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, RoutingStrategies.Bubble, handledEventsToo: true);
        foreach (var isFill in new[] { true, false })
        {
            Select(grid, "A2:A3");
            grid.Window.MouseDown(isFill ? Corner(grid, "A3") : grid.At("A2", 1) - new Point(1, 0), MouseButton.Left);
            grid.DragTo(grid.At("A9"));
            Assert.NotNull(grid.View.Outline);
            switch (stop)
            {
                case DragStop.Escape:
                    grid.Press(PhysicalKey.Escape);
                    break;
                case DragStop.CaptureLost:
                    pointer!.Capture(null);
                    break;
                case DragStop.Deactivated:
                    grid.Deactivate();
                    break;
                case DragStop.AnotherSheet:
                    grid.View.Show(new SheetKit().Fill(30).Scene(), null);
                    break;
                case DragStop.AnArrowKey:
                    grid.Press(PhysicalKey.ArrowDown);
                    break;
                case DragStop.AnEntry:
                    grid.View.ShowEntry(new NoEntry(), isHere: true);
                    grid.View.HideEntry();
                    break;
                default:
                    grid.Window.MouseMove(grid.At("A8"));
                    break;
            }

            Assert.Equal((null, false), (grid.View.Outline, grid.View.IsDragging));
            Release(grid, grid.At("A9"));
            Assert.Empty(made);
        }
    }

    // A click next to the edge of one cell is a click on the cell that it meets; a range stays selected.
    [AvaloniaFact]
    public void AClickOnTheEdgeIsNoDrag()
    {
        using var grid = new GridWindow(new SheetKit().Fill(30).Set("H30", 1).Scene());
        var made = Record(grid);
        Select(grid, "B3");
        grid.Click(grid.At("C3", 0) + new Point(1, 0));
        Assert.Equal(SheetKit.Range("C3"), grid.Selection.Primary);

        // Nor does one beside the corner fill the cells next to it.
        Select(grid, "B3");
        grid.Click(grid.At("C4", 0, 0) + new Point(1, 1));
        Assert.Equal(SheetKit.Range("B3"), grid.Selection.Primary);
        Select(grid, "B3:C5");
        grid.Click(grid.At("B3", 0) + new Point(1, 0));
        Assert.Equal(SheetKit.Range("B3:C5"), grid.Selection.Primary);

        // There and back again.
        grid.Window.MouseDown(grid.At("B3", 0) + new Point(1, 0), MouseButton.Left);
        grid.DragTo(grid.At("E9"));
        grid.DragTo(grid.At("B3"));
        Release(grid, grid.At("B3"));
        Assert.Equal((0, SheetKit.Range("B3:C5")), (made.Count, grid.Selection.Primary));

        // A double click there edits the cell.
        var asked = 0;
        grid.View.EntryRequested += _ => asked++;
        Select(grid, "B7");
        grid.Click(grid.At("B7", 1) - new Point(1, 0));
        Assert.Equal(0, asked);
        grid.Click(grid.At("B7", 1) - new Point(1, 0));
        Assert.Equal((1, 0, SheetKit.Range("B7")), (asked, made.Count, grid.Selection.Primary));
    }

    [AvaloniaFact]
    public void SeveralRangesAndAnEntryHaveNoHandles()
    {
        using var grid = new GridWindow(new SheetKit().Fill(30).Set("H30", 1).Scene());
        var made = Record(grid);
        Select(grid, "B3");
        Assert.NotNull(grid.View.HandlePlace);
        grid.View.Restore(grid.Selection with { Others = [SheetKit.Range("D5")] });
        grid.Render();
        Assert.Null(grid.View.HandlePlace);
        grid.Window.MouseMove(Corner(grid, "B3"));
        Assert.Null(grid.View.CursorTypeNow);
        Select(grid, "B3");
        grid.View.ShowEntry(new NoEntry(), isHere: true);
        Assert.Null(grid.View.HandlePlace);
        grid.View.HideEntry();
        Assert.NotNull(grid.View.HandlePlace);

        // Whole columns have no corner in view, and are moved by their edge as whole ones.
        grid.Click(grid.Column(1));
        Assert.Null(grid.View.HandlePlace);
        grid.Window.MouseDown(grid.At("B3", 1) - new Point(1, 0), MouseButton.Left);
        grid.DragTo(grid.At("D6"));
        Release(grid, grid.At("D6"));
        Assert.Equal(new CellDrag(CellDragKind.Move, new(new(0, 1), new(CellRef.MaxRows - 1, 1)), new(new(0, 3), new(CellRef.MaxRows - 1, 3))), Assert.Single(made));
    }

    [AvaloniaFact]
    public void ADragOverTheEdgeOfTheViewScrolls()
    {
        using var grid = new GridWindow(new SheetKit().Fill(300).Scene());
        grid.View.DragScrollTime = TimeSpan.FromHours(1);
        var made = Record(grid);
        Select(grid, "A2");
        grid.Window.MouseDown(Corner(grid, "A2"), MouseButton.Left);
        grid.DragTo(new Point(40, grid.Window.Height + 60));
        Assert.True(grid.View.IsDragScrolling);
        var first = grid.View.Outline!.Value;
        for (var i = 0; i < 20; i++)
        {
            grid.View.DragTick();
        }

        Assert.True(grid.Scroll.Y > 0);
        var last = grid.View.Outline!.Value;
        Assert.True(last.Last.Row > first.Last.Row);
        Release(grid, new Point(40, grid.Window.Height + 60));
        Assert.Equal((CellDragKind.Fill, SheetKit.Cell("A2")), (Assert.Single(made).Kind, made[0].Target.First));
        Assert.False(grid.View.IsDragScrolling);
    }

    // With Ctrl held over the edge of a cell with a link the click follows it, as everywhere else in the cell.
    [AvaloniaFact]
    public void ALinkIsFollowedOnTheEdgeToo()
    {
        using var grid = new GridWindow(new SheetKit().Fill(30).Link("B3", "https://example.com/").Scene());
        var asked = 0;
        grid.View.LinkRequested += _ => asked++;
        Select(grid, "B3");
        grid.Click(grid.At("B3", 1) - new Point(1, 0), RawInputModifiers.Control);
        Assert.Equal((1, false), (asked, grid.View.IsDragging));
    }

    // ---- in the window ----

    private static byte[] Rows() => new XlsxBuilder().Sheet(
        "<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><v>10</v></c><c r=\"E1\"><f>A1+B1</f><v>11</v></c></row>"
        + "<row r=\"2\"><c r=\"A2\"><v>3</v></c><c r=\"B2\"><v>10</v></c></row>"
        + "<row r=\"3\"><c r=\"G3\"><f t=\"array\" ref=\"G3:G4\">A1:A2</f><v>1</v></c></row><row r=\"12\"><c r=\"H12\"><v>1</v></c></row>").Build();

    private static async Task DragAsync(EditedSheet sheet, Point from, Point to, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Point In(Point at) => sheet.Cells.TranslatePoint(at, sheet.Window)!.Value;
        sheet.Window.MouseDown(In(from), MouseButton.Left);
        sheet.Window.MouseMove(In(to), RawInputModifiers.LeftMouseButton | modifiers);
        sheet.Window.MouseUp(In(to), MouseButton.Left, modifiers);
        Pump();
        await sheet.SettleAsync();
    }

    private static Point Middle(EditedSheet sheet, string cell) => sheet.PlaceOfAny(cell).Center;

    [AvaloniaFact]
    public async Task TheFillHandleFillsAsTheEditorDoes()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Rows());
        sheet.GoTo("A1:B2");
        await DragAsync(sheet, sheet.PlaceOfAny("B2").BottomRight - new Point(1, 1), Middle(sheet, "B6"));
        var filled = Enumerable.Range(1, 6).Select(row => (sheet.Value($"A{row}"), sheet.Value($"B{row}"))).ToList();
        Assert.Equal((SheetKit.Range("A1:B6"), SheetKit.Cell("A1")), (sheet.Cells.Position.Selection.Primary, sheet.Cells.Position.Selection.Input));

        // The editor alone, with the same ranges.
        using var other = new WindowFixture();
        var alone = await EditedSheet.OpenAsync(other, Rows());
        await alone.Tab.Session.EditAsync(Nth(0), editor => editor.Fill(Nth(0), SheetKit.Range("A1:B2"), SheetKit.Range("A1:B6"), CultureInfo.InvariantCulture));
        await alone.SettleAsync();
        Assert.Equal(Enumerable.Range(1, 6).Select(row => (alone.Value($"A{row}"), alone.Value($"B{row}"))), filled);
        Assert.Equal(("11", "10"), filled[5]);
    }

    [AvaloniaFact]
    public async Task ADragIsOneEditAndEscIsNone()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Rows());
        Point Edge() => sheet.PlaceOfAny("B1").TopLeft + new Point(sheet.PlaceOfAny("B1").Width - 1, 10);
        sheet.GoTo("A1:B1");
        var from = sheet.Cells.TranslatePoint(Edge(), sheet.Window)!.Value;
        sheet.Window.MouseDown(from, MouseButton.Left);
        sheet.Window.MouseMove(sheet.Cells.TranslatePoint(Middle(sheet, "D8"), sheet.Window)!.Value, RawInputModifiers.LeftMouseButton);
        Assert.Equal(SheetKit.Range("C8:D8"), sheet.Cells.Outline);
        sheet.Press(PhysicalKey.Escape);
        sheet.Window.MouseUp(from, MouseButton.Left);
        await sheet.SettleAsync();
        Assert.Equal((0L, SheetKit.Range("A1:B1")), (sheet.Tab.Session.Status.State, sheet.Cells.Position.Selection.Primary));

        // At once again, which is no double click. The formula follows what is moved, and the moved cells are selected.
        await DragAsync(sheet, Edge(), Middle(sheet, "D8"));
        Assert.Equal((1L, string.Empty, "1", "10", "11"), (sheet.Tab.Session.Status.State, sheet.Value("A1"), sheet.Value("C8"), sheet.Value("D8"), sheet.Value("E1")));
        Assert.Equal((SheetKit.Range("C8:D8"), true), (sheet.Cells.Position.Selection.Primary, sheet.Cells.IsFocused));
        sheet.Press(PhysicalKey.Z, RawInputModifiers.Control);
        await sheet.SettleAsync();
        Assert.Equal((0L, "1", string.Empty), (sheet.Tab.Session.Status.State, sheet.Value("A1"), sheet.Value("C8")));

        sheet.GoTo("A1:B1");
        await DragAsync(sheet, Edge(), Middle(sheet, "D8"), RawInputModifiers.Control);
        Assert.Equal(("1", "1", SheetKit.Range("C8:D8")), (sheet.Value("A1"), sheet.Value("C8"), sheet.Cells.Position.Selection.Primary));
    }

    // Onto a part of an array nothing goes, and what was selected stays.
    [AvaloniaFact]
    public async Task ARefusedDragSaysWhyAndLeavesTheSelection()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Rows());
        sheet.GoTo("B2");
        await DragAsync(sheet, sheet.PlaceOfAny("B2").TopLeft + new Point(1, 10), Middle(sheet, "G4"));
        Assert.Equal((SheetsStrings.RefusedPartOfArray, SheetKit.Range("B2"), "10"), (sheet.Window.Status.Message, sheet.Cells.Position.Selection.Primary, sheet.Value("B2")));
    }

    // The cells that are seen are not where they will be.
    [AvaloniaTheory]
    [InlineData(nameof(CellDragKind.Fill))]
    [InlineData(nameof(CellDragKind.Copy))]
    [InlineData(nameof(CellDragKind.Move))]
    public async Task WhileCellsAreSlowlyMovedNoDragChangesCells(string kind)
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Rows());
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("D8");
        sheet.Window.RunCommand(SheetsCommandIds.InsertCells, "rows");
        await WaitAsync(() => sheet.Tab.Entries.IsWorking);
        sheet.GoTo("A2");
        var modifiers = kind == nameof(CellDragKind.Copy) ? RawInputModifiers.Control : RawInputModifiers.None;
        var place = sheet.PlaceOfAny("A2");
        Point In(Point at) => sheet.Cells.TranslatePoint(at, sheet.Window)!.Value;
        sheet.Window.MouseDown(In(kind == nameof(CellDragKind.Fill) ? place.BottomRight - new Point(1, 1) : place.TopLeft + new Point(1, 10)), MouseButton.Left);
        sheet.Window.MouseMove(In(Middle(sheet, "A5")), RawInputModifiers.LeftMouseButton | modifiers);
        Assert.NotNull(sheet.Cells.Outline);
        sheet.Window.MouseUp(In(Middle(sheet, "A5")), MouseButton.Left, modifiers);
        Pump();
        Assert.Equal((SheetsStrings.ReasonStillWorking, SheetKit.Range("A2")), (sheet.Window.Status.Message, sheet.Cells.Position.Selection.Primary));
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal((1L, "3", string.Empty), (sheet.Tab.Session.Status.State, sheet.Value("A2"), sheet.Value("A5")));
    }

    // The user is somewhere else when the worker is done: his place is his.
    [AvaloniaFact]
    public async Task ALateDragLeavesTheUserWhereHeIs()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Rows());
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("A1:A2");
        Point In(Point at) => sheet.Cells.TranslatePoint(at, sheet.Window)!.Value;
        sheet.Window.MouseDown(In(sheet.PlaceOfAny("A2").BottomRight - new Point(1, 1)), MouseButton.Left);
        sheet.Window.MouseMove(In(Middle(sheet, "A5")), RawInputModifiers.LeftMouseButton);
        sheet.Window.MouseUp(In(Middle(sheet, "A5")), MouseButton.Left);
        sheet.Press(PhysicalKey.ArrowRight);
        var place = sheet.Cells.Position.Selection;
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal((place, "9"), (sheet.Cells.Position.Selection, sheet.Value("A5")));
    }

    [AvaloniaFact]
    public async Task AMoveWaitsForAllSheets()
    {
        using var fixture = new WindowFixture();
        using var rest = new ManualResetEventSlim();
        fixture.HoldBack(rest, heldSheet: 1);
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row><row r=\"9\"><c r=\"H9\"><v>1</v></c></row>").Sheet("<row r=\"1\"><c r=\"A1\"><v>7</v></c></row>").Build()));
        var sheet = new EditedSheet(window, window.Workspace.Active!);
        await WaitAsync(() => sheet.Cells.Scene is { Sheet.IsComplete: true } && sheet.Cells.IsFocused);
        Point In(Point at) => sheet.Cells.TranslatePoint(at, sheet.Window)!.Value;
        sheet.GoTo("A1");
        sheet.Window.MouseDown(In(sheet.PlaceOfAny("A1").TopRight + new Point(-1, 10)), MouseButton.Left);
        sheet.Window.MouseMove(In(Middle(sheet, "C3")), RawInputModifiers.LeftMouseButton);
        sheet.Window.MouseUp(In(Middle(sheet, "C3")), MouseButton.Left);
        Pump();
        Assert.Equal(("This moves cells, so all sheets have to be read first.", false), (window.Status.Message, sheet.Tab.EntriesIfMade?.IsUnderWay == true));
        rest.Set();
        await WaitAsync(() => !sheet.Tab.IsReading);
    }

    private sealed class NoEntry : IOpenEntry
    {
        public CellEdit Edit { get; } = new(Nth(0), SheetKit.Cell("F1"), string.Empty, string.Empty, EntryMode.Edit);

        public bool TryLeave() => true;

        public void Choose(CellRange range)
        {
        }

        public void Do(EntryAction action)
        {
        }

        public void Focus()
        {
        }
    }
}
