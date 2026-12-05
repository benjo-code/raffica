using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Spelling;

namespace Raffica.Write.Commands;

/// <summary>
/// Why a spelling command cannot run now, for the rules, read lazily per command like <see cref="CommentFactsSource"/>: nothing exists before the first question, nothing is read for a tab without an editing session, and the
/// answers are remembered for the state they were read for (the model and its edit stamp and moves, the selection, the checker's generation and the runner's change count), so a refresh of the ribbon asks the runner again
/// only after something changed. The asks come from the refresh of the ribbon, never from the key path of typing.
/// </summary>
internal sealed class SpellFactsSource
{
    private ((WordDocument Model, long Moves, TextRange Selection) Key, SpellRefusal Value)? _language;
    private ((WordDocument Model, EditStamp Stamp, long Moves, TextRange Selection, int Generation, int Changes) Key, SpellRefusal Value)? _mark;

    /// <summary>How many times the document or the runner was looked at for the facts (tests; 0 before the first ask that needs one).</summary>
    public int Reads { get; private set; }

    /// <summary>What stands in the way of the command <paramref name="id"/>; <paramref name="runner"/> is the runner of the tab (null before it was made) and <paramref name="spellingOn"/> the setting.</summary>
    public SpellRefusal Read(WriteTab? tab, SpellRunner? runner, bool spellingOn, string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (tab is null || WriteCommandIds.IsSpellSwitch(id))
        {
            return SpellRefusal.None;
        }

        if (tab.Docx.IsPrefix)
        {
            return SpellRefusal.PrefixDocument;
        }

        switch (id)
        {
            case WriteCommandIds.SpellLanguage:
                return LanguageRefusal(tab);
            case WriteCommandIds.SpellNext:
                return spellingOn ? SpellRefusal.None : SpellRefusal.SpellingOff;
            default:
                if (!spellingOn)
                {
                    return SpellRefusal.SpellingOff;
                }

                return MarkRefusal(tab, runner);
        }
    }

    // The language command needs a selection, or a caret that touches a word; a tab without a session has none yet and the command makes it (as every command that edits does).
    private SpellRefusal LanguageRefusal(WriteTab tab)
    {
        if (tab.Editor is not { BlockedReason: null } session || session.Selection is not { } selection)
        {
            return SpellRefusal.None;
        }

        var key = (tab.Docx.Model, tab.Docx.Model.Edits.Moves, selection);
        if (_language is { } kept && kept.Key == key)
        {
            return kept.Value;
        }

        Reads++;
        var value = session.Editor.CaretTouchesNoWord(selection) ? SpellRefusal.NoWord : SpellRefusal.None;
        _language = (key, value);
        return value;
    }

    // Suggestions, Ignore all and Add act on a marked word at the caret (or the word a selection starts in).
    private SpellRefusal MarkRefusal(WriteTab tab, SpellRunner? runner)
    {
        if (runner is null || tab.Editor is not { BlockedReason: null } session || session.Selection is not { } selection)
        {
            return SpellRefusal.NoMark;
        }

        var model = tab.Docx.Model;
        var key = (model, model.Edits.Stamp, model.Edits.Moves, selection, runner.Generation, runner.ChangeCount);
        if (_mark is { } kept && kept.Key == key)
        {
            return kept.Value;
        }

        Reads++;
        var value = runner.MarkAt(selection.IsEmpty ? selection.End : selection.Start) is null ? SpellRefusal.NoMark : SpellRefusal.None;
        _mark = (key, value);
        return value;
    }
}
