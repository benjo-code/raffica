using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>What the status bar says about a selection.</summary>
/// <param name="Count">The cells in shown rows with a value or a formula.</param>
/// <param name="Numbers">Those that hold a number, a date included; a logical value is none.</param>
/// <param name="Sum">The sum of the numbers, 0 without one.</param>
/// <param name="Average">Null without a number, as the smallest and the largest one.</param>
/// <param name="Min">The smallest number.</param>
/// <param name="Max">The largest number.</param>
public sealed record SelectionStats(long Count, long Numbers, double Sum, double? Average, double? Min, double? Max)
{
    private const int CellsPerCheck = 1 << 14;

    /// <summary>The cells that hold an error. With one of them Excel's status bar shows the count and neither sum nor average; the numbers here leave them out.</summary>
    public long Errors { get; init; }

    /// <summary>
    /// Reads the stored cells of the selection, each once also where ranges overlap. As in Excel's status bar a cell in a hidden or filtered row does not
    /// count and one in a hidden column does. For any thread. A single selected cell of a merge is that cell alone.
    /// </summary>
    public static SelectionStats Of(GridSheet sheet, GridSelection selection, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(selection);
        var ranges = new List<CellRange>(selection.Others.Count + 1);
        foreach (var range in selection.Others.Append(selection.Primary))
        {
            var (top, bottom) = Ordered(range.First.Row, range.Last.Row, CellRef.MaxRows);
            var (left, right) = Ordered(range.First.Col, range.Last.Col, sheet.Cells.ColumnCount);
            if (top <= bottom && left <= right)
            {
                ranges.Add(new CellRange(new CellRef(top, left), new CellRef(bottom, right)));
            }
        }

        // From the top, so that in each column the rows already read are those above one place.
        ranges.Sort((a, b) => a.First.Row.CompareTo(b.First.Row));
        var total = new Total(token);
        (int First, int Last)[] shown = [.. sheet.Lines.Rows.Shown()];
        Func<CellValue, bool> add = total.Add;
        for (var col = 0; col < sheet.Cells.ColumnCount; col++)
        {
            token.ThrowIfCancellationRequested();
            var next = 0;
            foreach (var range in ranges)
            {
                if (col >= range.First.Col && col <= range.Last.Col && range.Last.Row >= next)
                {
                    Read(col, Math.Max(next, range.First.Row), range.Last.Row);
                    next = range.Last.Row + 1;
                }
            }
        }

        return total.Numbers == 0
            ? new SelectionStats(total.Count, 0, 0, null, null, null) { Errors = total.Errors }
            : new SelectionStats(total.Count, total.Numbers, total.Sum, total.Sum / total.Numbers, total.Min, total.Max) { Errors = total.Errors };

        // From one filled cell to the next, so that hidden rows between empty cells cost nothing.
        void Read(int col, int first, int last)
        {
            for (var row = sheet.Cells.FindRow(col, first, last, filled: true); row >= 0;)
            {
                token.ThrowIfCancellationRequested();
                var index = Array.BinarySearch(shown, (row, int.MaxValue));
                index = ~index;
                if (index > 0 && shown[index - 1].Last >= row)
                {
                    index--;
                }

                if (index == shown.Length || shown[index].First > last)
                {
                    return;
                }

                var end = Math.Min(last, shown[index].Last);
                sheet.Cells.VisitColumn(col, Math.Max(row, shown[index].First), end, add);
                row = end < last ? sheet.Cells.FindRow(col, end + 1, last, filled: true) : -1;
            }
        }
    }

    /// <summary>The two ends in order and inside an axis; the first one is behind the last one when nothing of it is inside.</summary>
    private static (int First, int Last) Ordered(int a, int b, int count) => (Math.Max(0, Math.Min(a, b)), Math.Min(count - 1, Math.Max(a, b)));

    private sealed class Total(CancellationToken token)
    {
        public long Count { get; private set; }

        public long Numbers { get; private set; }

        public long Errors { get; private set; }

        public double Sum { get; private set; }

        public double Min { get; private set; } = double.PositiveInfinity;

        public double Max { get; private set; } = double.NegativeInfinity;

        public bool Add(CellValue value)
        {
            if (++Count % CellsPerCheck == 0)
            {
                token.ThrowIfCancellationRequested();
            }

            if (value.Kind == CellKind.Number)
            {
                Numbers++;
                Sum += value.Number;
                Min = Math.Min(Min, value.Number);
                Max = Math.Max(Max, value.Number);
            }
            else if (value.Kind == CellKind.Error)
            {
                Errors++;
            }

            return true;
        }
    }
}
