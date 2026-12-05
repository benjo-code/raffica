using System.Runtime.CompilerServices;
using Raffica.Write.Model;
using Raffica.Write.Proofing;

namespace Raffica.Write.Spelling;

/// <summary>
/// What was found for one paragraph: the text it was checked against, the words the tokenizer offered (so a changed language or <c>noProof</c> is noticed without a text change), the checker generation the marks are
/// valid for and the marks. <see cref="Stamp"/> and <see cref="Moves"/> say for which state of the document the entry was last found equal to the paragraph's text (a read of the text is skipped while they are the document's).
/// A <see cref="Provisional"/> entry is an older entry brought to the paragraph's new text by <see cref="SpellMarkShift"/>; the sweep checks the paragraph again.
/// </summary>
internal sealed class SpellEntry(string text, IReadOnlyList<SpellWord> words, int generation, SpellMark[] marks, string? unsupported, bool provisional, EditStamp stamp, long moves, int epoch = 0)
{
    public string Text { get; } = text;

    public IReadOnlyList<SpellWord> Words { get; } = words;

    public int Generation { get; } = generation;

    public SpellMark[] Marks { get; } = marks;

    /// <summary>The language tag of the first word in a language with no dictionary, or null.</summary>
    public string? Unsupported { get; } = unsupported;

    public bool Provisional { get; } = provisional;

    public EditStamp Stamp { get; set; } = stamp;

    public long Moves { get; set; } = moves;

    /// <summary>The runner's epoch the entry was made in: a change nobody could attribute (an incomplete edit record) starts a new epoch and every older entry is read again.</summary>
    public int Epoch { get; set; } = epoch;

    /// <summary>The runner's serial the entry was last known to fit its paragraph in: an entry of the current serial fits the paragraph while only edits the runner reconciled have happened since (see <c>SpellRunner.Reconcile</c>); an edit nobody can place raises the serial and every older entry waits for the next check.</summary>
    public int Serial { get; set; }

    /// <summary>True while the entry was found current by its text alone (the paragraph read as the same text after an edit, or a result arrived after one): a changed language or <c>noProof</c> changes a run, not the text, so the sweep must compare the words before it trusts the entry.</summary>
    public bool WordsUnverified { get; set; }
}

/// <summary>The entries of a tab's paragraphs; weak, so a paragraph that leaves the document takes its entry with it. UI thread only.</summary>
internal sealed class SpellCache
{
    private readonly ConditionalWeakTable<Paragraph, SpellEntry> _entries = [];

    public bool TryGet(Paragraph paragraph, out SpellEntry entry) => _entries.TryGetValue(paragraph, out entry!);

    public void Set(Paragraph paragraph, SpellEntry entry) => _entries.AddOrUpdate(paragraph, entry);
}

/// <summary>Brings the marks of a paragraph to the text it has now, for the stretch until it is checked again: a mark whose word and the characters around it are untouched stays (moved by the change in length), every other goes.</summary>
internal static class SpellMarkShift
{
    public static SpellMark[] Apply(string oldText, string newText, SpellMark[] marks)
    {
        if (marks.Length == 0)
        {
            return marks;
        }

        var limit = Math.Min(oldText.Length, newText.Length);
        var prefix = 0;
        while (prefix < limit && oldText[prefix] == newText[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < limit - prefix && oldText[oldText.Length - 1 - suffix] == newText[newText.Length - 1 - suffix])
        {
            suffix++;
        }

        var delta = newText.Length - oldText.Length;
        var kept = new List<SpellMark>(marks.Length);
        foreach (var mark in marks)
        {
            // The character after the word decides where a word ends, the character before it where it starts: both must be inside the unchanged stretch.
            if (mark.End < prefix)
            {
                kept.Add(mark);
            }
            else if (mark.Start > oldText.Length - suffix)
            {
                kept.Add(mark with { Start = mark.Start + delta, End = mark.End + delta });
            }
        }

        return [.. kept];
    }
}
