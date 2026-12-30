using Avalonia.Input;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>What a key press asks of <see cref="GridNavigator"/>.</summary>
internal readonly record struct GridMove(NavigationKey Key, bool Shift = false, bool Control = false);

/// <summary>The keys of the grid. Those of commands (Ctrl+A among them) are in the catalog of the window, which sees a key first.</summary>
internal static class GridKeys
{
    private const KeyModifiers Relevant = KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta;

    /// <summary>
    /// The move of a key press, or null. Ctrl, on macOS Cmd, goes to the edges; the column is selected with Ctrl+Space on every system, because Cmd+Space belongs to macOS. A key with Alt is
    /// none: AltGr, which arrives as Ctrl and Alt, types a character.
    /// </summary>
    public static GridMove? For(Key key, KeyModifiers modifiers, bool macOs)
    {
        modifiers &= Relevant;
        if (key == Key.Space)
        {
            return modifiers switch
            {
                KeyModifiers.Control => new GridMove(NavigationKey.SelectColumn),
                KeyModifiers.Shift => new GridMove(NavigationKey.SelectRow),
                _ => null,
            };
        }

        var command = macOs ? KeyModifiers.Meta : KeyModifiers.Control;
        var (shift, control) = (modifiers.HasFlag(KeyModifiers.Shift), modifiers.HasFlag(command));
        if ((modifiers & ~(command | KeyModifiers.Shift)) != 0)
        {
            return null;
        }

        return key switch
        {
            Key.Left => new GridMove(NavigationKey.Left, shift, control),
            Key.Right => new GridMove(NavigationKey.Right, shift, control),
            Key.Up => new GridMove(NavigationKey.Up, shift, control),
            Key.Down => new GridMove(NavigationKey.Down, shift, control),
            Key.Home => new GridMove(NavigationKey.Home, shift, control),
            Key.End => new GridMove(NavigationKey.End, shift, control),

            // With the command key they go to another sheet, document or app.
            Key.PageUp when !control => new GridMove(NavigationKey.PageUp, shift),
            Key.PageDown when !control => new GridMove(NavigationKey.PageDown, shift),
            Key.Enter when !control => new GridMove(NavigationKey.Enter, shift),
            Key.Tab when !control => new GridMove(NavigationKey.Tab, shift),
            _ => null,
        };
    }
}

// Moving and selecting with keys.
internal sealed partial class GridView
{
    /// <summary>Whether the keys and the wheel are those of a Mac (tests set it to run both on any system).</summary>
    internal bool MacOsKeys { get; set; } = OperatingSystem.IsMacOS();

    /// <summary>How often a key or the pointer was pressed in the cells.</summary>
    internal int Acts { get; private set; }

    /// <summary>Selects the filled cells around the active one, and when they are selected already the whole sheet. Nothing scrolls.</summary>
    public void SelectAll()
    {
        if (MayLeave())
        {
            Move(new GridMove(NavigationKey.SelectAll, Control: true));
        }
    }

    /// <summary>Goes to the last cell with something in it, or back to the first one, as Ctrl+End and Ctrl+Home do. False when it was selected already.</summary>
    internal bool Jump(bool toEnd)
    {
        var before = _selection;
        Move(new GridMove(toEnd ? NavigationKey.End : NavigationKey.Home, Control: true));
        return _selection != before;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
        {
            return;
        }

        Acts++;
        OnFollowKey(e.Key, isHeld: true);
        OnCopyKey(e.Key, isHeld: true);
        HideNote();
        if (e.Key == Key.Escape && IsDragging)
        {
            e.Handled = true;
            FinishDrag();
        }
        else if (_entry is not null)
        {
            // Its box is about to take the keyboard back.
        }
        else if (e is { Key: Key.Escape, KeyModifiers: KeyModifiers.None })
        {
            e.Handled = Escaped?.Invoke() == true;
        }
        else if (EntryKeys.Opens(e.Key, e.KeyModifiers, e.KeySymbol, MacOsKeys) is { } opening)
        {
            e.Handled = true;
            EntryRequested?.Invoke(opening == EntryOpening.Edit ? null : string.Empty);
        }
        else if (GridKeys.For(e.Key, e.KeyModifiers, MacOsKeys) is { } move)
        {
            // Also when there is nothing to move in or no further: Tab and the arrows stay in the grid, F6 leaves it.
            e.Handled = true;
            Move(move);
        }
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (!e.Handled && _entry is null && e.Text is { Length: > 0 } text && !char.IsControl(text[0]))
        {
            e.Handled = true;
            Acts++;
            HideNote();
            EntryRequested?.Invoke(text);
        }
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);

