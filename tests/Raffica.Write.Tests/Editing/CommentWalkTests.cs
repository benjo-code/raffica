using System.Text;
using Raffica.Write.Docx.Xml;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>The walk through the comment threads (milestone 4.6b, Task 8): <see cref="TextEditor.StepComment"/> in document order and round the ends, the root of a thread, and the paragraphs a range covers.</summary>
public sealed class CommentWalkTests
{
    private const string Namespaces = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" xmlns:w15=\"http://schemas.microsoft.com/office/word/2012/wordml\"";

    private static string R(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string Marked(int id, string before, string word, string after = "") =>
        R(before) + $"<w:commentRangeStart w:id=\"{id}\"/>" + R(word) + $"<w:commentRangeEnd w:id=\"{id}\"/><w:r><w:commentReference w:id=\"{id}\"/></w:r>" + R(after);

    private static string C(int id, string paraId, string? parent = null) =>
        $"<w:comment w:id=\"{id}\" w:author=\"Ann\" w:initials=\"A\" w:date=\"2026-12-04T10:00:00Z\"><w:p w14:paraId=\"{paraId}\">{R("c" + id)}</w:p></w:comment>";

    private sealed class Host : IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => false;

        public bool HasText(RunContent content) => content is not CommentReference;
    }

    private static readonly Host s_host = new();

    private static (TextEditor Editor, WordDocument Document) Open(string[] paragraphs, string comments, string? extended = null)
    {
        var document = LayoutModel.Document(string.Concat(paragraphs.Select(p => $"<w:p>{p}</w:p>")), LayoutModel.StylesPart(string.Empty));
        using var part = new MemoryStream(Encoding.UTF8.GetBytes($"<w:comments {Namespaces}>{comments}</w:comments>"));
        using var ext = extended is null ? null : new MemoryStream(Encoding.UTF8.GetBytes($"<w15:commentsEx {Namespaces}>{extended}</w15:commentsEx>"));
        document.Comments = CommentsXml.Read(part, ext);
        return (new TextEditor(document, (_, _) => s_host, format: new LayoutEffectiveFormat(document)), document);
    }

    private static Paragraph Para(WordDocument document, int index) => (Paragraph)document.Body.Blocks[index];

    private static TextPosition At(WordDocument document, int paragraph, int offset) => new(StoryRef.Body, Para(document, paragraph), offset);

    [Fact]
    public void TheWalkGoesInDocumentOrderAndRoundTheEnds()
    {
        // Comment 2 stands before comment 1 in the text, whatever the order of the part says.
        var (editor, document) = Open([Marked(2, "aa ", "bb", " cc"), "plain", Marked(1, "dd ", "ee", " ff")], C(1, "00000001") + C(2, "00000002"));
        var all = document.Comments!.Comments;

        Assert.Same(all.Single(c => c.Id == 2), editor.StepComment(At(document, 1, 0), forward: false, out var wrapped));
        Assert.False(wrapped);
        Assert.Same(all.Single(c => c.Id == 1), editor.StepComment(At(document, 1, 0), forward: true, out wrapped));
        Assert.False(wrapped);

        // From inside a comment the next thread is the one after it; after the last the walk goes round to the first and says so.
        Assert.Same(all.Single(c => c.Id == 1), editor.StepComment(At(document, 0, 4), forward: true, out wrapped));
        Assert.False(wrapped);
        Assert.Same(all.Single(c => c.Id == 2), editor.StepComment(At(document, 2, 4), forward: true, out wrapped));
        Assert.True(wrapped);
        Assert.Same(all.Single(c => c.Id == 1), editor.StepComment(At(document, 0, 4), forward: false, out wrapped));
        Assert.True(wrapped);

        // Before the first comment and after the last one, the position decides.
        Assert.Same(all.Single(c => c.Id == 2), editor.StepComment(At(document, 0, 0), forward: true, out wrapped));
        Assert.False(wrapped);
        Assert.Same(all.Single(c => c.Id == 2), editor.StepComment(At(document, 2, 0), forward: false, out wrapped));
        Assert.False(wrapped);
        Assert.Same(all.Single(c => c.Id == 2), editor.StepComment(At(document, 2, 9), forward: true, out wrapped));
        Assert.True(wrapped);
    }

    [Fact]
    public void ARepliesThreadIsOneStopAndItsRootIsFound()
    {
        const string extended = "<w15:commentEx w15:paraId=\"00000001\" w15:done=\"0\"/><w15:commentEx w15:paraId=\"00000002\" w15:paraIdParent=\"00000001\" w15:done=\"0\"/>";
        var (editor, document) = Open([Marked(1, "aa ", "bb", " cc") + Marked(2, "", "xx"), "tail"], C(1, "00000001") + C(2, "00000002"), extended);
        var all = document.Comments!.Comments;
        var root = all.Single(c => c.Id == 1);
        var reply = all.Single(c => c.Id == 2);

        Assert.Same(root, editor.RootOfComment(reply));
        Assert.Same(root, editor.RootOfComment(root));
        Assert.Same(root, editor.StepComment(At(document, 1, 0), forward: true, out var wrapped));
        Assert.True(wrapped);
        Assert.Same(root, editor.StepComment(At(document, 1, 0), forward: false, out wrapped));
        Assert.False(wrapped);
    }

    [Fact]
    public void ADocumentWithoutCommentsOrNoPositionStartsAtTheEnds()
    {
        var (editor, document) = Open([Marked(1, "aa ", "bb"), "tail"], C(1, "00000001"));
        Assert.NotNull(editor.StepComment(null, forward: true, out var wrapped));
        Assert.False(wrapped);

        var (bare, plain) = Open(["one", "two"], string.Empty);
        Assert.Null(bare.StepComment(At(plain, 0, 0), forward: true, out _));
        Assert.Null(bare.StepComment(null, forward: false, out _));
        Assert.NotNull(document);
    }

    [Fact]
    public void TheParagraphsOfARangeAreListedInOrderAndBounded()
    {
        var document = LayoutModel.Document("<w:p>" + R("one") + "</w:p><w:p>" + R("two") + "</w:p><w:p>" + R("three") + "</w:p><w:p>" + R("four") + "</w:p>", LayoutModel.StylesPart(string.Empty));
        var start = At(document, 1, 1);
        var end = At(document, 3, 2);

        var found = CommentAnchors.ParagraphsBetween(document, start, end, 10);
        Assert.Equal([Para(document, 1), Para(document, 2), Para(document, 3)], found);
        Assert.Equal([Para(document, 1), Para(document, 2)], CommentAnchors.ParagraphsBetween(document, start, end, 2));
        Assert.Empty(CommentAnchors.ParagraphsBetween(document, end, start, 10));
        Assert.Empty(CommentAnchors.ParagraphsBetween(document, start, end, 0));
        Assert.Single(CommentAnchors.ParagraphsBetween(document, start, start, 10));
    }
}
