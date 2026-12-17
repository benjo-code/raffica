using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>The counts of a piece of text: words, characters without white space, all characters (UTF-16 units, as a text box counts them) and paragraphs.</summary>
public readonly record struct TextCounts(int Words, int Characters, int CharactersWithSpaces, int Paragraphs)
{
    public static TextCounts operator +(TextCounts left, TextCounts right) => Add(left, right);

    public static TextCounts Add(TextCounts left, TextCounts right) =>
        new(left.Words + right.Words, left.Characters + right.Characters, left.CharactersWithSpaces + right.CharactersWithSpaces, left.Paragraphs + right.Paragraphs);
}

/// <summary>
/// Counts the words of a document. A word is a longest run of characters that are not white space in the text of a paragraph, and that text is the one <see cref="ParagraphProjection"/> gives: deleted and hidden text are not in it,
/// the result of a field and the mark of a note are, and a picture is one character. A paragraph counts as one also when it is empty.
/// </summary>
public static class WordCount
{
    /// <summary>The counts of the projected text of a paragraph (or of any text); it counts no paragraph.</summary>
    public static TextCounts Of(string projectedText)
    {
        ArgumentNullException.ThrowIfNull(projectedText);
        var words = 0;
        var characters = 0;
        var inWord = false;
        foreach (var c in projectedText)
        {
            if (char.IsWhiteSpace(c))
            {
                inWord = false;
                continue;
            }

            characters++;
            if (!inWord)
            {
                inWord = true;
                words++;
            }
        }

        return new TextCounts(words, characters, projectedText.Length, 0);
    }

    /// <summary>The counts of one paragraph, read through the host the layout used for it.</summary>
    public static TextCounts OfParagraph(Paragraph paragraph, IProjectionHost host) =>
        Of(ParagraphProjection.Build(paragraph, host).Text) with { Paragraphs = 1 };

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
}
