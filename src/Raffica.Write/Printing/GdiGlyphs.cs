using System.Globalization;
using Raffica.Write.Layout;

namespace Raffica.Write.Printing;

/// <summary>The glyph ids and positions a GDI print job gives <c>ExtTextOutW</c> for a run.</summary>
internal static class GdiGlyphs
{
    private const char NoBreakSpace = '\u00A0';

    /// <summary>
    /// The run's glyphs, with every glyph whose cluster character is a no-break space replaced by <paramref name="spaceGlyph"/> when that is not 0. A printer driver
    /// that writes a PDF (Microsoft Print to PDF) maps glyph ids back to characters by the font's character map, finds none for the no-break space glyph and writes the
    /// replacement character into the text; the space glyph has the same (empty) shape and the position comes from the run, so nothing on paper changes.
    /// A run without text or clusters (the hyphen of automatic hyphenation) keeps its glyphs.
    /// </summary>
    public static ushort[] ForPrint(GlyphRunItem run, ushort spaceGlyph)
    {
        ArgumentNullException.ThrowIfNull(run);
        var glyphs = run.Glyphs.ToArray();
        var text = run.Text.Span;
        var clusters = run.Clusters.Span;
        if (spaceGlyph == 0 || text.IsEmpty || clusters.Length != glyphs.Length)
        {
            return glyphs;
        }

        for (var i = 0; i < glyphs.Length; i++)
        {
            var at = clusters[i];
            if ((uint)at < (uint)text.Length && text[at] == NoBreakSpace)
            {
                glyphs[i] = spaceGlyph;
            }
        }

        return glyphs;
    }

