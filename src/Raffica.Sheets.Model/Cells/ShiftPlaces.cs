namespace Raffica.Sheets.Model;

/// <summary>
/// Where the cells of a sheet go when others are inserted or deleted: along the rows (up and down) or along the columns. A <see cref="ShiftKind.Move"/> is not one of
/// these.
/// </summary>
internal readonly struct ShiftPlaces
{
    public ShiftPlaces(Shift shift)
    {
        IsInsert = shift.Kind is ShiftKind.InsertRows or ShiftKind.InsertColumns or ShiftKind.InsertCellsDown or ShiftKind.InsertCellsRight;
        AlongRows = shift.Kind is ShiftKind.InsertRows or ShiftKind.DeleteRows or ShiftKind.InsertCellsDown or ShiftKind.DeleteCellsUp;
        IsWhole = shift.Kind is ShiftKind.InsertRows or ShiftKind.DeleteRows or ShiftKind.InsertColumns or ShiftKind.DeleteColumns;
        if (shift.Kind == ShiftKind.Move)
        {
            throw new ArgumentException("A move has two places.", nameof(shift));
        }

        var (first, last) = shift.Area;
        Area = !IsWhole ? shift.Area
            : AlongRows ? new CellRange(first with { Col = 0 }, last with { Col = CellRef.MaxColumns - 1 })
            : new CellRange(first with { Row = 0 }, last with { Row = CellRef.MaxRows - 1 });
    }

    public bool IsInsert { get; }

    /// <summary>Whether the cells go up or down, and not to the left or right.</summary>
    public bool AlongRows { get; }

    /// <summary>Whether whole rows or columns come or go, with what they have of their own.</summary>
    public bool IsWhole { get; }

    /// <summary>The cells that come or go.</summary>
    public CellRange Area { get; }

    /// <summary>How many rows or columns come or go.</summary>
    public int Count => AlongRows ? Area.Rows : Area.Columns;

    /// <summary>The first row or column that comes or goes.</summary>
    public int First => Along(Area.First);

    /// <summary>The number of rows or columns of a sheet along the shift.</summary>
    public int Limit => AlongRows ? CellRef.MaxRows : CellRef.MaxColumns;

    /// <summary>Every cell that may be another one afterwards: from the first that comes or goes to the end of the sheet.</summary>
    public CellRange Region => AlongRows ? Area with { Last = Area.Last with { Row = CellRef.MaxRows - 1 } } : Area with { Last = Area.Last with { Col = CellRef.MaxColumns - 1 } };

    /// <summary>The cells that leave the sheet when others are inserted.</summary>
    public CellRange PushedOff => AlongRows
        ? Area with { First = Area.First with { Row = Math.Max(First, CellRef.MaxRows - Count) }, Last = Area.Last with { Row = CellRef.MaxRows - 1 } }
        : Area with { First = Area.First with { Col = Math.Max(First, CellRef.MaxColumns - Count) }, Last = Area.Last with { Col = CellRef.MaxColumns - 1 } };

    /// <summary>The shift that brings the cells back to where they were.</summary>
    public static Shift Inverse(Shift shift) => shift with
    {
        Kind = shift.Kind switch
        {
            ShiftKind.InsertRows => ShiftKind.DeleteRows,
            ShiftKind.DeleteRows => ShiftKind.InsertRows,
            ShiftKind.InsertColumns => ShiftKind.DeleteColumns,
            ShiftKind.DeleteColumns => ShiftKind.InsertColumns,
            ShiftKind.InsertCellsDown => ShiftKind.DeleteCellsUp,
            ShiftKind.DeleteCellsUp => ShiftKind.InsertCellsDown,
            ShiftKind.InsertCellsRight => ShiftKind.DeleteCellsLeft,
            ShiftKind.DeleteCellsLeft => ShiftKind.InsertCellsRight,
            _ => throw new ArgumentException("A move is taken back by another move.", nameof(shift)),
        },
    };

    /// <summary>The row or column of a cell along the shift.</summary>
    public int Along(CellRef at) => AlongRows ? at.Row : at.Col;

    /// <summary>Where a row or column goes, -1 when it is deleted or leaves the sheet.</summary>
    public int MoveLine(int line) =>
        line < First ? line
        : IsInsert ? (line + Count < Limit ? line + Count : -1)
        : line < First + Count ? -1 : line - Count;

    /// <summary>Where a cell goes; false when it is deleted or leaves the sheet.</summary>
    public bool TryMove(CellRef at, out CellRef to)
    {
        to = at;
        if (!(AlongRows ? at.Col >= Area.First.Col && at.Col <= Area.Last.Col : at.Row >= Area.First.Row && at.Row <= Area.Last.Row))
        {
            return true;
        }

        var line = MoveLine(Along(at));
        to = AlongRows ? at with { Row = line } : at with { Col = line };
        return line >= 0;
    }

    /// <summary>The places that the cells of a range go to, as few ranges as there are pieces that stay together.</summary>
    public void Move(CellRange range, List<CellRange> pieces)
    {
        if (!range.Overlaps(Region))
        {
            pieces.Add(range);
            return;
        }

        // Beside the shifted cells.
        var (first, last) = range;
        if (AlongRows)
        {
            if (first.Col < Area.First.Col)
            {
                pieces.Add(new CellRange(first, last with { Col = Area.First.Col - 1 }));
            }

            var (from, to) = (first with { Col = Math.Max(first.Col, Area.First.Col) }, last with { Col = Math.Min(last.Col, Area.Last.Col) });
            MoveAlong(from, to, pieces);
            if (last.Col > Area.Last.Col)
            {
                pieces.Add(new CellRange(first with { Col = Area.Last.Col + 1 }, last));
            }
        }
        else
        {
            if (first.Row < Area.First.Row)
            {
                pieces.Add(new CellRange(first, last with { Row = Area.First.Row - 1 }));
            }

            var (from, to) = (first with { Row = Math.Max(first.Row, Area.First.Row) }, last with { Row = Math.Min(last.Row, Area.Last.Row) });
            MoveAlong(from, to, pieces);
            if (last.Row > Area.Last.Row)
            {
                pieces.Add(new CellRange(first with { Row = Area.Last.Row + 1 }, last));
            }
        }
    }

    // A piece whose cells are all shifted along the same rows or columns.
    private void MoveAlong(CellRef first, CellRef last, List<CellRange> pieces)
    {
        var (from, to) = (Along(first), Along(last));
        if (from < First)
        {
            pieces.Add(With(first, last, from, Math.Min(to, First - 1)));
        }

        if (IsInsert)
        {
            var (start, end) = (Math.Max(from, First) + Count, Math.Min(to + Count, Limit - 1));
            if (to >= First && start <= end)
            {
                pieces.Add(With(first, last, start, end));
            }
        }
        else if (to >= First + Count)
        {
            var piece = With(first, last, Math.Max(from, First + Count) - Count, to - Count);

            // What was before the gap and what was behind it are one again.
            if (from < First)
            {
                pieces[^1] = With(first, last, from, to - Count);
            }
            else
            {
                pieces.Add(piece);
            }
        }
    }

    private CellRange With(CellRef first, CellRef last, int from, int to) =>
        AlongRows ? new CellRange(first with { Row = from }, last with { Row = to }) : new CellRange(first with { Col = from }, last with { Col = to });
}
