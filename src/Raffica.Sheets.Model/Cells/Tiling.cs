namespace Raffica.Sheets.Model;

/// <summary>
/// Which cells of a source each cell of a target takes its content from: the source is repeated in both directions, from one of its places on, and cut at the edges of
/// the target.
/// </summary>
internal sealed class Tiling
{
    private readonly CellRef _origin;

    /// <param name="source">The cells that are repeated.</param>
    /// <param name="target">Where they go.</param>
    /// <param name="transposed">Whether the rows of the source are columns of the target.</param>
    /// <param name="origin">The first cell of one of the places that the source goes to; the first cell of the target without it.</param>
    public Tiling(CellRange source, CellRange target, bool transposed = false, CellRef? origin = null)
    {
        (Source, Target, IsTransposed, _origin) = (source, target, transposed, origin ?? target.First);
        (Rows, Columns) = transposed ? (source.Columns, source.Rows) : (source.Rows, source.Columns);
    }

    public CellRange Source { get; }

    public CellRange Target { get; }

    public bool IsTransposed { get; }

    /// <summary>The size of the source as it is in the target.</summary>
    public int Rows { get; }

    public int Columns { get; }

    /// <summary>The cell of the source that belongs to one of the target.</summary>
    public CellRef SourceOf(CellRef target)
    {
        var (row, col) = (Place(target.Row - _origin.Row, Rows), Place(target.Col - _origin.Col, Columns));
        return IsTransposed ? new CellRef(Source.First.Row + col, Source.First.Col + row) : new CellRef(Source.First.Row + row, Source.First.Col + col);
    }

    /// <summary>The cells of the target that belong to one of the source, column by column.</summary>
    public IEnumerable<CellRef> ImagesOf(CellRef source) => ImagesOf(new CellRange(source, source), joined: false).Select(image => image.First);

    /// <summary>The ranges of the target that belong to a range of the source. The target cuts those at its edges.</summary>
    /// <param name="part">The range.</param>
    /// <param name="joined">Whether what is beside each other because the part goes through the whole source is one range.</param>
    public IEnumerable<CellRange> ImagesOf(CellRange part, bool joined)
    {
        var (rows, columns) = Offsets(part);
        foreach (var (left, right) in Images(columns, Columns, _origin.Col, (Target.First.Col, Target.Last.Col), joined))
        {
            foreach (var (top, bottom) in Images(rows, Rows, _origin.Row, (Target.First.Row, Target.Last.Row), joined))
            {
                yield return new CellRange(new CellRef(top, left), new CellRef(bottom, right));
            }
        }
    }

    /// <summary>At most how many ranges <see cref="ImagesOf(CellRange, bool)"/> gives.</summary>
    public long CountImages(CellRange part, bool joined)
    {
        var (rows, columns) = Offsets(part);
        return Count(rows, Rows, Target.Rows, joined) * Count(columns, Columns, Target.Columns, joined);
    }

    /// <summary>How many cells of the target belong to one of the source.</summary>
    public long CountImages(CellRef source)
    {
        var (rows, columns) = Offsets(new CellRange(source, source));
        return Count(rows.First, Rows, _origin.Row, (Target.First.Row, Target.Last.Row)) * Count(columns.First, Columns, _origin.Col, (Target.First.Col, Target.Last.Col));
    }

    private static long Count(int offset, int size, int origin, (int First, int Last) target)
    {
        var first = target.First + Place(origin + offset - target.First, size);
        return first > target.Last ? 0 : ((target.Last - first) / size) + 1L;
    }

    private static long Count((int First, int Last) part, int size, int length, bool joined) =>
        joined && part.First == 0 && part.Last == size - 1 ? 1 : (length / size) + 2L;

    private ((int First, int Last) Rows, (int First, int Last) Columns) Offsets(CellRange part)
    {
        var rows = (part.First.Row - Source.First.Row, part.Last.Row - Source.First.Row);
        var columns = (part.First.Col - Source.First.Col, part.Last.Col - Source.First.Col);
        return IsTransposed ? (columns, rows) : (rows, columns);
    }

    private static int Place(int distance, int size) => distance % size is var rest && rest < 0 ? rest + size : rest;

    private static IEnumerable<(int First, int Last)> Images((int First, int Last) part, int size, int origin, (int First, int Last) target, bool joined)
    {
        if (joined && part.First == 0 && part.Last == size - 1)
        {
            yield return target;
            yield break;
        }

        // The first place whose end is not in front of the target.
        var start = target.First - Place(target.First - origin, size);
        for (long at = start; at + part.First <= target.Last; at += size)
        {
            if (at + part.Last >= target.First)
            {
                yield return ((int)Math.Max(at + part.First, target.First), (int)Math.Min(at + part.Last, target.Last));
            }
        }
    }
}
