using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>The counts of a piece of text: words, characters without white space, all characters (a surrogate pair is one) and paragraphs with a word.</summary>
public readonly record struct TextCounts(int Words, int Characters, int CharactersWithSpaces, int Paragraphs)
{
    public static TextCounts operator +(TextCounts left, TextCounts right) => Add(left, right);

    public static TextCounts Add(TextCounts left, TextCounts right) =>
        new(left.Words + right.Words, left.Characters + right.Characters, left.CharactersWithSpaces + right.CharactersWithSpaces, left.Paragraphs + right.Paragraphs);
}

/// <summary>
/// Counts the words of a document as Word does. A word is a longest run of characters that are not white space in the text of a paragraph, and that text is the one <see cref="ParagraphProjection"/> gives: deleted and hidden text are
/// not in it, the result of a field is. A picture is nothing (no word, no character, no split), a note reference is one character whatever its number and never a word, and only a paragraph with a word counts as one.
/// </summary>
/// <remarks>
/// The counts of a block do not depend on the layout its hosts came from (<see cref="CountingHost"/>): the strips of the writing view know no note numbers and no page numbers, the pages do.
/// </remarks>
public static class WordCount
{
    // Stands for a note reference in the text that is counted. No document holds it: XML allows no such character.
    private const char NoteMark = '\u0002';

    /// <summary>The counts of the projected text of a paragraph (or of any text); it counts no paragraph.</summary>
    public static TextCounts Of(string projectedText)
    {
        ArgumentNullException.ThrowIfNull(projectedText);
        var words = 0;
        var characters = 0;
        var spaces = 0;
        var inWord = false;
        var previous = '\0';
        foreach (var c in projectedText)
        {
            if (char.IsWhiteSpace(c))
            {
                spaces++;
                inWord = false;
            }
            else if (c == NoteMark)
            {
                characters++;
            }
            else if (c != ParagraphProjection.ObjectChar && !char.IsSurrogatePair(previous, c))
            {
                characters++;
                if (!inWord)
                {
                    inWord = true;
                    words++;
                }
            }

            previous = c;
        }

        return new TextCounts(words, characters, characters + spaces, 0);
    }

    /// <summary>The counts of one paragraph, read through the host the layout used for it; it counts as a paragraph when it holds a word.</summary>
    public static TextCounts OfParagraph(Paragraph paragraph, IProjectionHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var counts = Of(ParagraphProjection.Build(paragraph, new CountingHost(host)).Text);
        return counts.Words > 0 ? counts with { Paragraphs = 1 } : counts;
    }

    /// <summary>The counts of a top-level block of the body with everything in it (<see cref="ParagraphsOf"/>); <paramref name="hosts"/> gives the projection host of each paragraph.</summary>
    public static TextCounts OfBlock(Block block, Func<StoryRef, Paragraph, IProjectionHost> hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        var counts = default(TextCounts);
        foreach (var paragraph in ParagraphsOf(block))
        {
            counts += OfParagraph(paragraph, hosts(StoryRef.Body, paragraph));
        }

        return counts;
    }

    /// <summary>The paragraphs a block holds in document order: itself, or those of its table cells and block content controls, down to the depth the editor's other walks stop at. A block of any other kind holds none.</summary>
    public static IEnumerable<Paragraph> ParagraphsOf(Block block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return BookmarkOperations.ParagraphsOf([block]);
    }

    /// <summary>
    /// What the layouts of the two views agree on: which runs are hidden. A note reference is <see cref="NoteMark"/> in both, and a field has its stored result (a page number follows the pagination, so its length could change with no
    /// edit of its paragraph).
    /// </summary>
    private sealed class CountingHost(IProjectionHost layout) : IProjectionHost
    {
        private static readonly string s_noteMark = NoteMark.ToString();

        public string? FieldValue(string instruction) => null;

        public bool IsHidden(Run run) => layout.IsHidden(run);

        public bool HasText(RunContent content) => content is FootnoteReference or EndnoteReference || layout.HasText(content);

        public string? NoteMarkText(RunContent reference) => reference is FootnoteReference or EndnoteReference ? s_noteMark : null;
    }
}