        // As long as an entry is open, whoever comes to the cells comes to its box. The boxes themselves are below this control.
        if (ReferenceEquals(e.Source, this))
        {
            _entry?.Focus();
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        OnFollowKey(e.Key, isHeld: false);
        OnCopyKey(e.Key, isHeld: false);
    }

    private void Move(GridMove move, bool isSaid = true)
    {
        if (Scene is not { } scene)
        {
            return;
        }

        EndDrag();
        var isPage = move.Key is NavigationKey.PageUp or NavigationKey.PageDown;
        var isRound = move.Key is NavigationKey.Enter or NavigationKey.Tab;
        var from = move.Shift ? _selection.Active : _selection.Input;
        var before = AreWhole(Extended(_selection));

        // Enter after Tab goes to the next row, to the column in which the way with Tab began.
        var isOneCell = _selection.IsOneCell(scene.Sheet) && _selection.Others.Count == 0;
        var tabColumn = isRound && isOneCell ? _tabColumn : null;
        var start = move.Key == NavigationKey.Enter && tabColumn is { } column ? GridSelection.At(_selection.Input with { Col = column }) : _selection;
        var to = GridNavigator.Move(scene.Sheet, start, move.Key, move.Shift, move.Control, isPage ? RowsInView() : 0);
        Select(to, () =>
        {
            if (move.Key is NavigationKey.SelectColumn or NavigationKey.SelectRow or NavigationKey.SelectAll)
            {
                Stay();
                return;
            }

            // The corner of whole columns or rows is at the end of the sheet. What was added to them is shown, the way along them stays. A range that the key itself made
            // whole, in a sheet that is filled to its end, is one of cells: there the user went to the corner.
            var after = AreWhole(to.Primary);
            var (areColumns, areRows) = (before.AreColumns && after.AreColumns, before.AreRows && after.AreRows);
            if (move.Shift && !isRound && (areColumns || areRows))
            {
                AddLines(to.Active, areColumns, areRows, isPage ? from.Row : null);
                return;
            }

            // Enter and Tab move the cell that has the input inside a selection, every other key the active corner.
            Reveal(isRound ? to.Input : to.Active, isPage ? from.Row : null);
        }, isSaid);

        // Shift+Tab goes back on that way, and in front of its beginning it begins there.
        _tabColumn = move.Key != NavigationKey.Tab || !isOneCell ? null
            : move.Shift ? (tabColumn is { } begin ? Math.Min(begin, _selection.Input.Col) : null)
            : tabColumn ?? from.Col;
    }

    /// <summary>Shows the row or the column that a key added to whole ones.</summary>
    /// <param name="cell">The active corner.</param>
    /// <param name="areColumns">Whether the columns are whole, so that nothing scrolls down.</param>
    /// <param name="areRows">Whether the rows are whole, so that nothing scrolls across.</param>
    /// <param name="pageFrom">For a page key the row that it went from.</param>
    private void AddLines(CellRef cell, bool areColumns, bool areRows, int? pageFrom)
    {
        var shown = Shown;
        if (pageFrom is { } row && !areColumns)
        {
            shown = shown with { ScrollY = TurnedPage(row, cell.Row) ?? shown.ScrollY };
        }

        var (x, y) = GridScroll.Uncover(_geometry!, Scene!.Sheet, shown, cell);
        ScrollTo(areRows ? _shownX : x, areColumns ? _shownY : y);
    }

