using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>What the cells ask of an entry that is open.</summary>
internal interface IOpenEntry
{
    CellEdit Edit { get; }

    /// <summary>The user goes to something else. False when it cannot end, which is said, or when another sheet is shown now: whatever he did goes no further then.</summary>
    bool TryLeave();

    /// <summary>A range of the sheet that is shown was chosen for the formula.</summary>
    void Choose(CellRange range);

    /// <summary>What a key press in the box asks for that is not about its text: to end or to cancel the entry, or a move in the cells.</summary>
    void Do(EntryAction action);

    /// <summary>Gives the keyboard back to the box it was in.</summary>
    void Focus();
}

// The box over the cell with an entry, and choosing cells for a formula.
internal sealed partial class GridView
{
    // Wide enough for the caret behind the text.
    private const double CaretRoom = 4;

    private static readonly IBrush s_entryEdge = new ImmutableSolidColorBrush((uint)GridPalette.Light.Selection);
    private static readonly ImmutablePen s_chosenEdge = new(new ImmutableSolidColorBrush((uint)GridPalette.Light.Selection), 2, new ImmutableDashStyle([3, 2], 0));

    private IOpenEntry? _entry;
    private Border? _boxFrame;

    // Whether the cell of the entry is on the sheet that is shown.
    private bool _isEntryHere;

    // The cells that were chosen for the formula last. They hold as long as the entry says that a reference is being chosen.
    private GridSelection? _chosen;

    // The column in which the way with Tab began: Enter goes back to it.
    private int? _tabColumn;

    /// <summary>Something is to be entered into the cell that has the input: this text in place of its content, or its content when it is null.</summary>
    public event Action<string?>? EntryRequested;

    /// <summary>The box over the cell. It is made for the first entry.</summary>
    internal EntryTextBox? EntryBox { get; private set; }

    /// <summary>What was chosen for the formula, null when nothing is.</summary>
    internal CellRange? Chosen => _entry?.Edit.Mode == EntryMode.Point && _chosen is { } chosen ? RangeOf(chosen) : null;

