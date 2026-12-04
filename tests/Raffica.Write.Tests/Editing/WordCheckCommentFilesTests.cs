using System.Text.Json;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// The files of the Word check of milestone 4.6b (<c>Docs/write-word-check.md</c>, "Comments (milestone 4.6b)"): what every comment operation leaves (add, reply, reply to a reply, resolve, reopen, edit, delete a reply, delete a root,
/// delete the last comment), on a document that has no comments part and on one that has, each saved by <see cref="DocxFile.SaveAsync(string, CancellationToken)"/>. <see cref="MakeCommentCheckFiles"/> writes them into the folder named by
/// <c>RAFFICA_WORD_CHECK_DIR</c> (and does nothing without it), each with <c>&lt;name&gt;.model.json</c>: the comments in the order of Word's collection with author, initials, scope text, done state and the index of the ancestor.
/// Then <c>pwsh tools/word-open-check.ps1 &lt;files&gt;</c> (exit 0: Word opens every file without repair) and <c>pwsh tools/word-comments.ps1 &lt;docx&gt;</c> for each (exit 0: Word's list equals the model's).
/// </summary>
public sealed class WordCheckCommentFilesTests
{
    private const string FolderVariable = "RAFFICA_WORD_CHECK_DIR";

    private static readonly CommentAuthor s_ann = new("Ann Author", "AA");
    private static readonly CommentAuthor s_ben = new("Ben", "B");

    private const string Text = "First paragraph with some words to comment on.\nSecond paragraph, also with words.\nThird paragraph at the end.";

    // The host of the editor here: a comment reference takes no room, as the layout's host says.
    private sealed class Host : IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => false;

