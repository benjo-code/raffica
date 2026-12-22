namespace Engine.Common;

/// <summary>A1 addresses: column letters, "B2" and "Sheet!B2" to zero-based row and column, and back.</summary>
public static class A1
{
    public const int MaxRows = 1_048_576;
    public const int MaxCols = 16_384;

    public static string Letters(int col)
    {
        Span<char> buf = stackalloc char[4];
        int i = 4;
        for (int c = col + 1; c > 0; c = (c - 1) / 26) buf[--i] = (char)('A' + (c - 1) % 26);
        return new string(buf[i..]);
    }

    public static string Format(int row, int col) => Letters(col) + (row + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static string Format(string sheet, int row, int col) => sheet + "!" + Format(row, col);

    /// <summary>"B2" or "$B$2" to (row 1, col 1).</summary>
    public static bool TryParse(ReadOnlySpan<char> s, out int row, out int col)
    {
        row = col = -1;
        int i = 0;
        if (i < s.Length && s[i] == '$') i++;
        int c = 0, letters = 0;
        while (i < s.Length && char.IsAsciiLetter(s[i])) { c = c * 26 + (char.ToUpperInvariant(s[i]) - 'A' + 1); i++; letters++; }
        if (letters is 0 or > 3) return false;
        if (i < s.Length && s[i] == '$') i++;
        int r = 0, digits = 0;
        while (i < s.Length && char.IsAsciiDigit(s[i])) { r = r * 10 + (s[i] - '0'); i++; digits++; if (digits > 7) return false; }
        if (digits == 0 || i != s.Length || r < 1 || r > MaxRows || c > MaxCols) return false;
        row = r - 1; col = c - 1;
        return true;
    }

    /// <summary>"Calc!B2" or "'My sheet'!B2" to its parts.</summary>
    public static (string Sheet, int Row, int Col) ParseAddress(string address)
    {
        int bang = address.LastIndexOf('!');
        if (bang < 0) throw new FormatException("no sheet in address " + address);
        var sheet = address[..bang].Trim('\'');
        if (!TryParse(address.AsSpan(bang + 1), out int r, out int c)) throw new FormatException("bad address " + address);
        return (sheet, r, c);
    }
}
