using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Raffica.Hosting;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Grid;

/// <summary>What a view shows of a sheet, to be kept while another sheet is shown.</summary>
/// <param name="ScrollX">How far the columns behind the frozen ones are scrolled, in units of the display at the zoom.</param>
/// <param name="ScrollY">Likewise for the rows.</param>
/// <param name="Zoom">In percent.</param>
internal sealed record GridPosition(GridSelection Selection, double ScrollX, double ScrollY, int Zoom)
{
    /// <summary>
    /// The sizes that the scroll was measured in. With them the first cell in view is found again when rows in front of it got another height because the
    /// sheet was read further; without them the scroll is taken as it is.
    /// </summary>
    internal GridGeometry? Sizes { get; init; }
}

/// <summary>
/// Shows one sheet: draws the part in view, scrolls and zooms. It belongs to the UI thread; only the painting of a finished frame is done elsewhere.
/// </summary>
/// <remarks>
/// The scroll that is wanted is kept apart from the one that is shown. They differ while the view is too small to scroll, while the rows that the file was
/// saved at are not read yet, and at the end of the sheet after the view grew. Only a scroll of the user makes the shown one the wanted one.
/// </remarks>
internal sealed partial class GridView : Control
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty = Border.BackgroundProperty.AddOwner<GridView>();

    private static readonly GridSelection s_firstCell = GridSelection.At(default);

    private readonly TextShaper _shaper;
    private readonly Dispatcher _dispatcher;

    private GridSelection _selection = s_firstCell;
    private int _zoom = 100;
    private GridGeometry? _geometry;
    private double _wantedX;
    private double _wantedY;

    // The cell that is to be brought into view as soon as there is room and its row was read.
    private CellRef? _target;

    static GridView() => AffectsRender<GridView>(BackgroundProperty);

    /// <param name="shaper">Shapes the text of the cells. Views of the same thread share one.</param>
    public GridView(TextShaper shaper)
    {
        ArgumentNullException.ThrowIfNull(shaper);
        _shaper = shaper;
        _dispatcher = Dispatcher;
        ClipToBounds = true;
        Focusable = true;
        AutomationProperties.SetName(this, SheetsStrings.CellsName);
        Bind(BackgroundProperty, this.GetResourceObservable("Raffica.Brush.Surface.Band"));
        AddScrollBars();
        AttachIme();
        Announcer = new LiveAnnouncer(AttachLiveRegion);
    }

    /// <summary>The scroll, the zoom or the sheet is another one. Never raised while the view is arranged or drawn.</summary>
    public event Action? PositionChanged;

    public event Action? SelectionChanged;

    /// <summary>Raised once, after the first frame was painted.</summary>
    public event Action? FirstFrameDrawn;

    /// <summary>Raised once, after the first frame with a cell of the file in it was painted: not for an empty sheet, nor for rows that are still to come.</summary>
    public event Action? FirstCellsDrawn;

    /// <summary>More of the sheet is not shown as the file has it: a frame could not be painted (<see cref="IsDrawnInPart"/>), or colour rules were left out where too many meet.</summary>
    public event Action? NotAllShown;

    /// <summary>What lies behind the scroll bars and around the sheet.</summary>
    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public SheetScene? Scene { get; private set; }

    /// <summary>The place to come back to: the wanted scroll, also while the view cannot show it.</summary>
    public GridPosition Position => new(_selection, _wantedX, _wantedY, _zoom) { Sizes = _geometry };

    /// <summary>Shows a sheet at a position, or without one where the file was saved.</summary>
    public void Show(SheetScene scene, GridPosition? position)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var sheet = scene.Sheet;
        EndDrag();
        _target = null;
        _wheelZoomRemainder = 0;
        _zoom = Math.Clamp(position?.Zoom ?? sheet.ZoomPercent, ZoomSteps.Least, ZoomSteps.Most);
        _selection = position?.Selection ?? GridSelection.At(sheet.ActiveCell ?? default);
        var geometry = Measure(scene, _zoom);
        if (position is not null)
        {
            (_wantedX, _wantedY) = (Usable(position.ScrollX), Usable(position.ScrollY));
            if (position.Sizes is { } sizes)
            {
                Carry(sizes, geometry, sheet);
            }
        }
        else
        {
            (_wantedX, _wantedY) = sheet.ScrollStart is { } start
                ? (Behind(geometry.Columns, sheet.FrozenTo.Col, start.Col), Behind(geometry.Rows, sheet.FrozenTo.Row, start.Row))
                : (0, 0);
        }

        _losses = new Losses();
        _tabColumn = null;
        HideNote();
        SetScene(scene, geometry);
        LastFrame = null;
        Settle();
        PositionChanged?.Invoke();
        SelectionChanged?.Invoke();

        static double Usable(double scroll) => double.IsFinite(scroll) ? Math.Max(0, scroll) : 0;

        static double Behind(AxisIndex axis, int frozen, int start) =>
            Math.Max(0, axis.Offset(Math.Min(start, axis.Count)) - axis.Offset(Math.Min(frozen, axis.Count)));
    }

    /// <summary>Shows no sheet until the next <see cref="Show"/>. The view stays where it is and keeps the keyboard.</summary>
    public void Clear()
    {
        if (Scene is null)
        {
            return;
        }

        EndDrag();
        HideNote();
        (Scene, _geometry, _builder, LastFrame, _target, _lastLink) = (null, null, null, null, null, null);
        (_plain, _besides, _tabColumn) = (null, null, null);
        (_selection, _wantedX, _wantedY, _wheelZoomRemainder) = (s_firstCell, 0, 0, 0);
        ClearBars();
        InvalidateVisual();
        PositionChanged?.Invoke();
        SelectionChanged?.Invoke();
    }

    /// <summary>Shows a newer capture of the same sheet. The first cell in view stays the first, whatever the rows in front of it measure now.</summary>
    public void Update(SheetScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (_geometry is null)
        {
            Show(scene, null);
            return;
        }

        Change(() =>
        {
            var geometry = Measure(scene, _zoom);
            Carry(_geometry, geometry, scene.Sheet);
            SetScene(scene, geometry);
        });
        AnnounceMark(scene);
    }

    /// <summary>Selects a range and brings its first cell into view, at once or when its row was read.</summary>
    public void GoTo(CellRange range)
    {
        if (!MayLeave() || Scene is not { } scene)
        {
            return;
        }

        EndDrag();
        Select(Taken(scene, range), () => Change(() => _target = range.First), isSaid: false);

        // Who asks for a place hears where he is, also when he was there already.
        Announce(_selection);
    }

    /// <summary>The selection of a range alone, with the merges that it meets.</summary>
    private GridSelection Taken(SheetScene scene, CellRange range)
    {
        var to = GridPointer.Press(scene.Sheet, _selection, new GridHit(GridHitKind.Cell, range.First), shift: false, control: false);
        return range.Last == range.First ? to : GridPointer.Drag(scene.Sheet, to, GridHitKind.Cell, range.Last);
    }

    /// <summary>The sizes of a sheet at a zoom, by the width of the digits of the font that its columns are measured in.</summary>
    private GridGeometry Measure(SheetScene scene, int zoom)
    {
        var font = scene.Styles.Default.Font;
        return GridGeometry.Of(scene.Sheet, zoom / 100.0, _shaper.MaxDigitWidth(font, (float)(font.SizePt * 96 / 72)), _geometry);
    }

    private void SetScene(SheetScene scene, GridGeometry geometry)
    {
        Scene = scene;
        _geometry = geometry;
        _builder = null;
        _lastLink = null;
        _isStale = true;
        InvalidateVisual();
        DressBox();
        PlaceBox();
    }

    /// <summary>Changes the state, shows it and says so when the position is another one afterwards.</summary>
    private void Change(Action change)
    {
        var before = (_wantedX, _wantedY, _zoom);
        change();
        Settle();
        if (before != (_wantedX, _wantedY, _zoom))
        {
            PositionChanged?.Invoke();
        }
    }
}
