using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>Which column range each column belongs to. Ranges of a hostile file overlap, where the first one counts.</summary>
internal static class ColumnOwners
{
    /// <summary>The range of each of the first <paramref name="count"/> columns, null for none.</summary>
    public static ColumnInfo?[] Of(IReadOnlyList<ColumnInfo> columns, int count)
    {
        var owners = new ColumnInfo?[count];

        // next[c] leads to the first column from c on that no range has taken, so that no column is visited twice.
        var next = new int[count + 1];
        for (var c = 0; c <= count; c++)
        {
            next[c] = c;
        }

        foreach (var column in columns)
        {
            var last = Math.Min(column.Max, count - 1);
            for (var c = Free(next, Math.Clamp(column.Min, 0, count)); c <= last; c = Free(next, c + 1))
            {
                owners[c] = column;
                next[c] = c + 1;
            }
        }

        return owners;
    }

    private static int Free(int[] next, int c)
    {
        while (next[c] != c)
        {
            next[c] = next[next[c]];
            c = next[c];
        }

        return c;
    }
}
