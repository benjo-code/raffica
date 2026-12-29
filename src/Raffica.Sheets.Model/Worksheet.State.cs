namespace Raffica.Sheets.Model;

// How an edit is recorded, taken back and undone. Between Capture and SheetState.Shrink the sheet notes what each change replaces.
public sealed partial class Worksheet
{
    private SheetState? _capture;

    private IEnumerable<ICapturedList> CapturedLists => [Columns, Merges, ConditionalFormats, Validations, Hyperlinks, Tables, Unknown.Elements];

    /// <summary>
    /// Begins an edit. What it changes, wherever that is, is found by comparing afterwards, so no range is asked for: cells far from an edited one can change with it.
    /// </summary>
    internal SheetState Capture()
    {
        CheckCanChange();
        if (_capture is not null)
        {
            throw new InvalidOperationException("The edit before was not ended.");
        }

        _capture = new SheetState(this, new SheetMarks(Cells.Mark(), Formulas.Count, _view, Revision, ResultsChanged, _workbook.ChangedCells, _workbook.ChangedInputs));
        _extras.Capture = _capture;
        foreach (var list in CapturedLists)
        {
            list.Capture();
        }

        return _capture;
    }

    /// <summary>Stops noting changes, for <see cref="SheetState.Shrink"/>, and gives the lists that are others now.</summary>
    internal List<ListState> EndCapture(SheetState state)
    {
        if (_capture != state)
        {
            throw new InvalidOperationException("The edit was ended already.");
        }

        (_capture, _extras.Capture) = (null, null);
        return [.. CapturedLists.Select(list => list.EndCapture()).OfType<ListState>()];
    }

    internal void Revert(SheetState state)
    {
        var marks = state.Marks;
        IEnumerable<ListState> lists = _capture == state ? EndCapture(state) : state.Lists;
        foreach (var list in lists)
        {
            list.Revert();
        }

        foreach (var (row, info) in state.Rows)
        {
            FillRow(row, info);
        }

        foreach (var (at, extra) in state.Extras)
        {
            _extras.Fill(at, extra);
        }

        foreach (var (formula, range) in state.Arrays)
        {
            Formulas.SetRange(formula, range);
        }

        Cells.Revert(marks.Cells);
        if (state.HasMoved)
        {
            SetAnchors(s_all);
        }

        Formulas.TrimTo(marks.Formulas);
        _view = marks.View;
        (Revision, ResultsChanged) = (marks.Revision, marks.ResultsChanged);
        (_workbook.ChangedCells, _workbook.ChangedInputs) = (marks.ChangedCells, marks.ChangedInputs);
    }

    /// <summary>
    /// Undoes an edit, or does it again, from what was kept of it. That is a change as any other: the revisions rise, so that a save writes it. Results that spill over
    /// cells that get another content now go, as do those of an array formula that is replaced; the ranges that had them are given, for the calculator. So are the formulas
    /// that get another value back than they have: it is from the time of the edit, and may never have been calculated.
    /// </summary>
    /// <param name="state">What was kept of the edit.</param>
    /// <param name="told">Ranges that the calculator is told of anyway.</param>
    internal List<CellRange> Restore(SheetState state, IReadOnlyList<CellRange> told)
    {
        CheckCanChange();
        var freed = TakeArraysBack(state);
        foreach (var (id, range) in state.Arrays)
        {
            var anchor = Formulas.At(id).Anchor;
            if (Cells.Formula(anchor.Row, anchor.Col) == id)
            {
                freed.Add(RangeOf(id));
                SetArrayRange(anchor, range);
            }
            else
            {
                _capture?.KeepArray(id, RangeOf(id));
                Formulas.SetRange(id, range);
            }

            freed.Add(range);
        }

        foreach (var patch in state.Cells)
        {
            freed.AddRange(OtherResults(patch, told));
            Cells.Apply(patch);
            for (var i = 0; i < patch.Formulas?.Count; i++)
            {
                if (patch.Formulas[i] > 0)
                {
                    Formulas.SetAnchor(patch.Formulas[i] - 1, new CellRef(patch.Top + patch.Formulas.RowAt(i), patch.Col));
                }
            }
        }

        if (state.HasMoved)
        {
            _capture?.KeepMove();
        }

        if (state.View is { } view && (view.After.FrozenRows, view.After.FrozenColumns) == (_view.FrozenRows, _view.FrozenColumns))
        {
            // Only the panes are part of an edit. What is changed beside the history stays: how the sheet is shown, by the user, and the text of the XML, by a save.
            _view = view.Before with { ZoomPercent = _view.ZoomPercent, ShowGridLines = _view.ShowGridLines, RightToLeft = _view.RightToLeft };
        }

        foreach (var (row, info) in state.Rows)
        {
            _workbook.ChangedInputs |= info is { Hidden: true } != RowInfos.GetValueOrDefault(row) is { Hidden: true };
            FillRow(row, info);
        }

        foreach (var (at, extra) in state.Extras)
        {
            _extras.Fill(at, extra);
        }

        foreach (var list in state.Lists)
        {
            list.Restore();
        }

        RestoreStyles(state);
        Revision++;
        _workbook.ChangedCells |= state.HasContents;
        return freed;
    }

