namespace Raffica.Write.Editing;

/// <summary>What the rules of the formatting commands need to know about a selection, read without changing anything (<see cref="TextEditor.ReadFormatFacts"/>).</summary>
/// <param name="HasStylesPart">Whether the file has a styles part (a file without one has no style to choose or update).</param>
/// <param name="StyleDefined">Whether the paragraph style of the selection (the default paragraph style of the file for a paragraph without one) is defined in the file.</param>
/// <param name="StyleMixed">Whether the selection touches paragraphs of different paragraph styles.</param>
/// <param name="HasOverrides">Whether the selection has direct formatting that Clear direct formatting would remove.</param>
/// <param name="CanUpdateStyle">Whether Update style to match would move something into the style.</param>
/// <param name="Language">The language tag (<c>w:lang w:val</c>, effective: styles and document defaults included) of the whole selection; null when the selection is mixed (see <paramref name="LanguageMixed"/>), names none, or was not read.</param>
/// <param name="LanguageMixed">Whether the selection holds runs of different languages (tags compared ignoring case).</param>
/// <param name="StartLanguage">
/// For a selection (never a caret) that is not mixed and has no <paramref name="Language"/>: the language a caret at its start has, or null when the text there has none either. Such a selection covers no character
/// (from the end of a paragraph to the start of the next), covers text without a language, or is not read.
/// </param>
public readonly record struct FormatFacts(bool HasStylesPart, bool StyleDefined, bool StyleMixed, bool HasOverrides, bool CanUpdateStyle, string? Language = null, bool LanguageMixed = false, string? StartLanguage = null)
{
    /// <summary>The facts of a selection that is not read (nothing to ask): nothing is held back by the facts, and no language is known.</summary>
    public static FormatFacts Unknown => new(true, true, false, true, true);
}