        public bool HasText(RunContent content) => content is not CommentReference;
    }

    private static readonly Host s_host = new();

    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

    private static TextEditor Editor(WordDocument model) => new(model, (_, _) => s_host);

    private static TextPosition At(WordDocument model, int block, int offset) => new(StoryRef.Body, (Paragraph)model.Body.Blocks[block], offset);

    private static TextRange Range(WordDocument model, int block, int from, int to) => new(At(model, block, from), At(model, block, to));

    private static int IdOf(WordDocument model, string text) => model.Comments!.Comments.Single(c => CommentText.PlainText(c) == text).Id;

    /// <summary>A document of three paragraphs; with <paramref name="withComments"/> it carries a thread (a root and a reply) and a plain comment, saved, so that the part came from a file.</summary>
    private static async Task<string> BaseAsync(string folder, bool withComments, CancellationToken token)
    {
        var path = Path.Combine(folder, withComments ? "base-with-part.docx" : "base-plain.docx");
        using var file = DocxFile.Open(BlankDocument.Create(PaperSize.A4));
        var editor = Editor(file.Model);
        var start = At(file.Model, 0, 0);
        Assert.NotNull(editor.InsertText(new TextRange(start, start), Text));
        if (withComments)
        {
            Assert.NotNull(editor.AddComment(Range(file.Model, 0, 6, 15), "Root one", s_ann));
            Assert.NotNull(editor.ReplyToComment(IdOf(file.Model, "Root one"), "Reply one", s_ben));
            Assert.NotNull(editor.AddComment(Range(file.Model, 1, 7, 16), "Plain one", s_ann));
        }

        await file.SaveAsync(path, token);
        return path;
    }

    private sealed record Line(string Author, string Initials, string Scope, bool Done, int Ancestor);

    // The comments in the order of Word's collection (document order of the root's anchor, a thread's replies right behind it) with what Word is asked for.
    private static List<Line> ModelOf(WordDocument model)
    {
        var view = CommentAnchors.View(model, (_, _) => s_host);
        var ordered = view.Threads.SelectMany(t => new[] { t.Root }.Concat(t.Replies)).ToList();
        string Scope(Comment comment)
        {
            if (view.AnchorOf(comment) is not { } anchor)
            {
                return string.Empty;
            }

            string TextOf(Paragraph paragraph) => ParagraphProjection.Build(paragraph, s_host).Text;
            if (ReferenceEquals(anchor.Start.Paragraph, anchor.End.Paragraph))
            {
                return TextOf(anchor.Start.Paragraph)[anchor.Start.Offset..anchor.End.Offset];
            }

            return TextOf(anchor.Start.Paragraph)[anchor.Start.Offset..] + "\r" + TextOf(anchor.End.Paragraph)[..anchor.End.Offset];
        }

        int AncestorOf(Comment comment)
        {
            var thread = view.Threads.First(t => ReferenceEquals(t.Root, comment) || t.Replies.Any(r => ReferenceEquals(r, comment)));
            return ReferenceEquals(thread.Root, comment) ? 0 : ordered.FindIndex(c => ReferenceEquals(c, thread.Root)) + 1;
        }

        return [.. ordered.Select(c => new Line(c.Author ?? string.Empty, c.Initials ?? string.Empty, Scope(c), c.Done, AncestorOf(c)))];
    }

    private static string Json(WordDocument model) =>
        JsonSerializer.Serialize(ModelOf(model).Select(l => new { author = l.Author, initials = l.Initials, scope = l.Scope, done = l.Done, ancestor = l.Ancestor }), s_json);

    private sealed record Check(string Name, bool WithPart, Action<TextEditor, WordDocument> Run);

    private static List<Check> Checks() =>
    [
        new("add", false, (e, m) => Assert.NotNull(e.AddComment(Range(m, 2, 0, 5), "New comment", s_ann))),
        new("add-across-paragraphs", false, (e, m) => Assert.NotNull(e.AddComment(new TextRange(At(m, 0, 35), At(m, 1, 6)), "Across", s_ann))),
        new("reply", false, (e, m) =>
        {
            Assert.NotNull(e.AddComment(Range(m, 0, 6, 15), "Root", s_ann));
            Assert.NotNull(e.ReplyToComment(IdOf(m, "Root"), "Reply", s_ben));
        }),
        new("reply-to-reply", false, (e, m) =>
        {
            Assert.NotNull(e.AddComment(Range(m, 0, 6, 15), "Root", s_ann));
            Assert.NotNull(e.ReplyToComment(IdOf(m, "Root"), "Reply", s_ben));
            Assert.NotNull(e.ReplyToComment(IdOf(m, "Reply"), "Reply to the reply", s_ann));
        }),
        new("resolve", false, (e, m) =>
        {
            Assert.NotNull(e.AddComment(Range(m, 0, 6, 15), "Root", s_ann));
            Assert.NotNull(e.ReplyToComment(IdOf(m, "Root"), "Reply", s_ben));
            Assert.NotNull(e.SetCommentResolved(IdOf(m, "Root"), true));
        }),
        new("reopen", false, (e, m) =>
        {
            Assert.NotNull(e.AddComment(Range(m, 0, 6, 15), "Root", s_ann));
            Assert.NotNull(e.ReplyToComment(IdOf(m, "Root"), "Reply", s_ben));
            Assert.NotNull(e.SetCommentResolved(IdOf(m, "Root"), true));
            Assert.NotNull(e.SetCommentResolved(IdOf(m, "Root"), false));
        }),
        new("edit", false, (e, m) =>
        {
            Assert.NotNull(e.AddComment(Range(m, 0, 6, 15), "Root", s_ann));
            Assert.NotNull(e.SetCommentText(IdOf(m, "Root"), "Edited text\nsecond line"));
        }),
        new("delete-reply", false, (e, m) =>
        {
            Assert.NotNull(e.AddComment(Range(m, 0, 6, 15), "Root", s_ann));
            Assert.NotNull(e.ReplyToComment(IdOf(m, "Root"), "Reply", s_ben));
            Assert.NotNull(e.DeleteComment(IdOf(m, "Reply")));
        }),
        new("delete-root", false, (e, m) =>
        {
            Assert.NotNull(e.AddComment(Range(m, 0, 6, 15), "Root", s_ann));
            Assert.NotNull(e.ReplyToComment(IdOf(m, "Root"), "Reply", s_ben));
            Assert.NotNull(e.AddComment(Range(m, 2, 0, 5), "Other", s_ann));
            Assert.NotNull(e.DeleteComment(IdOf(m, "Root")));
        }),
        new("empty-part-after-the-last-delete", false, (e, m) =>
        {
            Assert.NotNull(e.AddComment(Range(m, 0, 6, 15), "Root", s_ann));
            Assert.NotNull(e.ReplyToComment(IdOf(m, "Root"), "Reply", s_ben));
            Assert.NotNull(e.DeleteComment(IdOf(m, "Root")));
        }),

        new("part-add", true, (e, m) => Assert.NotNull(e.AddComment(Range(m, 2, 0, 5), "New comment", s_ann))),
        new("part-reply", true, (e, m) => Assert.NotNull(e.ReplyToComment(IdOf(m, "Root one"), "Second reply", s_ann))),
        new("part-reply-to-reply", true, (e, m) => Assert.NotNull(e.ReplyToComment(IdOf(m, "Reply one"), "Reply to the reply", s_ann))),
        new("part-reply-to-plain", true, (e, m) => Assert.NotNull(e.ReplyToComment(IdOf(m, "Plain one"), "Reply to a plain comment", s_ben))),
        new("part-resolve", true, (e, m) => Assert.NotNull(e.SetCommentResolved(IdOf(m, "Root one"), true))),
        new("part-resolve-a-plain-comment", true, (e, m) => Assert.NotNull(e.SetCommentResolved(IdOf(m, "Plain one"), true))),
        new("part-reopen", true, (e, m) =>
        {
            Assert.NotNull(e.SetCommentResolved(IdOf(m, "Root one"), true));
            Assert.NotNull(e.SetCommentResolved(IdOf(m, "Root one"), false));
        }),
        new("part-edit", true, (e, m) => Assert.NotNull(e.SetCommentText(IdOf(m, "Root one"), "Edited text\nsecond line"))),
        new("part-edit-a-reply", true, (e, m) => Assert.NotNull(e.SetCommentText(IdOf(m, "Reply one"), "Edited reply"))),
        new("part-delete-reply", true, (e, m) => Assert.NotNull(e.DeleteComment(IdOf(m, "Reply one")))),
        new("part-delete-root", true, (e, m) => Assert.NotNull(e.DeleteComment(IdOf(m, "Root one")))),
        new("part-delete-plain", true, (e, m) => Assert.NotNull(e.DeleteComment(IdOf(m, "Plain one")))),
        new("part-empty-part-after-the-last-delete", true, (e, m) =>
        {
            Assert.NotNull(e.DeleteComment(IdOf(m, "Root one")));
            Assert.NotNull(e.DeleteComment(IdOf(m, "Plain one")));
        }),
        new("part-undone", true, (e, m) =>
        {
            Assert.NotNull(e.AddComment(Range(m, 2, 0, 5), "New comment", s_ann));
            Assert.NotNull(e.SetCommentResolved(IdOf(m, "Root one"), true));
            Assert.NotNull(e.History.Undo());
            Assert.NotNull(e.History.Undo());
        }),
    ];

    /// <summary>Makes every check file and its model list into <paramref name="folder"/>.</summary>
    private static async Task<List<string>> MakeAsync(string folder, CancellationToken token)
    {
        Directory.CreateDirectory(folder);
        var plain = await BaseAsync(folder, withComments: false, token);
        var withPart = await BaseAsync(folder, withComments: true, token);
        var names = new List<string>();
        foreach (var check in Checks())
        {
            using var file = DocxFile.Open(check.WithPart ? withPart : plain);
            var editor = Editor(file.Model);
            check.Run(editor, file.Model);
            var path = Path.Combine(folder, check.Name + ".docx");
            await file.SaveAsync(path, token);
            await File.WriteAllTextAsync(Path.Combine(folder, check.Name + ".model.json"), Json(file.Model), token);
            names.Add(check.Name);
        }

        return names;
    }

    [Fact]
    public async Task MakeCommentCheckFiles()
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable);
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(folder), "Set RAFFICA_WORD_CHECK_DIR to a folder to make the Word-check files.");

        var names = await MakeAsync(folder!, TestContext.Current.CancellationToken);

        Assert.NotEmpty(names);
    }

    [Fact]
    public async Task EveryCheckFileOpensAgainWithTheListItsModelWritesDown()
    {
        using var folder = new Raffica.Write.Tests.Support.TempFolder();
        var token = TestContext.Current.CancellationToken;

        var names = await MakeAsync(folder.Path, token);

        Assert.Equal(Checks().Count, names.Count);
        foreach (var name in names)
        {
            using var reopened = DocxFile.Open(Path.Combine(folder.Path, name + ".docx"));
            Assert.Equal(await File.ReadAllTextAsync(Path.Combine(folder.Path, name + ".model.json"), token), Json(reopened.Model));
        }
    }

    [Fact]
    public async Task TheFileWhoseLastCommentWasDeletedHoldsNoCommentAtAll()
    {
        using var folder = new Raffica.Write.Tests.Support.TempFolder();
        var token = TestContext.Current.CancellationToken;

        await MakeAsync(folder.Path, token);

        foreach (var name in new[] { "empty-part-after-the-last-delete", "part-empty-part-after-the-last-delete" })
        {
            using var reopened = DocxFile.Open(Path.Combine(folder.Path, name + ".docx"));
            Assert.Empty(reopened.Model.Comments?.Comments ?? []);
            Assert.Equal("[]", Json(reopened.Model));
        }
    }
}
