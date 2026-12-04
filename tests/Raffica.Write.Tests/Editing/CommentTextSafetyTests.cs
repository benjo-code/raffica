using System.Diagnostics;
using System.IO.Compression;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// The text of a comment is made XML-safe the way the other text paths do it (<see cref="TextBoundaries.Lines"/>, one implementation), so a pasted lone surrogate or U+FFFE never reaches the writer, and a comments part that could not be read
/// is never replaced (milestone 4.6b, final review).
/// </summary>
public sealed class CommentTextSafetyTests
{
    private static readonly CommentAuthor s_ann = new("Ann", "A");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // Characters XML 1.0 cannot hold, as a paste can bring them.
    public static TheoryData<string, string> Bad => new()
    {
        { "lone high surrogate", "\uD83D" },
        { "lone low surrogate", "\uDE00" },
        { "U+FFFE", "\uFFFE" },
        { "U+FFFF", "\uFFFF" },
    };

    private static (DocxFile File, TextEditor Editor, WordDocument Model) Blank()
    {
        var file = DocxFile.Open(BlankDocument.Create(PaperSize.A4));
        var model = file.Model;
        var editor = new TextEditor(model, (_, _) => ProjectionHost.Plain);
        var start = new TextPosition(StoryRef.Body, model.Body.Blocks.OfType<Paragraph>().First(), 0);
        editor.InsertText(new TextRange(start, start), "Alpha one two three");
        return (file, editor, model);
    }

    private static TextRange Word(WordDocument model)
    {
        var paragraph = (Paragraph)model.Body.Blocks.First();
        return new TextRange(new TextPosition(StoryRef.Body, paragraph, 6), new TextPosition(StoryRef.Body, paragraph, 9));
    }

    [Theory]
    [MemberData(nameof(Bad))]
    public async Task AnAddedCommentWithACharacterXmlCannotHoldIsCleanedAndSaves(string _, string bad)
    {
        using var folder = new TempFolder();
        var target = folder.File("add.docx");
        var (file, editor, model) = Blank();
        using (file)
        {
            Assert.NotNull(editor.AddComment(Word(model), "ab" + bad + "cd", s_ann));
            await file.SaveAsync(target, Cancel);
        }

        using var reopened = DocxFile.Open(target);
        Assert.Equal("abcd", CommentText.PlainText(Assert.Single(reopened.Model.Comments!.Comments)));
    }

    [Theory]
    [MemberData(nameof(Bad))]
    public async Task AReplyWithACharacterXmlCannotHoldIsCleanedAndSaves(string _, string bad)
    {
        using var folder = new TempFolder();
        var target = folder.File("reply.docx");
        var (file, editor, model) = Blank();
        using (file)
        {
            Assert.NotNull(editor.AddComment(Word(model), "Root", s_ann));
            Assert.NotNull(editor.ReplyToComment(0, "re" + bad + "ply", s_ann));
            await file.SaveAsync(target, Cancel);
        }

        using var reopened = DocxFile.Open(target);
        Assert.Equal(["Root", "reply"], reopened.Model.Comments!.Comments.Select(CommentText.PlainText).ToArray());
    }

    [Theory]
    [MemberData(nameof(Bad))]
    public async Task ANewTextWithACharacterXmlCannotHoldIsCleanedAndSaves(string _, string bad)
    {
        using var folder = new TempFolder();
        var target = folder.File("edit.docx");
        var (file, editor, model) = Blank();
        using (file)
        {
            Assert.NotNull(editor.AddComment(Word(model), "Root", s_ann));
            Assert.NotNull(editor.SetCommentText(0, "new" + bad + "text"));
            await file.SaveAsync(target, Cancel);
        }

        using var reopened = DocxFile.Open(target);
        Assert.Equal("newtext", CommentText.PlainText(Assert.Single(reopened.Model.Comments!.Comments)));
    }

    // Chosen by index: the test runner's own data handling would change control characters.
    private static readonly string[] s_nothing = ["\u0001\u0002\u0007", "\uD83D", " \uFFFE\u0000 \t"];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ATextOfNothingButWhatIsDroppedIsRefusedAsEmpty(int which)
    {
        var text = s_nothing[which];
        var (file, editor, model) = Blank();
        using (file)
        {
            Assert.Null(editor.AddComment(Word(model), text, s_ann));
            Assert.Equal(CommentRefusal.EmptyText, editor.LastCommentRefusal);
            Assert.Empty(model.Comments?.Comments ?? []);

            Assert.NotNull(editor.AddComment(Word(model), "Root", s_ann));
            Assert.Null(editor.ReplyToComment(0, text, s_ann));
            Assert.Equal(CommentRefusal.EmptyText, editor.LastCommentRefusal);
            Assert.Null(editor.SetCommentText(0, text));
            Assert.Equal(CommentRefusal.EmptyText, editor.LastCommentRefusal);
            Assert.Single(model.Comments!.Comments);
        }
    }

