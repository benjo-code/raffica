using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using Xunit;
using static Raffica.Write.Tests.Support.TocDocument;

namespace Raffica.Write.Tests.Editing;

/// <summary>Finding every field that spans paragraphs of one list of blocks (a bibliography, an index, a table of contents), and asking the editor whether a paragraph lies in one.</summary>
public sealed class FieldRangesTests
{
    private const string Bibliography = " BIBLIOGRAPHY \\l 1033 ";

    // A field over one paragraph per entry: the begin, the instruction and the separate in the first, the end in the last.
    private static List<Paragraph> Spanning(string instruction, params string[] entries)
    {
        var paragraphs = entries.Select(_ => new Paragraph()).ToList();
        paragraphs[0].Inlines.Add(Mark(FieldCharKind.Begin));
        paragraphs[0].Inlines.Add(Code(instruction));
        paragraphs[0].Inlines.Add(Mark(FieldCharKind.Separate));
        for (var i = 0; i < entries.Length; i++)
        {
            paragraphs[i].Inlines.Add(Text(entries[i]));
        }

        paragraphs[^1].Inlines.Add(Mark(FieldCharKind.End));
        return paragraphs;
    }

    private static Paragraph Orphan()
    {
        var paragraph = new Paragraph();
        paragraph.Inlines.Add(Mark(FieldCharKind.Begin));
        paragraph.Inlines.Add(Code(" SEQ Figure "));
        paragraph.Inlines.Add(Text("never closed"));
        return paragraph;
    }

    private static List<(int First, int Last)> Found(IList<Block> blocks) => (FieldRanges.In(blocks) ?? []).Select(r => (r.First, r.Last)).ToList();

    private static TextEditor Editor(WordDocument document) => new(document, (_, _) => ProjectionHost.Plain);

    [Fact]
    public void ABibliographyOverThreeParagraphsIsOneRange()
    {
        var document = Document([Plain("a"), .. Spanning(Bibliography, "one", "two", "three"), Plain("b")]);

        var range = Assert.Single(FieldRanges.In(document.Body.Blocks)!);
        Assert.Equal((1, 3, Bibliography), (range.First, range.Last, range.Instruction));
        Assert.Null(TocRanges.In(document.Body.Blocks));
        Assert.False(FieldView.IsInTableOfContents(document.Body.Blocks, 2));
    }

    [Fact]
    public void ATocIsAlsoARange()
    {
        var document = Document([.. Toc(nested: true, "One", "Two"), Plain("x"), .. Spanning(" INDEX \\c 2 ", "a", "b")]);

        Assert.Equal([(0, 1), (3, 4)], Found(document.Body.Blocks));
        Assert.Equal([(0, 1)], (TocRanges.In(document.Body.Blocks) ?? []).Select(r => (r.First, r.Last)).ToList());
    }

    [Fact]
    public void AFieldWithoutASeparateIsARangeButNoToc()
    {
        var paragraphs = Spanning(" TOC \\o ", "a", "b");
        paragraphs[0].Inlines.RemoveAt(2);
        var document = Document([.. paragraphs]);

        Assert.Equal([(0, 1)], Found(document.Body.Blocks));
        Assert.Null(TocRanges.In(document.Body.Blocks));
    }

    [Fact]
    public void AFieldInOneParagraphIsNoRange()
    {
        var single = Spanning(" REF _Ref1 \\h ", "shown");
        var document = Document(Plain("a"), single[0], Plain("b"));

        Assert.Null(FieldRanges.In(document.Body.Blocks));
        Assert.False(Editor(document).IsInMultiParagraphField(document.Body.Blocks, 1));
    }

    [Fact]
    public void AnOrphanBeginDoesNotSwallowALaterField()
    {
        var document = Document([Plain("a"), Orphan(), .. Spanning(Bibliography, "c", "d"), Plain("x"), Orphan(), .. Spanning(Bibliography, "e", "f", "g"), Plain("y")]);

        Assert.Equal([(2, 3), (6, 8)], Found(document.Body.Blocks));
    }

    [Fact]
    public void ARangeInATableCellIsFoundForThatList()
    {
        var cell = new TableCell();
        cell.Blocks.Add(Plain("head"));
        foreach (var paragraph in Spanning(Bibliography, "one", "two"))
        {
            cell.Blocks.Add(paragraph);
        }

        var row = new TableRow();
        row.Items.Add(cell);
        var table = new Table();
        table.Rows.Add(row);
        var document = Document(Plain("a"), table, Plain("b"));
        var editor = Editor(document);

        Assert.Null(FieldRanges.In(document.Body.Blocks));
        Assert.Equal([(1, 2)], Found(cell.Blocks));
        Assert.True(editor.IsInMultiParagraphField(cell.Blocks, 2));
        Assert.False(editor.IsInMultiParagraphField(cell.Blocks, 0));
        Assert.False(editor.IsInMultiParagraphField(document.Body.Blocks, 1));
    }

    [Fact]
    public void ParagraphsOutsideTheRangeAreNotInside()
    {
        var document = Document([Plain("a"), .. Spanning(Bibliography, "one", "two", "three"), Plain("b")]);
        var editor = Editor(document);
        var body = document.Body.Blocks;

        Assert.Equal([false, true, true, true, false], Enumerable.Range(0, body.Count).Select(i => editor.IsInMultiParagraphField(body, i)).ToList());
    }

    [Fact]
    public void TypingInsideStaysAllowedAndTheAnswerFollowsTheEdits()
    {
        var document = Document([Plain("a"), .. Spanning(Bibliography, "one", "two", "three"), Plain("b")]);
        var editor = Editor(document);
        var body = document.Body.Blocks;
        Assert.True(editor.IsInMultiParagraphField(body, 1));

        var inside = new TextPosition(StoryRef.Body, (Paragraph)body[2], 1);
        Assert.NotEmpty(editor.InsertText(new TextRange(inside, inside), "x").Changes);
        Assert.Null(editor.LastFieldRefusal);

        var before = new TextPosition(StoryRef.Body, (Paragraph)body[0], 1);
        Assert.NotEmpty(editor.SplitParagraph(new TextRange(before, before)).Changes);
        Assert.False(editor.IsInMultiParagraphField(body, 1));
        Assert.True(editor.IsInMultiParagraphField(body, 4));

        Assert.NotNull(editor.History.Undo());
        Assert.True(editor.IsInMultiParagraphField(body, 1));
        Assert.False(editor.IsInMultiParagraphField(body, 4));
    }
}
