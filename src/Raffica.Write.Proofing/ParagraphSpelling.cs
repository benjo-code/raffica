using System.Globalization;

namespace Raffica.Write.Proofing;

/// <summary>A misspelled word: projection offsets (half-open), the dictionary that judged it and the text the checker was asked (<see cref="SpellWord.Text"/>: normalized, with no soft hyphen or zero-width character), which is what Add, Ignore all and Suggest must use.</summary>
internal sealed record SpellMark(int Start, int End, SpellDictionaryId Dictionary, string Lookup);

internal static class ParagraphSpelling
{
    /// <summary>
    /// The marks of <paramref name="words"/>, in the order of their start. The dictionary of a word is that of its language, or of the UI language
    /// when it has none (<see cref="SpellLanguages.For"/>); a word in a language with no shipped dictionary gets no mark. The checker consults the
    /// user dictionary and the ignore list. Nothing is cached: a caller keeps the result for as long as <see cref="SpellChecker.Generation"/> and the text stand.
    /// </summary>
    public static IReadOnlyList<SpellMark> Marks(IReadOnlyList<SpellWord> words, SpellChecker checker, CultureInfo ui)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(checker);
        ArgumentNullException.ThrowIfNull(ui);
        var marks = new List<SpellMark>();
        foreach (var word in words)
        {
            if (SpellLanguages.For(word.Language, ui) is not { } id || checker.IsCorrect(word.Text, id))
            {
                continue;
            }

            marks.Add(new SpellMark(word.Start, word.End, id, word.Text));
        }

        marks.Sort(static (a, b) => a.Start.CompareTo(b.Start));
        return marks;
    }
}