    /// <summary>The time bound of a long text; the class that asserts a time runs alone (<see cref="WallClockGroup"/>).</summary>
    [Collection(WallClockGroup.Name)]
    public sealed class Cost
    {
        [Fact]
        public void AOneMegabyteLineIsLaidIntoParagraphsInLinearTime()
        {
            var (file, editor, model) = Blank();
            using (file)
            {
                var text = new string('x', 1_000_000);
                var watch = Stopwatch.StartNew();
                Assert.NotNull(editor.AddComment(Word(model), text, s_ann));
                watch.Stop();
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed.TotalSeconds:F1} s");
                Assert.Equal(1_000_000, CommentText.PlainText(Assert.Single(model.Comments!.Comments)).Length);
            }
        }
    }

    // A comments part the reader refuses, in a document whose body fitted a prefix open.
    private static string CorruptWholeFitFile(TempFolder folder)
    {
        var path = folder.File("corrupt.docx");
        DocxBuilder.WithCorruptComments(path, 3);
        return path;
    }

    [Fact]
    public void AFullOpenRefusesAnUnreadableCommentsPart()
    {
        using var folder = new TempFolder();
        Assert.Throws<DocxFormatException>(() => DocxFile.Open(CorruptWholeFitFile(folder)));
    }

    [Fact]
    public async Task AWholeFitPrefixWithAnUnreadableCommentsPartRefusesCommentsAndNeverReplacesThePart()
    {
        using var folder = new TempFolder();
        var path = CorruptWholeFitFile(folder);
        string original;
        using (var archive = ZipFile.OpenRead(path))
        using (var reader = new StreamReader(archive.GetEntry("word/comments.xml")!.Open()))
        {
            original = reader.ReadToEnd();
        }

        using var file = DocxFile.OpenPrefix(path, 100);
        Assert.False(file.IsPrefix);

        // Reading never throws: the model has no comments and says why.
        Assert.Null(file.Model.Comments);
        Assert.True(file.Model.CommentsUnreadable);

        var editor = new TextEditor(file.Model, (_, _) => ProjectionHost.Plain);
        var paragraph = (Paragraph)file.Model.Body.Blocks[0];
        var range = new TextRange(new TextPosition(StoryRef.Body, paragraph, 0), new TextPosition(StoryRef.Body, paragraph, 4));
        Assert.Equal(CommentRefusal.CommentsPartUnreadable, editor.RefusalForComment(range));
        Assert.Null(editor.AddComment(range, "note", s_ann));
        Assert.Equal(CommentRefusal.CommentsPartUnreadable, editor.LastCommentRefusal);
        Assert.Null(editor.ReplyToComment(0, "note", s_ann));
        Assert.Equal(CommentRefusal.CommentsPartUnreadable, editor.LastCommentRefusal);
        Assert.Null(editor.SetCommentText(0, "note"));
        Assert.Equal(CommentRefusal.CommentsPartUnreadable, editor.LastCommentRefusal);
        Assert.Null(editor.SetCommentResolved(0, true));
        Assert.Equal(CommentRefusal.CommentsPartUnreadable, editor.LastCommentRefusal);
        Assert.Null(editor.DeleteComment(0));
        Assert.Equal(CommentRefusal.CommentsPartUnreadable, editor.LastCommentRefusal);

        // A save of the untouched model keeps the part exactly as it is.
        var kept = folder.File("kept.docx");
        await file.SaveAsync(kept, Cancel);
        using (var archive = ZipFile.OpenRead(kept))
        using (var reader = new StreamReader(archive.GetEntry("word/comments.xml")!.Open()))
        {
            Assert.Equal(original, reader.ReadToEnd());
        }

        // Belt and braces: even a collection put there by other code is not saved over the unreadable part.
        CommentParts.Ensure(file.Model);
        var forced = folder.File("forced.docx");
        var thrown = await Assert.ThrowsAsync<DocxSaveException>(() => file.SaveAsync(forced, Cancel));
        Assert.Equal(DocxSaveReason.ModelNotReadable, thrown.Reason);
        Assert.False(File.Exists(forced));
    }
}
