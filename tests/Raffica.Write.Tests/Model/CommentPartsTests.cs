using System.IO.Compression;
using System.Xml.Linq;
using Raffica.Write.Docx;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Model;

/// <summary>The comments part is made on first use, like the notes part; ids and the extended entry stay consistent.</summary>
public sealed class CommentPartsTests
{
    private static readonly XNamespace W = XmlSnippets.W;
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private static readonly XNamespace W15 = "http://schemas.microsoft.com/office/word/2012/wordml";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static WordDocument Empty() => new(new Story(new OoxmlRoot(W + "document", [])));

    private static Comment Made(int id, string text)
    {
        var story = new Story(new OoxmlRoot(W + "comment", [new XAttribute(XNamespace.Xmlns + "w", XmlSnippets.W)]));
        var run = new Run();
        run.Content.Add(new TextContent(text));
        var paragraph = new Paragraph();
        paragraph.Inlines.Add(run);
        story.Blocks.Add(paragraph);
        return new Comment(id, story) { Author = "Ann", Initials = "A", DateText = "2026-12-04T10:00:00Z" };
    }

    private static string Text(Comment comment) =>
        string.Concat(((Paragraph)comment.Content.Blocks[0]).Inlines.OfType<Run>().SelectMany(r => r.Content).OfType<TextContent>().Select(t => t.Text));

    private static Dictionary<string, byte[]> Entries(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries.Where(e => !e.FullName.EndsWith('/')))
        {
            using var stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            entries[entry.FullName] = memory.ToArray();
        }

