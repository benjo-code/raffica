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

    private static char UpperOf(char c) => c < '\u0080' ? char.ToUpperInvariant(c) : Mapped(s_upper, c);

    private static char LowerOf(char c) => c < '\u0080' ? char.ToLowerInvariant(c) : Mapped(s_lower, c);

    // SEARCH knows more letters than UPPER does. Excel also takes many compatibility forms for their letter (superscripts, Arabic presentation forms,
    // CJK radicals), which this does not.
    private static char SearchOf(char c) => c < '\u0080' ? char.ToUpperInvariant(c) : Mapped(s_search, c);

    // The runs are in order of their characters and do not overlap.
    private static char Mapped(string runs, char c)
    {
        var (low, high) = (0, (runs.Length / 4) - 1);
        while (low <= high)
        {
            var middle = (low + high) / 2;
            var at = 4 * middle;
            if (c < runs[at])
            {
                high = middle - 1;
            }
            else if (c > runs[at + 1])
            {
                low = middle + 1;
            }
            else
            {
                return (c - runs[at]) % runs[at + 2] == 0 ? (char)(c + runs[at + 3]) : c;
            }
        }

        return c;
    }
}