    /// <summary>The rows and columns that have another style of their own than before.</summary>
    /// <param name="columns">The columns before, null when they are the same.</param>
    /// <param name="rows">The rows before that are others now.</param>
    internal RestyledLines? RestyledSince(IReadOnlyList<ColumnInfo>? columns, IReadOnlyDictionary<int, RowInfo?> rows)
    {
        var restyledColumns = new List<int>();
        if (columns is not null)
        {
            var (before, now) = (ColumnStyles(columns), ColumnStyles());
            restyledColumns.AddRange(Enumerable.Range(0, before.Length).Where(col => before[col] != now[col]));
        }

        var restyled = new RestyledLines(rows.Where(row => row.Value?.Style != _rows.GetValueOrDefault(row.Key)?.Style).Select(row => row.Key), restyledColumns);
        return restyled.IsEmpty ? null : restyled;
    }

    /// <summary>
    /// Gives the cells the look they had, once their contents and the styles of rows and columns are back. A calculation changes the look of no cell, but it makes cells and
    /// empties them: a result that spills over a place without a cell gets the style of the row or column there, which the edit knows nothing of. So a cell that was not
    /// there, and holds a result now, looks as its row or column does, and one that was there for its result goes on to look as it did.
    /// </summary>
    private void RestoreStyles(SheetState state)
    {
        var results = state.Restyled is { } restyled ? Cells.CellsBeside(state.Cells, restyled) : [];
        foreach (var patch in state.Cells.Where(patch => patch.Styles is not null))
        {
            var (columnStyle, block) = (ColumnStyle(patch.Col), Cells.BlockAt(patch.Top, patch.Col));
            for (var i = 0; i < patch.Styles!.Count; i++)
            {
                var index = patch.Styles.RowAt(i);
                var at = new CellRef(patch.Top + index, patch.Col);
                var style = patch.Styles[i] switch
                {
                    CellPatch.NoCell => HasContent(block, index) ? StyleAround(at, columnStyle) : 0,
                    0 when !HasContent(block, index) && StyleAround(at, columnStyle) != 0 => CellBlock.BlankStyle,
                    var own => own,
                };
                if ((block?.Styles?[index] ?? 0) != style)
                {
                    Cells.PutStyle(at.Row, at.Col, style);
                    block = Cells.BlockAt(patch.Top, patch.Col);
                }
            }
        }

        // They come column by column.
        var (col, styleOfColumn) = (-1, 0);
        foreach (var cell in results)
        {
            if (cell.Col != col)
            {
                (col, styleOfColumn) = (cell.Col, ColumnStyle(cell.Col));
            }

            Cells.PutStyle(cell.Row, cell.Col, HasContent(Cells.BlockAt(cell.Row, cell.Col), cell.Row & CellBlock.Mask) ? StyleAround(cell, styleOfColumn) : 0);
        }

        static bool HasContent(CellBlock? block, int index) => block is not null && (block.Kinds[index] != 0 || block.FormulaAt(index) >= 0);
    }

    // Formulas whose text is the same in both states, but not their number: a shift beside a shared formula makes several of it.
    private List<CellRange> OtherResults(CellPatch patch, IReadOnlyList<CellRange> told)
    {
        var ranges = new List<CellRange>();
        if (patch.Formulas is null || patch.Values is null)
        {
            return ranges;
        }

        var block = Cells.BlockAt(patch.Top, patch.Col);
        for (var i = 0; i < patch.Formulas.Count; i++)
        {
            var index = patch.Formulas.RowAt(i);
            var at = new CellRef(patch.Top + index, patch.Col);
            if (patch.Formulas[i] == 0 || patch.Values.IndexOf(index) is not (>= 0 and var value) || told.Any(range => range.Contains(at))
                || (patch.Values[value] == (block?.Kinds[index] ?? 0) && patch.Bits![value] == CellStore.BitsOf(block, index)))
            {
                continue;
            }

            if (ranges.Count > 0 && ranges[^1].Last.Row == at.Row - 1)
            {
                ranges[^1] = ranges[^1] with { Last = at };
            }
            else
            {
                ranges.Add(new CellRange(at, at));
            }
        }

        return ranges;
    }

    private CellRange RangeOf(int formula) => Formulas.At(formula) is { More.Range: { } range } ? range : new CellRange(Formulas.At(formula).Anchor, Formulas.At(formula).Anchor);

    private bool IsLive(int formula) => Formulas.At(formula).Anchor is var anchor && Cells.Formula(anchor.Row, anchor.Col) == formula;

    private List<CellRange> TakeArraysBack(SheetState state)
    {
        var freed = new List<CellRange>();
        foreach (var id in Formulas.Ranged.Where(IsLive).ToList())
        {
            var (anchor, range) = (Formulas.At(id).Anchor, RangeOf(id));
            if (range.First == range.Last)
            {
                continue;
            }

            if (state.FormulaOf(anchor) is { } other && other != id)
            {
                EmptyResults(anchor, range, keepsExtras: true);
                freed.Add(range);
            }
            else if (!state.Arrays.ContainsKey(id) && IsDynamicArray(Formulas[id]) && state.HasContentsIn(range))
            {
                SetArrayRange(anchor, new CellRange(anchor, anchor));
                freed.Add(range);
            }
        }

        return freed;
    }
}