    /// <summary>The cells of the sheet that is shown that were copied or cut, with a dashed outline; null for none.</summary>
    public CellRange? Copied
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                InvalidateVisual();
            }
        }
    }

    /// <summary>Asked for Esc when it has no other meaning in the cells: whether there was something to end.</summary>
    public Func<bool>? Escaped { get; set; }

    /// <summary>Shows the box for an entry, or keeps it when its cell is on another sheet than the one shown.</summary>
    /// <param name="isHere">Whether the cell of the entry is on the sheet that is shown.</param>
    public void ShowEntry(IOpenEntry entry, bool isHere)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!ReferenceEquals(entry.Edit, _entry?.Edit))
        {
            HideEntry();
            entry.Edit.Changed += OnEntryChanged;
        }

        HideNote();
        if (_drag?.Handle is not null)
        {
            EndDrag();
        }

        (_entry, _isEntryHere, _chosen) = (entry, isHere, null);
        if (isHere)
        {
            if (EntryBox is null)
            {
                MakeBox();
            }

            EntryBox!.MacOsKeys = MacOsKeys;
            EntryBox.Edit = entry.Edit;
            AutomationProperties.SetName(EntryBox, SheetsStrings.Fill(SheetsStrings.EntryBoxName, entry.Edit.Cell));
            DressBox();
        }

        PlaceBox();
        PendingChanged();
    }

    /// <summary>The entry is over. Whoever closes it has given the keyboard to somebody else before.</summary>
    public void HideEntry()
    {
        if (_entry is null)
        {
            return;
        }

        _entry.Edit.Changed -= OnEntryChanged;
        (_entry, _isEntryHere, _chosen) = (null, false, null);
        if (EntryBox is not null)
        {
            EntryBox.Edit = null;
        }

        PlaceBox();
        PendingChanged();
    }

    /// <summary>Chooses a cell or a range for the formula as the key moves.</summary>
    public void ChooseBy(GridMove move)
    {
        if (Scene is not { } scene || _entry is not { } entry)
        {
            return;
        }

        var isPage = move.Key is NavigationKey.PageUp or NavigationKey.PageDown;
        var to = GridNavigator.Move(scene.Sheet, ChosenFrom(), move.Key, move.Shift, move.Control, isPage ? RowsInView() : 0);
        Choose(entry, to);
        Reveal(to.Active);
    }

    /// <summary>Selects what was selected before, and shows it.</summary>
    public void Restore(GridSelection selection) => Select(selection, () => Reveal(selection.Input), isSaid: false);

    /// <summary>Moves as the key does.</summary>
    public void MoveBy(GridMove move) => Move(move);

    /// <summary>Likewise, and says nothing: whoever asks says more than that.</summary>
    public void MoveQuietly(GridMove move) => Move(move, isSaid: false);

    /// <summary>Whether what the user wants can be done, as far as an entry goes that is open.</summary>
    private bool MayLeave() => _entry is not { } entry || entry.TryLeave();

    private GridSelection ChosenFrom() => _entry?.Edit.Mode == EntryMode.Point && _chosen is { } chosen ? chosen : _selection;

    private void Choose(IOpenEntry entry, GridSelection to)
    {
        // The entry says first that its text is another one, and then that a reference is chosen.
        entry.Choose(RangeOf(to));
        _chosen = to;
        InvalidateVisual();
    }

    // A merge is meant by its first cell, as in Excel.
    private CellRange RangeOf(GridSelection chosen) =>
        chosen.IsOneCell(Scene!.Sheet) ? new CellRange(chosen.Primary.First, chosen.Primary.First) : chosen.Primary;

    /// <summary>A press while a formula wants a reference: what a drag goes on with.</summary>
    private GridHitKind ChooseAt(Point point, KeyModifiers modifiers)
    {
        if (_entry is not { } entry || HitFrame() is not { } frame || GridHit.Under(frame, ToPoint(point)) is not { Kind: not (GridHitKind.None or GridHitKind.Corner) } hit)
        {
            return GridHitKind.None;
        }

        var pressed = hit.Kind == GridHitKind.Cell ? hit with { Cell = FirstOf(Scene!, hit.Cell) } : hit;
        Choose(entry, GridPointer.Press(Scene!.Sheet, ChosenFrom(), pressed, modifiers.HasFlag(KeyModifiers.Shift), control: false));
        if (hit.Kind == GridHitKind.Cell)
        {
            Uncover(hit.Cell);
        }

        return hit.Kind;
    }

    private void OnEntryChanged()
    {
        if (_entry is not { } entry)
        {
            return;
        }

        if (entry.Edit.Mode != EntryMode.Point && _chosen is not null)
        {
            _chosen = null;
            InvalidateVisual();
        }

        // Who types sees what he types.
        if (_isEntryHere && _chosen is null && Scene is not null && entry.Edit.Mode != EntryMode.Point && !IsInView(entry.Edit.Cell))
        {
            Reveal(entry.Edit.Cell);
        }
    }

    private void MakeBox()
    {
        EntryBox = new EntryTextBox
        {
            TextWrapping = TextWrapping.Wrap,
            BorderThickness = default,
            CornerRadius = default,
            MinHeight = 0,
            MinWidth = 0,
            Padding = default,
            Background = Brushes.Transparent,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(EntryBox, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(EntryBox, Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden);
        EntryBox.Asked += action => _entry?.Do(action);
        _boxFrame = new Border { Child = EntryBox, BorderThickness = new Thickness(1), BorderBrush = s_entryEdge };

        // In front of the scroll bars, which are drawn over it.
        VisualChildren.Insert(VisualChildren.IndexOf(_vertical), _boxFrame);
        LogicalChildren.Add(_boxFrame);
    }

    // The text looks as it will in the cell.
    private void DressBox()
    {
        if (EntryBox is not { } box || _boxFrame is null || _entry is not { } entry || Scene is not { } scene)
        {
            return;
        }

        var look = scene.Styles.Look(scene.Sheet.StyleAt(entry.Edit.Cell));
        var ink = new ImmutableSolidColorBrush(look.Font.Color);
        (box.Foreground, box.CaretBrush) = (ink, ink);
        _boxFrame.Background = look.Fill is { } fill ? new ImmutableSolidColorBrush(fill | 0xFF000000) : s_paper;
        box.FontFamily = FamilyOf(look.Font.Family);
        box.FontSize = Math.Max(1, look.Font.SizePt * 96 / 72 * _zoom / 100);
        box.FontWeight = look.Font.Bold ? FontWeight.Bold : FontWeight.Normal;
        box.FontStyle = look.Font.Italic ? FontStyle.Italic : FontStyle.Normal;
        box.Padding = new Thickness(_zoom / 100.0, 0);
        box.VerticalContentAlignment = look.Vertical switch { VAlign.Top => VerticalAlignment.Top, VAlign.Center => VerticalAlignment.Center, _ => VerticalAlignment.Bottom };
    }

    // The cells are drawn by FontCatalog: with Carlito for Calibri and for most fonts that are not installed, and so is the entry. The other
    // font that ships, Caladea, is in the assembly of FontCatalog, where a text box cannot take it from. So the entry of a cell in Cambria has
    // the installed Cambria, and without one, as with any font with serifs that is not installed, Carlito: no serifs until the entry ends.
    private const string ShippedLetters = "avares://Raffica.Shell/Assets/Fonts#Carlito";

    // The name comes from the file: what has a meaning of its own in the name of a family is taken out of it.
    private static FontFamily FamilyOf(string name)
    {
        var plain = string.Concat(name.Where(c => !char.IsControl(c) && c is not (',' or '#' or ':' or '/' or '\\' or '?'))).Trim();
        var isShipped = plain.Length == 0 || plain.ToUpperInvariant() is "CALIBRI" or "CALIBRI LIGHT" or "CARLITO";
        return new FontFamily(isShipped ? ShippedLetters : $"{plain}, {ShippedLetters}");
    }

    private void PlaceBox()
    {
        if (_boxFrame is not null)
        {
            _boxFrame.IsVisible = _isEntryHere && Scene is not null;
            InvalidateMeasure();
            InvalidateArrange();
        }
    }

    private void ArrangeBox()
    {
        if (_boxFrame is not { IsVisible: true } frame || _entry is not { } entry || Scene is not { } scene)
        {
            return;
        }

        var merge = scene.Sheet.MergeAt(entry.Edit.Cell) ?? new CellRange(entry.Edit.Cell, entry.Edit.Cell);
        var (place, region) = PlaceOf(merge);

        // Its edge lies on the lines around the cell. It grows to the right, then down.
        var cell = new Rect(place.X - 1, place.Y - 1, place.Width + 1, place.Height + 1);
        var look = scene.Styles.Look(scene.Sheet.StyleAt(entry.Edit.Cell));
        var most = look.Wrap ? cell.Width : Math.Max(cell.Width, _view.Width - cell.X);
        frame.Measure(new Size(most, double.PositiveInfinity));
        var width = look.Wrap ? cell.Width : Math.Min(most, Math.Max(cell.Width, frame.DesiredSize.Width + CaretRoom));
        var height = Math.Min(Math.Max(cell.Height, frame.DesiredSize.Height), Math.Max(cell.Height, _view.Height - cell.Y));
        frame.Arrange(new Rect(cell.X, cell.Y, width, height));

        // It scrolls with its cell, below the headers and the frozen cells.
        var shown = new Rect(region.X - 1, region.Y - 1, _view.Width - region.X + 1, _view.Height - region.Y + 1);
        frame.Clip = new RectangleGeometry(shown.Translate(new Vector(-cell.X, -cell.Y)));
    }

    private bool IsInView(CellRef cell)
    {
        var (place, region) = PlaceOf(new CellRange(cell, cell));
        return region.Contains(place.TopLeft) && region.Contains(place.BottomRight);
    }

    /// <summary>Where a range stands in the view, scrolled out too, and the part of the view that its cells are drawn in.</summary>
    private (Rect Place, Rect Region) PlaceOf(CellRange range)
    {
        var panes = ViewPanes.Of(_geometry!, Scene!.Sheet, WantedFrame().Viewport);
        var (left, right, fromX, toX) = Along(_geometry!.Columns, panes.Across, range.First.Col, range.Last.Col);
        var (top, bottom, fromY, toY) = Along(_geometry.Rows, panes.Down, range.First.Row, range.Last.Row);
        return (new Rect(left, top, right - left, bottom - top), new Rect(fromX, fromY, Math.Max(0, toX - fromX), Math.Max(0, toY - fromY)));

        static (double Start, double End, double From, double To) Along(AxisIndex axis, ViewPane pane, int first, int last)
        {
            (first, last) = (Math.Min(first, axis.Count), Math.Min(last, axis.Count - 1));
            var (isFrozen, endsFrozen) = (first < pane.FrozenTo, last < pane.FrozenTo);
            var start = axis.Offset(first) + (isFrozen ? pane.FrozenShift : pane.BodyShift);
            var end = axis.Offset(last + 1) + (endsFrozen ? pane.FrozenShift : pane.BodyShift);
            return (start, Math.Max(start, end), isFrozen ? pane.Start : pane.Split, endsFrozen ? pane.Split : pane.End);
        }
    }

    // Around the cells that are chosen for a formula, or were copied.
    private void DrawDashed(DrawingContext context, CellRange? dashed)
    {
        if (dashed is not { } range)
        {
            return;
        }

        var (place, region) = PlaceOf(range);
        using (context.PushClip(region))
        {
            context.DrawRectangle(null, s_chosenEdge, place.Deflate(1));
        }
    }
}
