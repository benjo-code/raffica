namespace Raffica.Sheets.Model;

/// <summary>What a paste takes from the cells it copies. The rest of the cells it goes to stays.</summary>
[Flags]
internal enum PasteParts
{
    /// <summary>Values, or formulas.</summary>
    Contents = 1,

    /// <summary>Styles, and for whole rows and columns what these have of their own.</summary>
    Looks = 2,

    All = Contents | Looks,
}

// How cells that were copied or moved get to their new places. What refers to them, wherever that is, is the matter of the editing library.
public sealed partial class Worksheet
{
    /// <summary>
    /// Puts copied cells into a target, which has only what they have afterwards. What the formulas are there is said besides: a cell of the source with one gives a value
    /// only where <paramref name="takesValue"/> says so. The target must not cut an array formula (<see cref="CutsArray"/>).
    /// </summary>
    /// <param name="cells">The cells.</param>
    /// <param name="tiling">Where they go.</param>
    /// <param name="parts">What of them.</param>
    /// <param name="takesValue">Whether the value of a cell of the source is taken; other cells are empty in the target.</param>
    /// <param name="isLeftOut">Which cells of the target keep their contents.</param>
    /// <param name="putFormulas">Puts the formulas in with <see cref="ReplaceFormulas"/>, before the cells get their looks.</param>
    /// <param name="keepsLines">Whether rows and columns take along what belongs to an outline too, as when they move.</param>
    internal void PasteCells(CopiedCells cells, Tiling tiling, PasteParts parts, Func<CellRef, bool> takesValue, Func<CellRef, bool> isLeftOut, Action putFormulas, bool keepsLines = false)
    {
        var (contents, looks) = (parts.HasFlag(PasteParts.Contents), parts.HasFlag(PasteParts.Looks));
        if (looks && TakesColumns(tiling))
        {
            PasteColumns(cells, tiling, keepsLines);
        }

        if (looks && TakesRows(tiling))
        {
            PasteRows(cells, tiling, keepsLines);
        }

        var columnStyles = ColumnStyles();
        if (contents)
        {
            Empty(tiling.Target, isLeftOut, columnStyles, withExtras: looks);
            PasteValues(cells, tiling, looks, takesValue, isLeftOut, columnStyles);
            putFormulas();
        }

        if (looks)
        {
            PasteLooks(cells, tiling, columnStyles);
        }

        Revision++;
        if (contents)
        {
            RaiseCellChanged();
        }
    }

    /// <summary>
    /// Empties a range and puts entries into it, as one pass over them. An empty cell of it is there only while its row or column has a style. The range must not cut an
    /// array formula (<see cref="CutsArray"/>).
    /// </summary>
    /// <param name="range">The range.</param>
    /// <param name="entries">The cells that get something: a value, or a formula of their own without "=", and their style when it is another one than now.</param>
    /// <param name="isLeftOut">Which cells of the range stay as they are. None of them has an entry.</param>
    internal void PutEntries(CellRange range, IReadOnlyList<(CellRef At, CellValue Value, string? Formula, int? Style)> entries, Func<CellRef, bool> isLeftOut)
    {
        var columnStyles = ColumnStyles();
        Empty(range, isLeftOut, columnStyles, withExtras: false);
        foreach (var (at, value, formula, style) in entries)
        {
            var shown = Cells.Contains(at.Row, at.Col) ? Cells.Style(at.Row, at.Col) : StyleAround(at, columnStyles[at.Col]);
            Put(at, value, columnStyles[at.Col]);
            if (formula is not null)
            {
                Cells.SetFormula(at.Row, at.Col, Formulas.Add(new CellFormula(FormulaKind.Normal, formula, at, null, [])));
            }

            ShowStyle(at, style ?? shown, columnStyles[at.Col]);
        }

        RaiseCellChanged();
    }

    private void Empty(CellRange range, Func<CellRef, bool> isLeftOut, int[] columnStyles, bool withExtras)
    {
        RemoveFormulas(range, isLeftOut);
        foreach (var cell in StoredCells(range, (block, index, cell) => block.Kinds[index] != 0 && !isLeftOut(cell)))
        {
            Cells.Set(cell.Row, cell.Col, default);
            KeepDefaultStyle(cell, columnStyles[cell.Col]);
        }

        foreach (var cell in ExtrasIn(range).Where(cell => !isLeftOut(cell)).ToList())
        {
            if (withExtras)
            {
                _extras.Fill(cell, null);
            }
            else
            {
                _extras.DropValue(cell);
            }
        }
    }

    /// <summary>Puts other values into cells of a target than those of the source, while <see cref="PasteCells"/> puts the formulas in.</summary>
    internal void PutSeries(IEnumerable<(CellRef At, CellValue Value)> cells)
    {
        var columnStyles = ColumnStyles();
        foreach (var (at, value) in cells)
        {
            Put(at, value, columnStyles[at.Col]);
        }
    }

