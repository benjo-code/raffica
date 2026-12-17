using Raffica.Shell.Frame;
using Raffica.Write.Editing;
using Raffica.Write.Proofing;

namespace Raffica.Write.Commands;

/// <summary>
/// The languages the proofing language command offers: the three dictionaries that ship, by the tag the command writes (<c>en-US</c>, <c>en-GB</c>, <c>de-DE</c>) and the name in the UI language. The tag is what
/// <c>TextEditor.SetLanguage</c> writes into the run (<c>w:lang</c>), and <see cref="SpellLanguages.For"/> maps it back to a dictionary.
/// </summary>
internal static class SpellLanguageChoices
{
    /// <summary>The tags, in the order of the list.</summary>
    public static IReadOnlyList<string> Tags { get; } = ["en-US", "en-GB", "de-DE"];

    /// <summary>Whether <paramref name="tag"/> is one of the tags a choice may carry.</summary>
    public static bool IsValid(string? tag) => tag is not null && Tags.Contains(tag, StringComparer.Ordinal);

    /// <summary>The name of a language in the UI language.</summary>
    public static string LabelOf(string tag) => tag switch
    {
        "en-US" => WriteStrings.SpellLanguageEnUs,
        "en-GB" => WriteStrings.SpellLanguageEnGb,
        "de-DE" => WriteStrings.SpellLanguageDe,
        _ => tag,
    };

    /// <summary>What the picker shows for the language of a run: the name of the choice, the tag of a language without a dictionary, or "Unknown language" when nothing of the tag can be shown.</summary>
    public static string ShownFor(string runLanguage)
    {
        if (TagOf(runLanguage) is { } tag)
        {
            return LabelOf(tag);
        }

        var shown = Spelling.LanguageNames.Clean(runLanguage);
        return shown.Length > 0 ? shown : WriteStrings.SpellLanguageUnknown;
    }

    /// <summary>The tag of the dictionary that checks a run in <paramref name="runLanguage"/>, or null when that language has no dictionary or none is given.</summary>
    public static string? TagOf(string? runLanguage)
    {
        if (string.IsNullOrWhiteSpace(runLanguage))
        {
            return null;
        }

        return SpellLanguages.For(runLanguage, System.Globalization.CultureInfo.InvariantCulture) switch
        {
            SpellDictionaryId.EnglishUs => "en-US",
            SpellDictionaryId.EnglishGb => "en-GB",
            SpellDictionaryId.German => "de-DE",
            _ => null,
        };
    }
}

/// <summary>
/// The picker of the proofing language: what it shows (the language of the selection, "Mixed", or the tag of a language that has no dictionary), the lazy list it opens with and what a choice runs. Nothing is read when the
/// ribbon is built: the list is asked when it opens and the value comes from the format facts the window already holds. A choice calls <paramref name="run"/> with the command id and the tag
/// (<c>WriteWindow.RunCommand(id, payload)</c>, which validates it).
/// </summary>
/// <param name="facts">The facts of the selection.</param>
/// <param name="run">Runs a value command with its payload; false when it was refused.</param>
internal sealed class SpellPickers(Func<FormatFacts> facts, Func<string, object?, bool> run)
{
    /// <summary>How many times the list was asked (a list is read when it opens, never before; tests pin that).</summary>
    internal int ListReads { get; private set; }

    /// <summary>The picker of a command, or null when the command is no picker.</summary>
    public PickerDefinition? For(string commandId) => commandId == WriteCommandIds.SpellLanguage
        ? new PickerDefinition(
            () =>
            {
                ListReads++;
                return [.. SpellLanguageChoices.Tags.Select(t => new PickerItem(t, SpellLanguageChoices.LabelOf(t)))];
            },
            id => run(WriteCommandIds.SpellLanguage, id),
            () => facts() is { LanguageMixed: false } f ? SpellLanguageChoices.TagOf(f.Language) : null,
            () => facts().LanguageMixed,
            () => facts() is { LanguageMixed: false, Language: { Length: > 0 } language } ? SpellLanguageChoices.ShownFor(language) : null,
            Width: 190)
        : null;
}
