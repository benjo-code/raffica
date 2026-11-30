using System.Text;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>A field that spans more than one paragraph of one list of blocks: the begin is in the first paragraph, the end in the last.</summary>
/// <param name="First">The index of the first paragraph (it holds the begin).</param>
/// <param name="Last">The index of the last paragraph (it holds the end).</param>
/// <param name="Instruction">The instruction of the field as it stands in its instruction runs (not trimmed).</param>
internal sealed record FieldRange(int First, int Last, string Instruction)
{
    /// <summary>True when the field has a separate, so what follows it up to the end is its result.</summary>
    public bool HasSeparate { get; init; }
}

/// <summary>
/// Finds the fields that span paragraphs of a list of blocks. <see cref="FieldScanner"/> reads one paragraph at a time, so a field whose begin and end are in different paragraphs is an unclosed field there; this walk follows the
/// field marks over the paragraphs of one list (the same marks the scanner reads: begin, instruction text, separate, end, in the runs of links, simple fields, controls and tracked changes) and keeps the outermost fields
/// that close in a later paragraph (a field nested in one lies within its paragraphs). A field inside a table cell or a block content control is found when that list is asked for. Costs one pass over the list and
/// allocates only when a field is open.
/// </summary>
internal static class FieldRanges
{
    private const int MaxRestarts = 256;

    /// <summary>The fields of the list that span paragraphs, in order; null when it has none.</summary>
    public static List<FieldRange>? In(IList<Block> container)
    {
        ArgumentNullException.ThrowIfNull(container);
        List<FieldRange>? found = null;
        var start = 0;

        // A field that is never closed (an orphan begin) would swallow every later field: when a pass ends with a field still open, the paragraph that opened it is skipped and the pass starts again after it.
        // The number of restarts is bounded so a list full of orphans costs a bounded time.
        for (var restarts = 0; restarts <= MaxRestarts; restarts++)
        {
            var state = new State();
            for (var i = start; i < container.Count; i++)
            {
                if (container[i] is not Paragraph paragraph)
                {
                    continue;
                }

                state.Index = i;
                Walk(paragraph.Inlines, state);
                if (state.Closed is { } closed)
                {
                    (found ??= []).Add(closed);
                    state.Closed = null;
                }
            }

            if (state.Depth == 0 || state.OutermostBegin < 0)
            {
                break;
            }

            start = state.OutermostBegin + 1;
        }

        return found;
    }

    private sealed class State
    {
        public int Index { get; set; }

        public int Depth { get; set; }

        // The paragraph of the begin that opened the field that is open now (the outermost one), or -1.
        public int OutermostBegin { get; set; } = -1;

        // True once the outermost field that is open has had its separate: its instruction is complete.
        public bool Separated { get; set; }

        public StringBuilder? Instruction { get; set; }

        public FieldRange? Closed { get; set; }
    }

    private static void Walk(IList<Inline> inlines, State state)
    {
        for (var i = 0; i < inlines.Count; i++)
        {
            if (inlines[i] is Run run)
            {
                for (var c = 0; c < run.Content.Count; c++)
                {
                    Mark(run.Content[c], state);
                }
            }
            else if (ParagraphMap.ChildrenOf(inlines[i]) is { } children)
            {
                Walk(children, state);
            }
        }
    }

    private static void Mark(RunContent content, State state)
    {
        switch (content)
        {
            case FieldChar { Kind: FieldCharKind.Begin }:
                state.Depth++;
                if (state.Depth == 1)
                {
                    state.OutermostBegin = state.Index;
                    state.Separated = false;
                    state.Instruction = null;
                }

                break;
            case InstructionText text when state.Depth == 1 && !state.Separated:
                (state.Instruction ??= new StringBuilder()).Append(text.Text);
                break;
            case FieldChar { Kind: FieldCharKind.Separate } when state.Depth == 1:
                state.Separated = true;
                break;
            case FieldChar { Kind: FieldCharKind.End } when state.Depth > 0:
                state.Depth--;
                if (state.Depth == 0)
                {
                    if (state.Index > state.OutermostBegin)
                    {
                        state.Closed = new FieldRange(state.OutermostBegin, state.Index, state.Instruction?.ToString() ?? string.Empty) { HasSeparate = state.Separated };
                    }

                    state.OutermostBegin = -1;
                }

                break;
            default:
                break;
        }
    }
}