    /// <summary>
    /// Whether a glyph of the run is a ligature: the only glyph of a cluster of two or more Latin, Greek or Cyrillic letters (a "ti" or "fi"). The driver finds no character for a ligature glyph in
    /// the font's character map, so the printed text would lose those letters; <see cref="SplitLigatures"/> prints such a glyph as the glyphs of its letters instead.
    /// </summary>
    public static bool HasLigature(GlyphRunItem run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var clusters = run.Clusters.Span;
        var text = run.Text.Span;
        if (text.IsEmpty || clusters.Length != run.Glyphs.Length)
        {
            return false;
        }

        for (var i = 0; i < clusters.Length; i++)
        {
            if (LigatureLength(text, clusters, i) > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Replaces every ligature glyph of a run by the glyphs of its letters (<paramref name="glyphOf"/>, the font's character map), placed one after the other at their own
    /// advances (<paramref name="advanceOf"/>, points) and squeezed or stretched into the room the ligature took, so the glyphs after it keep their places. A ligature
    /// whose letters are not all in the character map stays as it is.
    /// </summary>
    /// <param name="text">The run's text.</param>
    /// <param name="clusters">The run's clusters, one per glyph.</param>
    /// <param name="glyphs">The glyphs to print (after <see cref="ForPrint"/>).</param>
    /// <param name="xs">Each glyph's x, from the run's x, in points.</param>
    /// <param name="glyphOf">The glyph of a character, 0 for none.</param>
    /// <param name="advanceOf">The advance of a glyph in points.</param>
    /// <returns>The glyphs and their x positions.</returns>
    public static (ushort[] Glyphs, float[] Xs) SplitLigatures(
        ReadOnlySpan<char> text, ReadOnlySpan<int> clusters, ushort[] glyphs, float[] xs, Func<char, ushort> glyphOf, Func<ushort, float> advanceOf)
    {
        ArgumentNullException.ThrowIfNull(glyphs);
        ArgumentNullException.ThrowIfNull(xs);
        ArgumentNullException.ThrowIfNull(glyphOf);
        ArgumentNullException.ThrowIfNull(advanceOf);
        var count = Math.Min(glyphs.Length, xs.Length);
        if (text.IsEmpty || clusters.Length < count)
        {
            return (glyphs, xs);
        }

        var outGlyphs = new List<ushort>(count + 4);
        var outXs = new List<float>(count + 4);
        Span<ushort> letters = stackalloc ushort[16];
        for (var i = 0; i < count; i++)
        {
            var length = LigatureLength(text, clusters, i);
            if (length == 0 || length > letters.Length || !Letters(text.Slice(clusters[i], length), glyphOf, letters))
            {
                outGlyphs.Add(glyphs[i]);
                outXs.Add(xs[i]);
                continue;
            }

            var natural = 0f;
            for (var k = 0; k < length; k++)
            {
                natural += advanceOf(letters[k]);
            }

            var room = i + 1 < count ? xs[i + 1] - xs[i] : advanceOf(glyphs[i]);
            var squeeze = natural > 0f && room > 0f ? room / natural : 1f;
            var x = xs[i];
            for (var k = 0; k < length; k++)
            {
                outGlyphs.Add(letters[k]);
                outXs.Add(x);
                x += advanceOf(letters[k]) * squeeze;
            }
        }

        return ([.. outGlyphs], [.. outXs]);
    }

    // The number of characters of a ligature at glyph i (its cluster has this one glyph and two or more letters), else 0.
    private static int LigatureLength(ReadOnlySpan<char> text, ReadOnlySpan<int> clusters, int i)
    {
        var start = clusters[i];
        if ((uint)start >= (uint)text.Length || (i > 0 && clusters[i - 1] == start) || (i + 1 < clusters.Length && clusters[i + 1] == start))
        {
            return 0;
        }

        var end = i + 1 < clusters.Length ? Math.Clamp(clusters[i + 1], start, text.Length) : text.Length;
        var length = end - start;
        if (length < 2)
        {
            return 0;
        }

        foreach (var c in text.Slice(start, length))
        {
            if (!char.IsLetter(c) || char.IsSurrogate(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark || !IsLatinGreekOrCyrillic(c))
            {
                return 0;
            }
        }

        return length;
    }

    // Whether a letter is of the Latin, Greek or Cyrillic script, whose letters stand for themselves one after the other: only their ligatures (fi, ti, ffl) are split. The letters
    // of other scripts (Arabic joining forms, Hangul syllables from jamo, Indic conjuncts) need their shaping, so such a glyph stays the shaped one: the right shape on paper.
    private static bool IsLatinGreekOrCyrillic(char c) => c switch
    {
        <= 'ɏ' => true, // Basic Latin, Latin-1 Supplement, Latin Extended-A and -B
        >= 'ɐ' and <= 'ʯ' => true, // IPA Extensions
        >= 'Ͱ' and <= 'ԯ' => true, // Greek and Coptic, Cyrillic, Cyrillic Supplement
        >= 'ᲀ' and <= '᲏' => true, // Cyrillic Extended-C
        >= 'ᴀ' and <= 'ᶿ' => true, // Phonetic Extensions (and their supplement)
        >= 'Ḁ' and <= '῿' => true, // Latin Extended Additional, Greek Extended
        >= 'Ⱡ' and <= 'Ɀ' => true, // Latin Extended-C
        >= 'ⷠ' and <= 'ⷿ' => true, // Cyrillic Extended-A
        >= 'Ꙁ' and <= 'ꚟ' => true, // Cyrillic Extended-B
        >= '꜠' and <= 'ꟿ' => true, // Latin Extended-D
        >= 'ꬰ' and <= '꭯' => true, // Latin Extended-E
        >= 'ﬀ' and <= 'ﬆ' => true, // the Latin ligature characters
        _ => false,
    };

    private static bool Letters(ReadOnlySpan<char> letters, Func<char, ushort> glyphOf, Span<ushort> glyphs)
    {
        for (var k = 0; k < letters.Length; k++)
        {
            glyphs[k] = glyphOf(letters[k]);
            if (glyphs[k] == 0)
            {
                return false;
            }
        }

        return true;
    }
}
