using System.Globalization;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Fill;

/// <summary>That a copy goes on with the series that its cells begin: down or up, or to a side, with the names and dates of a language.</summary>
internal sealed record SeriesOrder(bool AlongRows, CultureInfo Culture);

/// <summary>Where copied cells come from: a sheet of the workbook, or one that was made of a fragment.</summary>
/// <param name="Sheet">The sheet.</param>
/// <param name="Names">The names that are not there where the cells go.</param>
/// <param name="IsKnown">Whether the result of a cell with a formula is right.</param>
internal sealed record CopySource(Worksheet Sheet, SheetNames Names, Func<CellRef, bool> IsKnown)
{
    /// <summary>A sheet of the workbook. A formula that cannot be calculated has the value of the file as long as that is right.</summary>
    public static CopySource Of(Workbook workbook, Calculator calculator, Worksheet from, Worksheet to) => new(from, SheetNames.LostBetween(workbook, from, to), KnownIn(calculator, from.Index));

    public static Func<CellRef, bool> KnownIn(Calculator calculator, int sheet) => cell => calculator.StateOf(sheet, cell) is CellState.Current or CellState.NotSupported or CellState.Cycle;
}

/// <summary>
/// Copies cells into a range that they fill once or several times, with all that belongs to them, as Excel does (probed, testdata/sheets-copies). <see cref="Make"/>
/// finds out what the target is afterwards and changes nothing; <see cref="Apply"/> does it and cannot be refused any more.
/// </summary>
internal sealed class CopyPlan
{
    // A file with more merged ranges takes long to open everywhere.
    private const int MostMerges = 100_000;

    private readonly Workbook _workbook;
    private readonly CopySource _source;
    private readonly Worksheet _from;
    private readonly Worksheet _to;
    private readonly Tiling _tiling;
    private readonly PasteWhat _what;
    private readonly SeriesOrder? _series;
    private readonly bool _isFill;
    private readonly Func<CellRef, bool> _isLeftOut;
    private readonly CopiedFormulas _formulas;
    private readonly HashSet<CellRef> _filled = [];

    private CopiedCells? _cells;
    private List<CellRange>? _merges;
    private List<ConditionalFormat>? _formats;
    private List<DataValidation>? _validations;
    private List<Hyperlink>? _links;
    private List<UnknownElement>? _elements;

    /// <param name="workbook">The workbook.</param>
    /// <param name="source">The sheet of the copied cells.</param>
    /// <param name="to">The sheet they go to.</param>
    /// <param name="tiling">The cells, and those they go to.</param>
    /// <param name="what">What is copied.</param>
    /// <param name="isFill">Whether the cells are filled on beside themselves.</param>
    /// <param name="series">How series go on, null when they do not.</param>
    public CopyPlan(Workbook workbook, CopySource source, Worksheet to, Tiling tiling, PasteWhat what, bool isFill, SeriesOrder? series = null)
    {
        (_workbook, _source, _from, _to, _tiling, _what, _isFill, _series) = (workbook, source, source.Sheet, to, tiling, what, isFill, series);

        // Formulas go into the cells under merged ones too, where they count for those that read them, as in Excel.
        _isLeftOut = what == PasteWhat.Values && to.IsLoaded ? WorkbookEditor.CoveredIn(to, tiling.Target) : _ => false;
        _formulas = new CopiedFormulas(_from, tiling, _isLeftOut, source.Names);
    }

    private bool TakesAll => _what is PasteWhat.All or PasteWhat.Transposed;

    private bool TakesFormulas => TakesAll || _what == PasteWhat.Formulas;

    private bool TakesLooks => TakesAll || _what == PasteWhat.Formats;

    private PasteParts Parts => TakesAll ? PasteParts.All : TakesLooks ? PasteParts.Looks : PasteParts.Contents;

