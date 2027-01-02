using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.SheetsApp.Tests.Grid;

/// <summary>A grid view that has the keyboard in a window of its own, with the keys of one platform.</summary>
internal sealed class GridWindow : IDisposable
{
    public GridWindow(SheetScene scene, bool macOs = false, double height = 500)
    {
        View = new GridView(SheetKit.Shaper()) { MacOsKeys = macOs };
        View.Show(scene, null);
        Window = new Window { Width = 700, Height = height, Content = View, SizeToContent = SizeToContent.Manual };
        Window.Show();
        View.Focus();
        Render();
    }

    public Window Window { get; }

    public GridView View { get; }

    /// <summary>The modifier of the everyday commands.</summary>
    public RawInputModifiers Command => View.MacOsKeys ? RawInputModifiers.Meta : RawInputModifiers.Control;

    public GridSelection Selection => View.Position.Selection;

    public (double X, double Y) Scroll => (View.Position.ScrollX, View.Position.ScrollY);

    public GridFrame Frame
    {
        get
        {
            Render();
            return View.LastFrame ?? throw new InvalidOperationException("no frame");
        }
    }

    public void Render()
    {
        WindowFixture.Pump();
        Window.CaptureRenderedFrame()?.Dispose();
    }

    public void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.KeyPressQwerty(key, modifiers);
        Window.KeyReleaseQwerty(key, modifiers);
    }

    public void Click(Point point, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.MouseDown(point, MouseButton.Left, modifiers);
        Window.MouseUp(point, MouseButton.Left, modifiers);
    }

    /// <summary>Moves the pointer with the left button held.</summary>
    public void DragTo(Point point) => Window.MouseMove(point, RawInputModifiers.LeftMouseButton);

    /// <summary>A place inside a cell that is in view, by default its middle.</summary>
    public Point At(string cell, double x = 0.5, double y = 0.5)
    {
        var at = SheetKit.Cell(cell);
        return new Point(Column(at.Col, x).X, Row(at.Row, y).Y);
    }

    public Point Column(int column, double x = 0.5)
    {
        var box = Header(RegionKind.ColumnHeaders, b => b.Cell.Col == column);
        return new Point(box.Bounds.Left + (box.Bounds.Width * x), 8);
    }

    public Point Row(int row, double y = 0.5)
    {
        var box = Header(RegionKind.RowHeaders, b => b.Cell.Row == row);
        return new Point(8, box.Bounds.Top + (box.Bounds.Height * y));
    }

    /// <summary>The numbers of the rows that are in view with all of their height, behind the frozen ones.</summary>
    public IReadOnlyList<int> WholeRows()
    {
        var headers = Frame.Regions.Last(r => r.Kind == RegionKind.RowHeaders);
        return [.. headers.Cells.Where(b => b.Bounds.Top >= headers.Clip.Top - 0.5 && b.Bounds.Bottom <= headers.Clip.Bottom + 0.5).Select(b => b.Cell.Row)];
    }

    public bool IsWhole(string cell) => WholeRows().Contains(SheetKit.Cell(cell).Row);

    /// <summary>The system tells the window that another one is active now.</summary>
    public void Deactivate() => Deactivate(Window);

    public static void Deactivate(Window window) => Tell(window, "Deactivated");

    /// <summary>Another program is active now, as Windows tells it: behind the word to the window the control that had the keyboard loses it, to nobody.</summary>
    public static void GoToAnotherProgram(Window window)
    {
        Tell(window, "Deactivated");
        Tell(window, "LostFocus");
    }

    /// <summary>The window is active again, and the control that had the keyboard gets it back.</summary>
    public static void ComeBack(Window window) => Tell(window, "Activated");

    private static void Tell(Window window, string what)
    {
        var impl = window.PlatformImpl!;
        ((Action)impl.GetType().GetProperty(what)!.GetValue(impl)!)();
        WindowFixture.Pump();
    }

    public void Dispose() => Window.Close();

    private CellBox Header(RegionKind kind, Func<CellBox, bool> isIt) => Frame.Regions.Where(r => r.Kind == kind).SelectMany(r => r.Cells).Single(isIt);
}