    /// <summary>
    /// At most how many cells <see cref="PasteCells"/> makes, with the rows that get something of their own. <paramref name="stored"/> says how many cells the source has.
    /// </summary>
    internal long CellsToPaste(CopiedCells cells, Tiling tiling, PasteParts parts, long stored)
    {
        var images = (tiling.Target.Rows / tiling.Rows + 1L) * (tiling.Target.Columns / tiling.Columns + 1L);
        var count = (stored + cells.Extras.Count) * images;
        if (parts.HasFlag(PasteParts.Looks))
        {
            count += OtherLooks(cells, tiling, ColumnStyles()).Sum(range => (long)range.Rows * range.Columns) + (TakesRows(tiling) ? cells.Rows.Count * images : 0);
        }

        return count;
    }

    /// <summary>
    /// Takes everything out of a range: contents, formulas, styles and extras, and what whole rows or columns have of their own. An empty cell looks as its row or column
    /// does then. The formulas elsewhere that need one of these are the matter of the caller.
    /// </summary>
    internal void Vacate(CellRange range)
    {
        foreach (var cell in StoredCells(range, (block, index, _) => block.IsUsed(index)))
        {
            Cells.Set(cell.Row, cell.Col, default);
            Cells.SetFormula(cell.Row, cell.Col, -1);
            Cells.PutStyle(cell.Row, cell.Col, 0);
        }

        foreach (var cell in ExtrasIn(range).ToList())
        {
            _extras.Fill(cell, null);
        }

        if (IsWholeRows(range))
        {
            foreach (var row in _rows.Keys.Where(row => row >= range.First.Row && row <= range.Last.Row).ToList())
            {
                FillRow(row, null);
            }
        }

        if (IsWholeColumns(range) && ColumnsWithout(range) is var columns && !columns.SequenceEqual(Columns))
        {
            Columns.Replace(columns);
        }

        _workbook.ChangedInputs = true;
        RaiseCellChanged();
    }

    private static bool TakesColumns(Tiling tiling) => !tiling.IsTransposed && IsWholeColumns(tiling.Source) && IsWholeColumns(tiling.Target);

    private static bool TakesRows(Tiling tiling) => !tiling.IsTransposed && IsWholeRows(tiling.Source) && IsWholeRows(tiling.Target);

    private void PasteValues(CopiedCells cells, Tiling tiling, bool withExtras, Func<CellRef, bool> takesValue, Func<CellRef, bool> isLeftOut, int[] columnStyles)
    {
        foreach (var from in cells.Stored())
        {
            var value = cells.Get(from);
            if (value.Kind == CellKind.Empty || !takesValue(from))
            {
                continue;
            }

            var text = withExtras ? cells.TextId(from) : -1;
            foreach (var to in tiling.ImagesOf(from))
            {
                if (isLeftOut(to))
                {
                    continue;
                }

                Put(to, value, columnStyles[to.Col]);
                if (text >= 0 && Cells.TextId(to.Row, to.Col) != text)
                {
                    // The one with its runs.
                    Cells.SetTextId(to.Row, to.Col, text);
                }
            }
        }

        foreach (var (from, extra) in cells.Extras)
        {
            // What the value of a formula has besides goes with that value.
            var isTaken = takesValue(from);
            var now = isTaken ? extra : extra with { ValueMetadata = null, RawType = null, RawValue = null };

            // The metadata of a cell with a formula says that it spills.
            now = withExtras ? now : now with { CellMetadata = isTaken || cells.Formula(from) < 0 ? null : extra.CellMetadata, Phonetic = false, ChildXml = null };
            if (now is { CellMetadata: null, ValueMetadata: null, Phonetic: false, RawType: null, RawValue: null, ChildXml: null })
            {
                continue;
            }

            foreach (var to in tiling.ImagesOf(from).Where(to => !isLeftOut(to)))
            {
                var old = withExtras ? null : _extras.Items.GetValueOrDefault(to);
                _extras.Fill(to, old is null ? now : old with { CellMetadata = now.CellMetadata, ValueMetadata = now.ValueMetadata, RawType = now.RawType, RawValue = now.RawValue });
            }
        }
    }

    private void PasteLooks(CopiedCells cells, Tiling tiling, int[] columnStyles)
    {
        foreach (var from in cells.Stored())
        {
            var style = cells.StyleOf(from);
            foreach (var to in tiling.ImagesOf(from))
            {
                ShowStyle(to, style, columnStyles[to.Col]);
            }
        }

        // What was there where the source has nothing, and where the row or column says something else than in the source.
        foreach (var to in StoredCells(tiling.Target, (block, index, _) => block.IsUsed(index)).Concat(OtherLooks(cells, tiling, columnStyles).SelectMany(CellsOf)))
        {
            ShowStyle(to, cells.StyleOf(tiling.SourceOf(to)), columnStyles[to.Col]);
        }

        foreach (var to in ExtrasIn(tiling.Target).ToList())
        {
            ShowStyle(to, cells.StyleOf(tiling.SourceOf(to)), columnStyles[to.Col]);
        }
    }