    /// <summary>Finds out what is to be done, or why it cannot be done.</summary>
    /// <param name="hasRoom">Whether the target may get so many cells. It is asked before anything is listed for each of them.</param>
    public EditRefusal Make(Func<long, bool> hasRoom)
    {
        if (!_from.IsLoaded || !_to.IsLoaded)
        {
            return EditRefusal.SheetNotLoaded;
        }

        // A result of such a formula looks like a value that was typed, and nobody knows whether it is right.
        if (_what != PasteWhat.Formats && _from.HasLostFormulas)
        {
            return EditRefusal.LostFormulas;
        }

        // Cells that are pasted once go into the rows that follow each other. Excel leaves hidden ones out when it repeats or fills.
        var isOnce = !_isFill && (_tiling.Rows, _tiling.Columns) == (_tiling.Target.Rows, _tiling.Target.Columns);
        if (FilteredRows.AreIn(_from, _tiling.Source) || (!isOnce && FilteredRows.AreIn(_to, _tiling.Target)))
        {
            return EditRefusal.HiddenByFilter;
        }

        foreach (var step in (Func<EditRefusal>[])[CheckTarget, PlaceMerges, TakeValues, () => hasRoom(CellsNeeded()) ? EditRefusal.None : EditRefusal.TooLarge, PlaceFormulas, PlaceLists])
        {
            if (step() is var refusal and not EditRefusal.None)
            {
                return refusal;
            }
        }

        return EditRefusal.None;
    }

    // At most how many cells the target gets.
    private long CellsNeeded()
    {
        _cells = new CopiedCells(_from, _tiling.Source);
        var stored = _cells.Stored().ToList();
        var cells = _to.CellsToPaste(_cells, _tiling, Parts, stored.Count);
        if (_series is { } series)
        {
            // Some series fill the gaps between their cells.
            cells += (long)Lanes(stored, series).Count * (series.AlongRows ? _tiling.Target.Rows : _tiling.Target.Columns);
        }

        return cells;
    }

    public void Apply()
    {
        _to.PasteCells(_cells!, _tiling, Parts, cell => _what == PasteWhat.Values || (_cells!.Formula(cell) < 0 && !_filled.Contains(cell)), _isLeftOut, () =>
        {
            _to.PutSeries(Series());
            _to.ReplaceFormulas(_formulas.Formulas, _formulas.Cells);
        });
        Put(_to.Merges, _merges);
        Put(_to.ConditionalFormats, _formats);
        Put(_to.Validations, _validations);
        Put(_to.Hyperlinks, _links);
        Put(_to.Unknown.Elements, _elements);
    }

    private static void Put<T>(TrackedList<T> list, List<T>? now)
    {
        if (now is not null && !list.SequenceEqual(now))
        {
            list.Replace(now);
        }
    }

    private EditRefusal CheckTarget()
    {
        if (_what != PasteWhat.Formats && WorkbookEditor.RefusalForContents(_to, _tiling.Target) is var refusal and not EditRefusal.None)
        {
            return refusal;
        }

        // Excel makes a second table with a name of its own.
        if (TakesAll && _from.Tables.Any(table => _tiling.Source.Contains(table.Range)))
        {
            return EditRefusal.CannotMove;
        }

        // A sparkline belongs to its cell, but one of a cell that is only shown in another way stays.
        return TakesLooks && (ExtensionRules.HasIn(_from, _tiling.Source, TakesAll) || ExtensionRules.HasIn(_to, _tiling.Target, TakesAll)) ? EditRefusal.CannotMove : EditRefusal.None;
    }

