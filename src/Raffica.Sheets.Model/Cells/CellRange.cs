namespace Raffica.Sheets.Model;

/// <summary>A rectangle of cells by its top left and its bottom right cell, both inside.</summary>
public readonly record struct CellRange(CellRef First, CellRef Last)
{
    internal int Rows => Last.Row - First.Row + 1;

    internal int Columns => Last.Col - First.Col + 1;

    /// <summary>Reads "A1:C4" or "A1". Corners given in another order ("C4:A1") are put into order.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out CellRange range)
    {
        range = default;
        var colon = text.IndexOf(':');
        if (!CellRef.TryParse(colon < 0 ? text : text[..colon], out var a))
        {
            return false;
        }

        var b = a;
        if (colon >= 0 && !CellRef.TryParse(text[(colon + 1)..], out b))
        {
            return false;
        }

        range = new CellRange(
            new CellRef(Math.Min(a.Row, b.Row), Math.Min(a.Col, b.Col)),
            new CellRef(Math.Max(a.Row, b.Row), Math.Max(a.Col, b.Col)));
        return true;
    }

    public bool Contains(CellRef cell) =>
        cell.Row >= First.Row && cell.Row <= Last.Row && cell.Col >= First.Col && cell.Col <= Last.Col;

    /// <summary>Whether the whole of another range is inside.</summary>
    public bool Contains(CellRange other) => Contains(other.First) && Contains(other.Last);

    public bool Overlaps(CellRange other) =>
        First.Row <= other.Last.Row && other.First.Row <= Last.Row && First.Col <= other.Last.Col && other.First.Col <= Last.Col;

    /// <summary>"A1:C4", or "A1" for a single cell.</summary>
    public override string ToString() => First == Last ? First.ToString() : First + ":" + Last;
}
