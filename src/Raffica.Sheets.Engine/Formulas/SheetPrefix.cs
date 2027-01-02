using System.Buffers;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>The name of a sheet as it stands in front of a reference.</summary>
internal static class SheetPrefix
{
    private static readonly SearchValues<char> s_forbidden = SearchValues.Create("[]:*?/\\");

    /// <summary>
    /// The name with its "!", in quotes when it needs them. Excel leaves them out for a few more names ("½", "😀", "R0", "XFE1") and reads all of them with quotes.
    /// Null for a name that no formula can hold; Excel makes none of them.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="isQuoted">Whether it has quotes in any case, as Excel writes it behind a ":", where it could be the second of two sheets.</param>
    public static string? Of(string name, bool isQuoted = false)
    {
        if (name.Length == 0 || name.AsSpan().ContainsAny(s_forbidden))
        {
            return null;
        }

        return isQuoted || NeedsQuotes(name) ? $"'{name.Replace("'", "''", StringComparison.Ordinal)}'!" : name + "!";
    }

    private static bool NeedsQuotes(string name)
    {
        if (!char.IsLetter(name[0]) && name[0] != '_')
        {
            return true;
        }

        foreach (var c in name)
        {
            if (!char.IsLetterOrDigit(c) && c is not ('_' or '.'))
            {
                return true;
            }
        }

        return name.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || name.Equals("FALSE", StringComparison.OrdinalIgnoreCase) || IsLikeACell(name) || IsLikeR1C1(name);
    }

    // "A1", and "A01" too.
    private static bool IsLikeACell(string name)
    {
        var letters = 0;
        while (letters < name.Length && char.IsAsciiLetter(name[letters]))
        {
            letters++;
        }

        return letters is > 0 and <= 3 && letters < name.Length && !name.AsSpan(letters).ContainsAnyExceptInRange('0', '9');
    }

    // "R", "C", "RC", "R1", "C1", "R1C1" and what is between them.
    private static bool IsLikeR1C1(string name)
    {
        var rest = name.AsSpan();
        foreach (var letter in "RC")
        {
            if (rest.Length > 0 && char.ToUpperInvariant(rest[0]) == letter)
            {
                rest = rest[1..].TrimStart("0123456789");
            }
        }

        return rest.IsEmpty;
    }
}