    /// <summary>
    /// Finds the merged ranges of the target. Those that it holds go, and the ones of the source come. Of one that is cut the part in the source counts, when that has its
    /// first cell; whole rows and columns take whole ones only, and one that is filled on may not be cut.
    /// </summary>
    private EditRefusal PlaceMerges()
    {
        var (source, target) = (_tiling.Source, _tiling.Target);
        var old = _to.Merges.Where(merge => merge.Overlaps(target)).ToList();
        if (_what == PasteWhat.Formulas)
        {
            return old.TrueForAll(target.Contains) ? EditRefusal.None : EditRefusal.SplitsMerge;
        }

        // The value alone of what is pasted with everything onto one merged range (WorkbookEditor.TakesValueOnly). Values that are asked for as such have the whole range as
        // their target.
        if (_what == PasteWhat.Values && (old.Count == 0 || (target.First == target.Last && old[0].First == target.First)))
        {
            return EditRefusal.None;
        }

        var isWhole = source.Rows == CellRef.MaxRows || source.Columns == CellRef.MaxColumns;
        var now = new List<CellRange>();
        foreach (var merge in _from.Merges)
        {
            if (Rectangles.Common(merge, source) is not { } part)
            {
                continue;
            }

            if ((_isFill && part != merge) || (_series is { } series && (series.AlongRows ? merge.Rows != source.Rows || target.Rows % source.Rows != 0 : merge.Columns != source.Columns || target.Columns % source.Columns != 0)))
            {
                return EditRefusal.SplitsMerge;
            }

            if (part != merge && (isWhole || _what == PasteWhat.Values || part.First != merge.First || part.First == part.Last))
            {
                continue;
            }

            if (now.Count + _tiling.CountImages(part, joined: false) > MostMerges)
            {
                return EditRefusal.TooLarge;
            }

            now.AddRange(_tiling.ImagesOf(part, joined: false).Where(image => image.First != image.Last));
        }

        if (_what == PasteWhat.Values)
        {
            // Where the merged ranges are the same, each shows its value.
            return old.ToHashSet().SetEquals(now) ? EditRefusal.None : EditRefusal.SplitsMerge;
        }

        // Excel fills nothing where merged cells would be others afterwards.
        if (old.Exists(merge => !target.Contains(merge)) || (_isFill && old.Count > 0 && !old.ToHashSet().SetEquals(now)))
        {
            return EditRefusal.SplitsMerge;
        }

        // Excel has no merged cells in a table.
        if (now.Count > 0 && _to.Tables.Any(table => now.Exists(table.Range.Overlaps)))
        {
            return EditRefusal.CannotMove;
        }

        _merges = [.. _to.Merges.Where(merge => !merge.Overlaps(target)), .. now];
        return _merges.Count > MostMerges ? EditRefusal.TooLarge : EditRefusal.None;
    }

    /// <summary>Notes the cells that show results of others, and looks whether results that are to be values from now on are right.</summary>
    private EditRefusal TakeValues()
    {
        foreach (var (_, range) in _from.ArrayRanges())
        {
            if (Rectangles.Common(range, _tiling.Source) is not { } part)
            {
                continue;
            }

            if (_what == PasteWhat.Values && !_source.IsKnown(range.First))
            {
                return EditRefusal.NotCalculated;
            }

            for (var row = part.First.Row; row <= part.Last.Row && TakesFormulas; row++)
            {
                for (var col = part.First.Col; col <= part.Last.Col; col++)
                {
                    _filled.Add(new CellRef(row, col));
                }
            }
        }

        return _what == PasteWhat.Values && !_from.FormulaCells(_tiling.Source).TrueForAll(cell => _source.IsKnown(cell)) ? EditRefusal.NotCalculated : EditRefusal.None;
    }

    private EditRefusal PlaceFormulas()
    {
        if (!TakesFormulas)
        {
            return EditRefusal.None;
        }

        var refusal = _formulas.Make();
        if (refusal != EditRefusal.None)
        {
            return refusal;
        }

        // To the side Excel goes on with the columns of a table too.
        if (_series is { AlongRows: false } && _formulas.Formulas.Exists(formula => NamesColumns(formula.Text)))
        {
            return EditRefusal.CannotMove;
        }

        // Excel has neither in an array formula of several cells.
        var arrays = _formulas.Arrays.Where(array => array.First != array.Last).ToList();
        return arrays.Count > 0 && Rectangles.AnyOverlap(arrays, [.. _to.Tables.Select(table => table.Range), .. _merges ?? [.. _to.Merges]])
            ? EditRefusal.CannotMove : EditRefusal.None;
    }