        return entries;
    }

    [Fact]
    public void EnsureMakesTheCollectionOnceAndKeepsAnExistingOne()
    {
        using var file = DocxFile.Open(BlankDocument.Create(PaperSize.A4));
        Assert.Null(file.Model.Comments);

        var made = CommentParts.Ensure(file.Model);
        var again = CommentParts.Ensure(file.Model);

        Assert.Same(made, again);
        Assert.Same(made, file.Model.Comments);
        Assert.Empty(made.Comments);
        Assert.Equal(W + "comments", made.Root.Name);
        var declared = made.Root.Attributes.Where(a => a.IsNamespaceDeclaration).Select(a => a.Value).ToList();
        Assert.Contains(W.NamespaceName, declared);
        Assert.Contains(W14.NamespaceName, declared);
        Assert.Contains(W15.NamespaceName, declared);

        var existing = new CommentCollection(new OoxmlRoot(W + "comments", [new XAttribute(XNamespace.Xmlns + "w", XmlSnippets.W)]));
        var model = Empty();
        model.Comments = existing;
        Assert.Same(existing, CommentParts.Ensure(model));
    }

    [Fact]
    public void AMadeRootLetsEnsureParaIdWriteAParagraphIdWithoutAnotherDeclaration()
    {
        var comments = CommentParts.Ensure(Empty());
        var comment = Made(0, "text");
        comments.Add(comment);

        var id = comments.EnsureParaId(comment);

        Assert.Equal(id, comment.ParaId);
        Assert.Single(comments.Root.Attributes, a => a.IsNamespaceDeclaration && a.Value == W14.NamespaceName);
        var ignorable = comments.Root.Attributes.Single(a => a.Name.LocalName == "Ignorable").Value.Split(' ');
        Assert.Contains("w14", ignorable);
    }

    [Fact]
    public void NextIdAvoidsEveryIdInUse()
    {
        var comments = CommentParts.Ensure(Empty());
        Assert.Equal(0, comments.NextId());
        Assert.Equal(0, comments.NextId([]));

        comments.Add(Made(3, "a"));
        comments.Add(Made(1, "b"));
        Assert.Equal(4, comments.NextId());
        Assert.Equal(4, comments.NextId([0, 2]));
        Assert.Equal(10, comments.NextId([9, 2]));
        Assert.Equal(7, comments.NextId([6]));
        Assert.Equal(4, comments.NextId([-5]));

        var lone = new CommentCollection(new OoxmlRoot(W + "comments", []));
        Assert.Equal(0, lone.NextId([-4, -1]));
        Assert.Throws<InvalidOperationException>(() => lone.NextId([int.MaxValue]));
        Assert.Throws<ArgumentNullException>(() => lone.NextId(null!));
    }

    [Fact]
    public void AddAndRemoveKeepTheListConsistent()
    {
        var comments = CommentParts.Ensure(Empty());
        var first = Made(0, "a");
        var second = Made(1, "b");
        comments.Add(first);
        comments.Add(second);

        Assert.Equal(new[] { first, second }, comments.Comments);
        Assert.Throws<ArgumentException>(() => comments.Add(first));
        Assert.Throws<ArgumentNullException>(() => comments.Add(null!));
        Assert.True(comments.Remove(first));
        Assert.False(comments.Remove(first));
        Assert.False(comments.Remove(Made(0, "other")));
        Assert.Equal(new[] { second }, comments.Comments);
    }

    [Fact]
    public async Task AMadeCollectionIsSavedAndReadAgain()
    {
        using var folder = new TempFolder();
        var first = folder.File("first.docx");
        var second = folder.File("second.docx");
        using (var file = DocxFile.Open(BlankDocument.Create(PaperSize.A4)))
        {
            var comments = CommentParts.Ensure(file.Model);
            comments.Add(Made(comments.NextId(), "Please check"));
            await file.SaveAsync(first, Cancel);
        }

        var entries = Entries(first);
        Assert.Contains("word/comments.xml", entries.Keys);
        Assert.DoesNotContain("word/commentsExtended.xml", entries.Keys);
        Assert.Contains("wordprocessingml.comments+xml", System.Text.Encoding.UTF8.GetString(entries["[Content_Types].xml"]), StringComparison.Ordinal);
        Assert.Contains("relationships/comments\"", System.Text.Encoding.UTF8.GetString(entries["word/_rels/document.xml.rels"]), StringComparison.Ordinal);

        using (var reopened = DocxFile.Open(first))
        {
            var comment = Assert.Single(reopened.Model.Comments!.Comments);
            Assert.Equal("Please check", Text(comment));
            Assert.Equal("Ann", comment.Author);
            await reopened.SaveAsync(second, Cancel);
        }

        var again = Entries(second);
        Assert.Contains("word/comments.xml", again.Keys);
        Assert.Equal(entries.Keys.Order(StringComparer.Ordinal), again.Keys.Order(StringComparer.Ordinal));
        using var last = DocxFile.Open(second);
        Assert.Equal("Please check", Text(Assert.Single(last.Model.Comments!.Comments)));
    }

    [Fact]
    public async Task AMadeCollectionPassesTheRecoveryCopyGuardToo()
    {
        using var folder = new TempFolder();
        var copy = folder.File("copy.docx");
        using var file = DocxFile.Open(BlankDocument.Create(PaperSize.A4));
        var comments = CommentParts.Ensure(file.Model);
        var comment = Made(comments.NextId(), "Copy");
        comments.Add(comment);
        comments.EnsureParaId(comment);
        comment.Done = true;

        await file.SaveSnapshotAsync(copy, Cancel);

        using var reopened = DocxFile.Open(copy);
        var read = Assert.Single(reopened.Model.Comments!.Comments);
        Assert.True(read.Done);
        Assert.Contains("word/commentsExtended.xml", Entries(copy).Keys);
    }

    [Fact]
    public async Task RemoveTakesTheExtendedEntryOfTheComment()
    {
        using var folder = new TempFolder();
        var first = folder.File("first.docx");
        var second = folder.File("second.docx");
        using (var file = DocxFile.Open(BlankDocument.Create(PaperSize.A4)))
        {
            var comments = CommentParts.Ensure(file.Model);
            var done = Made(comments.NextId(), "done one");
            comments.Add(done);
            comments.EnsureParaId(done);
            done.Done = true;
            var plain = Made(comments.NextId(), "plain one");
            comments.Add(plain);
            await file.SaveAsync(first, Cancel);
        }

        using (var file = DocxFile.Open(first))
        {
            var comments = file.Model.Comments!;
            Assert.Equal(2, comments.Comments.Count);
            Assert.Single(XDocument.Load(new MemoryStream(Entries(first)["word/commentsExtended.xml"])).Root!.Elements(W15 + "commentEx"));
            var done = comments.Comments.Single(c => c.Done);

            Assert.True(comments.Remove(done));
            Assert.Empty(comments.ExtendedKeptChildren);
            await file.SaveAsync(second, Cancel);
        }

        using var reopened = DocxFile.Open(second);
        var left = Assert.Single(reopened.Model.Comments!.Comments);
        Assert.Equal("plain one", Text(left));
        Assert.Empty(XDocument.Load(new MemoryStream(Entries(second)["word/commentsExtended.xml"])).Root!.Elements(W15 + "commentEx"));
    }

    [Fact]
    public void RemoveLeavesAKeptExtendedEntryOfAnotherCommentAlone()
    {
        var comments = CommentParts.Ensure(Empty());
        var comment = Made(0, "a");
        comments.Add(comment);
        var kept = new KeptChild(5, new UnknownContent(new XElement(W15 + "commentEx", new XAttribute(W15 + "paraId", "0000ABCD"))));
        comments.ExtendedKeptChildren.Add(kept);

        Assert.True(comments.Remove(comment));

        Assert.Same(kept, Assert.Single(comments.ExtendedKeptChildren));
    }
}