    /// <summary>The range that a key with Shift extends: the one with the cell that has the input, which Enter and Tab can take to another than the last.</summary>
    private static CellRange Extended(GridSelection selection) =>
        selection.Primary.Contains(selection.Input) ? selection.Primary : selection.Others.FirstOrDefault(other => other.Contains(selection.Input), selection.Primary);

    private static (bool AreColumns, bool AreRows) AreWhole(CellRange range) =>
        (range.First.Row == 0 && range.Last.Row == CellRef.MaxRows - 1, range.First.Col == 0 && range.Last.Col == CellRef.MaxColumns - 1);

    /// <summary>How many of the rows that scroll are in view with all of their height, at least one.</summary>
    private int RowsInView()
    {
        var (rows, sheet) = (_geometry!.Rows, Scene!.Sheet);
        var start = rows.Offset(Math.Min(sheet.FrozenTo.Row, rows.Count)) + _shownY;
        var end = start + GridScroll.Room(_geometry, sheet, Shown).Y;
        var (first, last) = (rows.IndexAt(start + Near), rows.IndexAt(end - Near));
        if (first < 0 || last < first)
        {
            return 1;
        }

        // By the stretches of shown rows: a million hidden ones cost nothing.
        var count = rows.Shown().TakeWhile(s => s.First <= last).Sum(s => Math.Max(0, Math.Min(s.Last, last) - Math.Max(s.First, first) + 1));
        count -= rows.Offset(first) < start - Near ? 1 : 0;
        count -= rows.Offset(last + 1) > end + Near ? 1 : 0;
        return Math.Max(1, count);
    }

    /// <summary>The scroll down that is moved by as much as the cell went, so that the cell keeps its place on screen. A cell that was not in view has none: null.</summary>
    private double? TurnedPage(int from, int to)
    {
        var (rows, sheet) = (_geometry!.Rows, Scene!.Sheet);
        var body = Math.Min(sheet.FrozenTo.Row, rows.Count);
        if (from < body || from >= rows.Count || to >= rows.Count)
        {
            return null;
        }

        var place = rows.Offset(from) - rows.Offset(body) - _shownY;
        return place > -rows.Size(from) && place < GridScroll.Room(_geometry, sheet, Shown).Y ? Math.Max(0, _shownY + rows.Offset(to) - rows.Offset(from)) : null;
    }

    /// <summary>Selects something else and scrolls; both are done when it is said.</summary>
    /// <param name="isSaid">Whether a screen reader hears of it.</param>
    private void Select(GridSelection to, Action scroll, bool isSaid = true)
    {
        var before = _selection;
        var isAnother = to != before;
        if (isAnother)
        {
            _selection = to;
            _tabColumn = null;
            _isSelectionStale = true;
            _ime?.Moved();
            HideNote();
            InvalidateVisual();
        }

        scroll();
        if (isAnother)
        {
            SelectionChanged?.Invoke();
            if (isSaid)
            {
                Announce(before);
            }
        }
    }

    /// <summary>Brings a cell into view, as far as its row was read by now: a later row moves nothing.</summary>
    /// <param name="pageFrom">For a page key the row that it went from.</param>
    private void Reveal(CellRef cell, int? pageFrom = null) => Change(() =>
    {
        if (pageFrom is { } row)
        {
            _wantedY = TurnedPage(row, cell.Row) ?? _wantedY;
        }

        _target = cell;
        Settle();
        _target = null;
    });

    /// <summary>Shows a cell that the pointer is on as far as its row and its column are cut off. The merge it is in and the rest of the selection scroll nothing.</summary>
    private void Uncover(CellRef cell)
    {
        var (x, y) = GridScroll.Uncover(_geometry!, Scene!.Sheet, Shown, cell);
        ScrollTo(x, y);
    }

    /// <summary>What is shown is what is wanted, whatever is read later.</summary>
    private void Stay() => ScrollTo(_shownX, _shownY);
}
