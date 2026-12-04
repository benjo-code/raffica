namespace Raffica.Write.Layout;

/// <summary>
/// The colour of a reviewer's changes in the layout (insertions, deletions and change bars): one of eight colours chosen by the FNV-1a hash of the first 256 characters of the author's name, so the
/// same name has the same colour in every document and every session. Each colour has a contrast of at least 4.5 to 1 against white; a change without an author name
/// has its own grey. Colours are 0xAARRGGBB.
/// </summary>
public static class AuthorColors
{
    /// <summary>How many characters of a name are hashed: a longer name has the colour of its first 256 characters, so a hostile name costs no more than any other on every layout.</summary>
    private const int MaxHashed = 256;

    /// <summary>The colour of a change that names no author ("Unknown author").</summary>
    private const uint Unknown = 0xFF595959;

    private static readonly uint[] s_palette =
    [
        0xFFB3261E, // red
        0xFF0B57D0, // blue
        0xFF1B6E20, // green
        0xFF8E24AA, // purple
        0xFF9A4A00, // orange-brown
        0xFF00696B, // teal
        0xFFA30D6B, // magenta
        0xFF5D4037, // brown
    ];

    /// <summary>The eight colours of named authors.</summary>
    public static IReadOnlyList<uint> Palette => s_palette;

    /// <summary>The colour for <paramref name="author"/>; null or empty gives the grey of an unknown author.</summary>
    public static uint For(string? author)
    {
        if (string.IsNullOrEmpty(author))
        {
            return Unknown;
        }

        var hash = 2166136261u;
        foreach (var c in author.AsSpan(0, Math.Min(author.Length, MaxHashed)))
        {
            hash = unchecked((hash ^ c) * 16777619u);
        }

        return s_palette[(int)(hash % (uint)s_palette.Length)];
    }
}
