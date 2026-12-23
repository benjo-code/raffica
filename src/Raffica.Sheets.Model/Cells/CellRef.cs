using System.Globalization;

namespace Raffica.Sheets.Model;

/// <summary>A cell of a sheet by its zero-based row and column. Only <see cref="TryParse"/> checks the limits of a sheet.</summary>
public readonly record struct CellRef(int Row, int Col)
{
    /// <summary>The number of rows of a sheet (the format limit).</summary>
    public const int MaxRows = 1_048_576;

    /// <summary>The number of columns of a sheet (the format limit, XFD is the last one).</summary>
    public const int MaxColumns = 16_384;

    /// <summary>Reads an A1 reference without dollar signs ("B3", letters in either case). False for everything else, a cell outside a sheet included.</summary>
    public static bool TryParse(ReadOnlySpan<char> a1, out CellRef r)
    {
        r = default;
        var i = 0;
        var col = 0;
        for (; i < a1.Length && char.IsAsciiLetter(a1[i]); i++)
        {
            col = (col * 26) + (a1[i] | 0x20) - 'a' + 1;
            if (col > MaxColumns)
            {
                return false;
            }
        }

        if (i == 0 || i == a1.Length || a1[i] == '0')
        {
            return false;
        }

        var row = 0;
        for (; i < a1.Length; i++)
        {
            if (!char.IsAsciiDigit(a1[i]))
            {
                return false;
            }

            row = (row * 10) + a1[i] - '0';
            if (row > MaxRows)
            {
                return false;
            }
        }

        r = new CellRef(row - 1, col - 1);
        return true;
    }

    /// <summary>The A1 reference, for example "B3".</summary>
    public override string ToString()
    {
        // Seven letters hold the column name of every int.
        Span<char> letters = stackalloc char[7];
        var start = letters.Length;
        for (var n = Col + 1L; n > 0; n = (n - 1) / 26)
        {
            letters[--start] = (char)('A' + ((n - 1) % 26));
        }

        return string.Create(CultureInfo.InvariantCulture, $"{letters[start..]}{Row + 1L}");
    }
}
