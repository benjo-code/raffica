using System.Diagnostics;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// The cost of the link operations grows with the paragraph, not with the square of it: a paragraph of a hostile file with tens of thousands of links (or of simple fields beside a link) must not freeze a click, the state of a
/// command or a typed key. The bound is wide on purpose, many times what the linear code takes on a slow machine; code that reads the whole paragraph once per link needs minutes here.
/// </summary>
[Collection(WallClockGroup.Name)]
public sealed class LinkCostTests
{
    private const int Many = 24_000;

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private static Run OneLetter()
    {
        var run = new Run();
        run.Content.Add(new TextContent("a"));
        return run;
    }

    private static (TextEditor Editor, Paragraph Paragraph) Setup(Func<int, Inline> inline, IProjectionHost host)
    {
        var story = new Story(new OoxmlRoot(System.Xml.Linq.XName.Get("document", Raffica.Write.Tests.Support.XmlSnippets.W), []));
        var paragraph = new Paragraph();
        for (var i = 0; i < Many; i++)
        {
            paragraph.Inlines.Add(inline(i));
        }

        story.Blocks.Add(paragraph);
        var document = new WordDocument(story);
        return (new TextEditor(document, (_, _) => host) { AcceptsAddress = _ => true }, paragraph);
    }

    private static Hyperlink Link()
    {
        var link = new Hyperlink { Anchor = "x" };
        link.Inlines.Add(OneLetter());
        return link;
    }

    private static void Use(TextEditor editor, Paragraph first)
    {
        var watch = Stopwatch.StartNew();
        var paragraph = first;
        TextPosition At(int offset) => new(StoryRef.Body, paragraph, offset);
        var length = ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text.Length;

        Assert.NotNull(editor.LinkAt(At(length - 1)));
        Assert.NotNull(editor.RefusalForLink(new TextRange(At(0), At(length))));
        editor.RefusalForLink(new TextRange(At(length), At(length)));

        // A key at the end, a key over a selection, and two lines of plain text.
        var typed = editor.InsertText(new TextRange(At(length), At(length)), "x");
        paragraph = typed.Caret.Paragraph;
        editor.InsertText(new TextRange(At(1), At(length - 1)), "y");
        Assert.NotNull(editor.History.Undo());
        paragraph = (Paragraph)editor.History.Undo()!.Caret.Paragraph;
        editor.InsertText(new TextRange(At(length / 2), At(length / 2)), "one\ntwo");

        Assert.True(watch.Elapsed < Bound, $"{watch.Elapsed.TotalSeconds:0.0} s");
    }

    [Fact]
    public void AParagraphOfManyLinksCostsNoMoreThanItsLength()
    {
        var (editor, paragraph) = Setup(_ => Link(), ProjectionHost.Plain);

        Use(editor, paragraph);
    }

    // A simple field with a value is one piece without content: its place is looked up by its run.
    [Fact]
    public void AParagraphOfManyFieldsAndLinksCostsNoMoreThanItsLength()
    {
        var (editor, paragraph) = Setup(
            i =>
            {
                if (i % 2 == 1)
                {
                    return Link();
                }

                var field = new SimpleField(" DATE ");
                field.Inlines.Add(OneLetter());
                return field;
            },
            new Values());

        Use(editor, paragraph);
    }

    private sealed class Values : IProjectionHost
    {
        public string? FieldValue(string instruction) => "v";

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => false;
    }
}
