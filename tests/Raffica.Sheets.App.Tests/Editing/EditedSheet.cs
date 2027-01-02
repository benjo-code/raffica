using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Editing;

/// <summary>The page of a file, and what a user does there.</summary>
internal sealed class EditedSheet(SheetsWindow window, SheetsTab tab)
{
    /// <summary>Opens a workbook and waits until its cells have the keyboard.</summary>
    /// <param name="isWhole">Whether to wait for the last row of the first sheet too.</param>
    /// <param name="prepare">Called with the file before it is read.</param>
    /// <param name="seams">What the test holds of the session.</param>
    public static async Task<EditedSheet> OpenAsync(
        WindowFixture fixture, byte[] content, string culture = "", bool isWhole = true, string name = "a.xlsx", Action<XlsxFile>? prepare = null, SessionSeams? seams = null)
    {
        fixture.BeforeShow += window => window.Flow.Opener = (path, isCsv, csv, token) => WorkbookSession.OpenAsync(
            path,
            isCsv,
            csv,
            CultureInfo.GetCultureInfo(culture),
            new DateOnly(2026, 12, 25),
            null,
            p =>
            {
                var file = XlsxFile.Open(p);
                prepare?.Invoke(file);
                return file;
            },
            token,
            seams: seams);
        var window = await fixture.ShowWithAsync(fixture.NewFile(name, content));
        var tab = window.Workspace.Active!;
        SetKeys(tab, fixture.IsMac);
        await WaitAsync(() => tab.View.Cells.Scene is { } scene && (!isWhole || scene.Sheet.IsComplete));
        Layout(window);
        await WaitAsync(() => tab.View.Cells.IsFocused || window.Host.IsOpen);
        return new EditedSheet(window, tab);
    }

    /// <summary>Opens a text file with one text and waits until its bar has its lists.</summary>
    public static async Task<EditedSheet> OpenTextAsync(WindowFixture fixture)
    {
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv"));
        var sheet = new EditedSheet(window, window.Workspace.Active!);
        SetKeys(sheet.Tab, fixture.IsMac);
        await WaitAsync(() => sheet.Cells.Scene is { Sheet.IsComplete: true } && sheet.Cells.IsFocused && sheet.Tab.Session.IsIdle && !sheet.Tab.IsReading);
        await WaitAsync(() => sheet.Tab.View.FixBar is FixBar { Separators: not null });
        return sheet;
    }

    public SheetsWindow Window { get; } = window;

    public SheetsTab Tab { get; } = tab;

    public GridView Cells => Tab.View.Cells;

    public EntryTextBox Box => Cells.EntryBox!;

    public Border Frame => (Border)Box.GetVisualParent()!;

    public EntryTextBox Bar => ((FormulaBar)Tab.View.FormulaBar!).ContentBox;

    /// <summary>Ctrl, or Cmd with the keys of a Mac.</summary>
    public RawInputModifiers Command => Cells.MacOsKeys ? RawInputModifiers.Meta : RawInputModifiers.Control;

    public CellEdit? Entry => Tab.EntriesIfMade?.Edit;

    // In the app the cells and the formula bar ask the system.
    internal static void SetKeys(SheetsTab tab, bool isMac)
    {
        tab.View.Cells.MacOsKeys = isMac;
        ((FormulaBar)tab.View.FormulaBar!).ContentBox.MacOsKeys = isMac;
    }

    public void GoTo(string range)
    {
        Cells.GoTo(SheetKit.Range(range));
        Pump();
    }

    public void Type(string text)
    {
        foreach (var c in text)
        {
            Window.KeyTextInput(c.ToString());
            Pump();
        }
    }

    public void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None) => WindowFixture.Press(Window, key, modifiers);

    /// <summary>Where a cell stands in the view of the cells.</summary>
    public Rect PlaceOf(string cell)
    {
        Layout(Window);
        Window.CaptureRenderedFrame()?.Dispose();
        var bounds = BoxOf(cell).Bounds;
        return new Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
    }

    public string Drawn(string cell) => BoxOf(cell).Text;

    public void Click(string cell, bool isSecond = false)
    {
        var at = PointIn(cell);
        if (!isSecond)
        {
            // Two clicks soon after each other are a double click also when nobody meant it: those of a test come from elsewhere in between.
            Window.MouseMove(new Point(1, 1));
        }

        Window.MouseDown(at, MouseButton.Left);
        Window.MouseUp(at, MouseButton.Left);
        Pump();
    }

    public void Drag(string from, string to)
    {
        Window.MouseDown(PointIn(from), MouseButton.Left);
        Window.MouseMove(PointIn(to), RawInputModifiers.LeftMouseButton);
        Pump();
        Window.MouseUp(PointIn(to), MouseButton.Left);
        Pump();
    }

    /// <summary>The worker does nothing until the gate is open.</summary>
    public Task<EditReply> HoldWorker(ManualResetEventSlim gate) => Tab.Session.EditAsync(Nth(0), _ =>
    {
        gate.Wait(TimeSpan.FromSeconds(60));
        return new EditOutcome(EditRefusal.Nothing, []);
    });

    /// <summary>Ends when everything that was entered is in the workbook and shown.</summary>
    public async Task SettleAsync()
    {
        await WaitAsync(() => Tab.EntriesIfMade?.IsUnderWay != true && Tab.Session.IsIdle);
        Layout(Window);
        Assert.Equal(0, Tab.Session.Faults);
    }

    public CellValue Cell(string cell) => Cells.Scene!.Sheet.Cells.Get(SheetKit.Cell(cell).Row, SheetKit.Cell(cell).Col);

    public CellKind Kind(string cell) => Cell(cell).Kind;

    public string Value(string cell) => Cell(cell) is { Kind: CellKind.Text } text ? text.Text! : Cell(cell).Kind == CellKind.Empty ? string.Empty : Cell(cell).Number.ToString(CultureInfo.InvariantCulture);

    private Raffica.Sheets.Grid.CellBox BoxOf(string cell)
    {
        var frame = Cells.LastFrame!;
        var body = frame.Regions.Where(region => region.Kind == Raffica.Sheets.Grid.RegionKind.Body).SelectMany(region => region.Cells);
        return body.Single(box => box.Cell == SheetKit.Cell(cell));
    }

    /// <summary>Where a cell stands in the view of the cells, also an empty one, which has no box.</summary>
    public Rect PlaceOfAny(string cell)
    {
        Layout(Window);
        Window.CaptureRenderedFrame()?.Dispose();
        var (at, regions) = (SheetKit.Cell(cell), Cells.LastFrame!.Regions);
        var column = regions.Where(region => region.Kind == Raffica.Sheets.Grid.RegionKind.ColumnHeaders).SelectMany(region => region.Cells).Single(box => box.Cell.Col == at.Col).Bounds;
        var row = regions.Where(region => region.Kind == Raffica.Sheets.Grid.RegionKind.RowHeaders).SelectMany(region => region.Cells).Single(box => box.Cell.Row == at.Row).Bounds;
        return new Rect(column.Left, row.Top, column.Width, row.Height);
    }

    private Point PointIn(string cell)
    {
        return Cells.TranslatePoint(PlaceOfAny(cell).Center, Window)!.Value;
    }
}
