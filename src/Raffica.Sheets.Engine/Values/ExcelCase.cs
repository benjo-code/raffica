namespace Raffica.Sheets.Engine.Values;

/// <summary>
/// Upper and lower case as Excel's UPPER, LOWER and SEARCH have them, read from Excel for every character below U+10000. Excel knows the case of fewer letters
/// than .NET, takes the accent off a Greek small letter in upper case and writes a small sigma at the end of a word.
/// </summary>
internal static partial class ExcelCase
{
    /// <summary>The characters in front of which LOWER writes the sigma that ends a word, as at the end of the text.</summary>
    private const string EndsAWord = "\t\n\r !\"#$%&'+,-./:;<=>?@[\\]_{|}";

    public static string Upper(string text) => string.Create(text.Length, text, static (span, text) =>
    {
        for (var i = 0; i < span.Length; i++)
        {
            span[i] = UpperOf(text[i]);
        }
    });

    public static string Lower(string text) => string.Create(text.Length, text, static (span, text) =>
    {
        for (var i = 0; i < span.Length; i++)
        {
            span[i] = text[i] == '\u03A3' && (i + 1 == text.Length || EndsAWord.Contains(text[i + 1], StringComparison.Ordinal))
                ? '\u03C2'
                : LowerOf(text[i]);
        }
    });

    /// <summary>A form in which two texts are equal (ordinally) when SEARCH takes them for the same, as long as they are.</summary>
    public static string ForSearch(string text) => string.Create(text.Length, text, static (span, text) =>
    {
        for (var i = 0; i < span.Length; i++)
        {
            span[i] = SearchOf(text[i]);
        }
    });

    private static char UpperOf(char c) => c switch
    {
        < '\u0080' => char.ToUpperInvariant(c),
        '\u0131' => 'I',
        '\u0390' => '\u03AA',
        '\u03AC' => '\u0391',
        '\u03AD' => '\u0395',
        '\u03AE' => '\u0397',
        '\u03AF' => '\u0399',
        '\u03B0' => '\u03AB',
        '\u03CC' => '\u039F',
        '\u03CD' => '\u03A5',
        '\u03CE' => '\u03A9',
        _ => Holds(s_upperKeeps, c) ? c : char.ToUpperInvariant(c),
    };

    private static char LowerOf(char c) => c switch
    {
        < '\u0080' => char.ToLowerInvariant(c),
        '\u0130' => 'i',
        '\u03D2' => '\u03C5',
        '\u03D3' => '\u03CD',
        '\u03D4' => '\u03CB',
        // The Georgian capitals of old script.
        >= '\u10A0' and <= '\u10C5' => (char)(c + ('\u10D0' - '\u10A0')),
        _ => Holds(s_lowerKeeps, c) ? c : char.ToLowerInvariant(c),
    };

    // SEARCH knows more letters than UPPER does. Excel also takes many compatibility forms for their letter (superscripts, Arabic presentation forms,
    // CJK radicals), which this does not.
    private static char SearchOf(char c) => c switch
    {
        < '\u0080' => char.ToUpperInvariant(c),
        '\u1E9E' => '\u00DF',
        '\u03F4' => '\u03D1',
        '\u1C85' => '\u1C84',
        '\u037E' => ';',
        '\u1FEF' => '`',
        '\u0387' => '\u00B7',
        _ => Holds(s_searchAlone, c) ? c : char.ToUpperInvariant(c),
    };

    // The ranges are pairs of first and last character, in order.
    private static bool Holds(string ranges, char c)
    {
        var (low, high) = (0, (ranges.Length / 2) - 1);
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (c < ranges[2 * middle])
            {
                high = middle - 1;
            }
            else if (c > ranges[(2 * middle) + 1])
            {
                low = middle + 1;
            }
            else
            {
                return true;
            }
        }

        return false;
    }
}