    /// <summary>The parts of a target in which an empty cell looks otherwise than in the source, as rows and columns are, or will be when these go along.</summary>
    private List<CellRange> OtherLooks(CopiedCells cells, Tiling tiling, int[] columnStyles)
    {
        var target = tiling.Target;
        var own = RowsWithStyle(target);
        var parts = new List<CellRange>();
        if (tiling.IsTransposed)
        {
            // It is at most as high as a sheet is wide.
            var isPlain = own.Count == 0 && cells.RowStyles.Count == 0 && cells.Columns.All(column => column.Style == 0)
                && columnStyles.AsSpan(target.First.Col, target.Columns).IndexOfAnyExcept(0) < 0;
            return isPlain ? [] : [target];
        }

        if (!TakesColumns(tiling))
        {
            for (var col = target.First.Col; col <= target.Last.Col; col++)
            {
                if (columnStyles[col] != cells.ColumnStyle(tiling.SourceOf(target.First with { Col = col }).Col))
                {
                    parts.Add(target with { First = target.First with { Col = col }, Last = target.Last with { Col = col } });
                }
            }
        }

        if (!TakesRows(tiling))
        {
            var images = cells.RowStyles.Keys.SelectMany(row => tiling.ImagesOf(new CellRef(row, cells.Range.First.Col)).Select(cell => cell.Row));
            var styles = own.ToDictionary(row => row.Row, row => row.Style);
            foreach (var row in styles.Keys.Concat(images).ToHashSet())
            {
                int? there = styles.TryGetValue(row, out var style) ? style : null;
                int? wanted = cells.RowStyles.TryGetValue(tiling.SourceOf(target.First with { Row = row }).Row, out style) ? style : null;
                if (there != wanted)
                {
                    parts.Add(target with { First = target.First with { Row = row }, Last = target.Last with { Row = row } });
                }
            }
        }

        return parts;
    }

    private void PasteColumns(CopiedCells cells, Tiling tiling, bool keepsLines)
    {
        var columns = ColumnsWithout(tiling.Target);
        foreach (var column in cells.Columns)
        {
            var part = new CellRange(new CellRef(0, Math.Max(column.Min, cells.Range.First.Col)), new CellRef(CellRef.MaxRows - 1, Math.Min(column.Max, cells.Range.Last.Col)));
            columns.AddRange(tiling.ImagesOf(part, joined: true).Select(image => column with
            {
                Min = image.First.Col,
                Max = image.Last.Col,
                OtherAttributes = keepsLines ? column.OtherAttributes : WithoutCollapsed(column.OtherAttributes),
            }));
        }

        columns = [.. columns.OrderBy(column => column.Min)];
        if (!columns.SequenceEqual(Columns))
        {
            Columns.Replace(columns);
        }
    }

    private void PasteRows(CopiedCells cells, Tiling tiling, bool keepsLines)
    {
        var wanted = new Dictionary<int, RowInfo>();
        foreach (var (row, info) in cells.Rows)
        {
            var now = keepsLines ? info : info with { Collapsed = false, OtherAttributes = WithoutCollapsed(info.OtherAttributes) };
            foreach (var to in now.IsDefault ? [] : tiling.ImagesOf(new CellRef(row, 0)))
            {
                wanted[to.Row] = now;
            }
        }

        foreach (var row in _rows.Keys.Where(row => row >= tiling.Target.First.Row && row <= tiling.Target.Last.Row).ToList())
        {
            if (!wanted.ContainsKey(row))
            {
                FillRow(row, null);
            }
        }

        foreach (var (row, info) in wanted)
        {
            if (_rows.GetValueOrDefault(row) != info)
            {
                FillRow(row, info);
            }
        }

        // SUBTOTAL leaves hidden rows out.
        _workbook.ChangedInputs = true;
    }

    private static IReadOnlyList<RawAttr> WithoutCollapsed(IReadOnlyList<RawAttr> attributes) =>
        attributes.Any(attribute => attribute.LocalName == "collapsed") ? [.. attributes.Where(attribute => attribute.LocalName != "collapsed")] : attributes;

    /// <summary>What the columns have of their own but for those of a range.</summary>
    private List<ColumnInfo> ColumnsWithout(CellRange range)
    {
        var columns = new List<ColumnInfo>();
        foreach (var column in Columns)
        {
            if (column.Max < range.First.Col || column.Min > range.Last.Col)
            {
                columns.Add(column);
                continue;
            }

            if (column.Min < range.First.Col)
            {
                columns.Add(column with { Max = range.First.Col - 1 });
            }

            if (column.Max > range.Last.Col)
            {
                columns.Add(column with { Min = range.Last.Col + 1 });
            }
        }

        return columns;
    }
}
