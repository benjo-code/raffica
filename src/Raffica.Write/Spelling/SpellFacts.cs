using Raffica.Write.Model;
using Raffica.Write.Proofing;

namespace Raffica.Write.Spelling;

/// <summary>Why a spelling command cannot run at the caret (for the rules; <see cref="None"/> when it can).</summary>
internal enum SpellRefusal
{
    /// <summary>Nothing stands in the way.</summary>
    None,

    /// <summary>The spell check is off, so there are no marks to walk or act on.</summary>
    SpellingOff,

    /// <summary>Only the start of the document is open.</summary>
    PrefixDocument,

    /// <summary>A caret in text that touches no word, so there is no language to set.</summary>
    NoWord,

    /// <summary>The caret is not in a word that is marked as misspelled.</summary>
    NoMark,
}

/// <summary>The words of a <see cref="SpellRefusal"/> in the UI language; no document text.</summary>
internal static class SpellWording
{
    /// <summary>The reason of a refusal, or null for <see cref="SpellRefusal.None"/>.</summary>
    public static string? ReasonText(SpellRefusal refusal) => refusal switch
    {
        SpellRefusal.None => null,
        SpellRefusal.SpellingOff => WriteStrings.ReasonSpellOff,
        SpellRefusal.PrefixDocument => WriteStrings.ReasonSpellPrefix,
        SpellRefusal.NoWord => WriteStrings.ReasonSpellNoWord,
        SpellRefusal.NoMark => WriteStrings.ReasonSpellNoMark,
        _ => throw new ArgumentOutOfRangeException(nameof(refusal)),
    };
}

/// <summary>
/// A word that is marked as misspelled, as the menu and the commands act on it: where it is (the paragraph object and the offsets of the projection the marks were found on), the dictionary that judged it and the word itself.
/// <see cref="Word"/> is the projection's slice (it can hold a soft hyphen, a zero-width joiner or another form of the letters) and serves the check that the word is still there; <see cref="Lookup"/> is the text the checker judged and is what Add, Ignore all and Suggest use. Both are document text: they go to the menu and the replacement check and never into a log line or an exception.
/// </summary>
internal sealed record SpellTarget(StoryRef Story, Paragraph Paragraph, int Start, int End, SpellDictionaryId Dictionary, string Word, string Lookup)
{
    /// <summary>The start of the word as a position.</summary>
    public TextPosition StartPosition => new(Story, Paragraph, Start);

    /// <summary>The end of the word as a position.</summary>
    public TextPosition EndPosition => new(Story, Paragraph, End);

    /// <summary>The word as a range.</summary>
    public TextRange Range => new(StartPosition, EndPosition);
}