    // "[" is also in the name of another workbook, which goes before a "!". A formula that cannot be read counts as one with a column.
    private static bool NamesColumns(string text)
    {
        try
        {
            return text.Contains('[') && Lexer.Read(text).Exists(token => token.Unsupported == NotSupported.StructuredReference);
        }
        catch (FormulaException)
        {
            return true;
        }
    }

    private EditRefusal PlaceLists()
    {
        if (!TakesLooks)
        {
            return EditRefusal.None;
        }

        var refusal = CopiedRules.Paste(_from, _to, _tiling, _source.Names, _isFill, out _formats);
        if (refusal != EditRefusal.None || !TakesAll)
        {
            return refusal;
        }

        refusal = CopiedRules.Paste(_from, _to, _tiling, _source.Names, out _validations);
        refusal = refusal != EditRefusal.None ? refusal : CopiedRules.Paste(_from, _to, _tiling, out _links);
        return refusal != EditRefusal.None ? refusal : CopiedElements.TryPaste(_from, _to, _tiling, out _elements) ? EditRefusal.None : EditRefusal.CannotMove;
    }

    /// <summary>The columns, or the rows, of the source with something in them.</summary>
    private static HashSet<int> Lanes(List<CellRef> stored, SeriesOrder order) => [.. stored.Select(cell => order.AlongRows ? cell.Col : cell.Row)];

    /// <summary>The cells of the target that get another value than the one they are copied from.</summary>
    private IEnumerable<(CellRef At, CellValue Value)> Series()
    {
        if (_series is not { } order)
        {
            yield break;
        }

        var (source, target) = (_tiling.Source, _tiling.Target);
        var formats = new Dictionary<int, SeriesFormat>();
        var isGerman = order.Culture.TwoLetterISOLanguageName == "de";
        var (first, last, origin) = order.AlongRows ? (target.First.Row, target.Last.Row, source.First.Row) : (target.First.Col, target.Last.Col, source.First.Col);
        var stored = _cells!.Stored().ToList();

        // Which cells belong to some beside them. Empty cells say nothing there, and in whole columns Excel looks at each row alone.
        var across = new HashSet<CellRef>();
        foreach (var beside in (source.Rows == CellRef.MaxRows ? [] : stored).GroupBy(cell => order.AlongRows ? cell.Row : cell.Col))
        {
            CellRef[] cells = [.. beside.OrderBy(cell => order.AlongRows ? cell.Col : cell.Row)];
            across.UnionWith(SeriesFill.Together(Array.ConvertAll(cells, Read), isGerman).Select(i => cells[i]));
        }

        var isOnly = source.First == source.Last;
        foreach (var lane in Lanes(stored, order))
        {
            var cells = new SeriesCell[order.AlongRows ? source.Rows : source.Columns];
            for (var i = 0; i < cells.Length; i++)
            {
                cells[i] = Read(At(lane, origin + i));
            }

            var series = new SeriesFill(cells, isGerman, _workbook.Date1904, isOnly, i => across.Contains(At(lane, origin + i)));
            for (var line = first; line <= last; line++)
            {
                if (series.At(line - origin).Value is { } value)
                {
                    yield return (At(lane, line), value);
                }
            }
        }

        SeriesCell Read(CellRef cell)
        {
            var style = _cells.StyleOf(cell);
            if (!formats.TryGetValue(style, out var format))
            {
                formats[style] = format = SeriesCell.FormatOf(_workbook.Styles, style, order.Culture);
            }

            return new SeriesCell(_cells.Get(cell), _cells.Formula(cell) >= 0 || _filled.Contains(cell), format);
        }

        CellRef At(int lane, int line) => order.AlongRows ? new CellRef(line, lane) : new CellRef(lane, line);
    }
}
