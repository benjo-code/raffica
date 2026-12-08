using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>Why an edit near a table of contents was refused: it would change something inside the field, or only part of it.</summary>
public enum FieldRefusalKind
{
    /// <summary>The caret (a typed character, Enter, a paste at a collapsed selection) is in the field, edges included.</summary>
    InsideToc,

    /// <summary>The selection takes part of the field: the field goes whole or not at all.</summary>
    PartOfToc,
}

/// <summary>The refusal of an edit that touches a table of contents (<see cref="TextEditor.LastFieldRefusal"/>); <see cref="Reason"/> is the sentence a view shows.</summary>
public sealed record FieldRefusal(FieldRefusalKind Kind)
{
    /// <summary>The reason a table of contents cannot be edited by hand.</summary>
    public const string TocReason = "This table of contents updates itself. Change the headings, or remove it.";

    public string Reason { get; } = TocReason;
}

/// <summary>A <c>TOC</c> field that spans more than one paragraph of one list of blocks: the begin, the instruction and the separate are in the first paragraph, the end in the last.</summary>
/// <param name="First">The index of the first paragraph (it holds the begin).</param>
/// <param name="Last">The index of the last paragraph (it holds the end).</param>
/// <param name="Instruction">The instruction of the field as it stands in its instruction runs (not trimmed), which a refresh reads and never rewrites.</param>
internal sealed record TocRange(int First, int Last, string Instruction = "");

/// <summary>
/// Finds the table of contents of a list of blocks: of the fields that span its paragraphs (<see cref="FieldRanges"/>), those named <c>TOC</c> that have a separate. A table of contents inside a table cell or a block
/// content control is found when that list is asked for.
/// </summary>
internal static class TocRanges
{
    /// <summary>The table of contents of the list, in order; null when it has none.</summary>
    public static List<TocRange>? In(IList<Block> container) => Among(FieldRanges.In(container));

    /// <summary>The tables of contents among the fields that span paragraphs (<see cref="FieldRanges.In"/>), in order; null when there is none.</summary>
    public static List<TocRange>? Among(List<FieldRange>? fields)
    {
        if (fields is null)
        {
            return null;
        }

        List<TocRange>? found = null;
        foreach (var field in fields)
        {
            if (field.HasSeparate && FieldInstruction.Parse(field.Instruction).Name == "TOC")
            {
                (found ??= []).Add(new TocRange(field.First, field.Last, field.Instruction));
            }
        }

        return found;
    }

    /// <summary>The table of contents of the list that holds the paragraph at <paramref name="index"/>, or null.</summary>
    public static TocRange? Around(IList<Block> container, int index) => In(container)?.FirstOrDefault(r => index >= r.First && index <= r.Last);
}
