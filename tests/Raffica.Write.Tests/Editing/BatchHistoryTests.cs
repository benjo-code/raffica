using System.IO.Compression;
using System.Xml.Linq;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>The history step of "replace all": many changed paragraphs of several lists and stories, undone and redone as one (milestone 4.5c).</summary>
public sealed class BatchHistoryTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string R(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string P(string inner) => $"<w:p>{inner}</w:p>";

    private static string Cell(string inner) => $"<w:tc>{inner}</w:tc>";

    private static string Table(string cells) => $"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr>{cells}</w:tr></w:tbl>";

    private static string Body() => P(R("ab body")) + Table(Cell(P(R("ab cell"))) + Cell(Table(Cell(P(R("ab nested")))) + P(R("none"))))
        + "<w:sdt><w:sdtPr/><w:sdtContent>" + P(R("ab control")) + "</w:sdtContent></w:sdt>" + P(R("last ab"));

    private static WordDocument Doc(string body) => LayoutModel.Document(body, LayoutModel.StylesPart(string.Empty));

    private static TextEditor EditorOf(WordDocument document, HistoryLimits? limits = null) =>
        new(document, (_, _) => ProjectionHost.Plain, limits: limits, format: new LayoutEffectiveFormat(document));

    private static IReadOnlyList<SearchHit> Find(TextEditor editor, string text = "ab")
    {
        var run = editor.Search(new SearchQuery(text), SearchScope.BodyAndNotes);
        while (!run.IsDone)
        {
            run.Step(50);
        }

        return run.Hits;
    }

    private static string Dump(WordDocument document) => ModelSnapshot.Of(document).ToString(SaveOptions.DisableFormatting);

    private static TextPosition At(WordDocument document, int block, int offset) => new(StoryRef.Body, (Paragraph)document.Body.Blocks[block], offset);

    private static EditResult Type(TextEditor editor, WordDocument document, int block, string text) => editor.InsertText(new TextRange(At(document, block, 0), At(document, block, 0)), text);

    // The text of a footnote, an endnote, a table cell and the body replaced at once, saved before, after, undone and redone.
    private static async Task<DocxFile> NotesFile(TempFolder folder)
    {
        var path = folder.File("notes.docx");
        DocxBuilder.WithBody(path, P(R("ab body")) + Table(Cell(P(R("ab cell")))) + P(R("ab last")));
        var file = DocxFile.Open(path);
        var editor = EditorOf(file.Model);
        Assert.NotNull(editor.InsertNote(At(file.Model, 0, 7), NoteType.Footnote));
        var note = editor.InsertNote(At(file.Model, 2, 7), NoteType.Endnote)!;
        Assert.NotNull(note);
        foreach (var story in new[] { file.Model.Footnotes!, file.Model.Endnotes! })
        {
            var first = story.Notes.Single(n => n.Kind == NoteKind.Normal);
            var paragraph = (Paragraph)first.Content.Blocks[0];
            var key = ReferenceEquals(story, file.Model.Footnotes) ? first.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) : "endnote:" + first.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var end = new TextPosition(new StoryRef(StoryKind.Note, key), paragraph, ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text.Length);
            editor.InsertText(new TextRange(end, end), "ab note");
        }

        var saved = folder.File("with-notes.docx");
        await file.SaveAsync(saved, Cancel);
        file.Dispose();
        return DocxFile.Open(saved);
    }

    private static async Task<Dictionary<string, byte[]>> Parts(DocxFile file, TempFolder folder)
    {
        var path = folder.File(Guid.NewGuid().ToString("N") + ".docx");
        await file.SaveAsync(path, Cancel);
        using var zip = ZipFile.OpenRead(path);
        var parts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var name in new[] { "word/document.xml", "word/footnotes.xml", "word/endnotes.xml" })
        {
            using var stream = zip.GetEntry(name)!.Open();
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory, Cancel);
            parts[name] = memory.ToArray();
        }

        return parts;
    }

    private static void SameParts(Dictionary<string, byte[]> expected, Dictionary<string, byte[]> actual)
    {
        foreach (var (name, bytes) in expected)
        {
            Assert.True(bytes.AsSpan().SequenceEqual(actual[name]), name);
        }
    }

    [Fact]
    public async Task OneUndoRestoresBodyCellAndFootnoteBytes()
    {
        using var folder = new TempFolder();
        using var file = await NotesFile(folder);
        var editor = EditorOf(file.Model);
        var before = await Parts(file, folder);
        var revision = file.Model.Edits.Revision;
        var hits = Find(editor);
        Assert.Equal(5, hits.Count);

        var result = editor.ReplaceAll(hits, "changed");

        Assert.Equal(5, result.Replaced);
        Assert.Equal(3, result.Result!.Changes.Select(c => c.Story).Distinct().Count());
        Assert.Equal(1, editor.History.UndoCount);
        var after = await Parts(file, folder);
        foreach (var name in before.Keys)
        {
            Assert.False(before[name].AsSpan().SequenceEqual(after[name]), name + " did not change");
        }

        var undone = editor.History.Undo();

        Assert.NotNull(undone);
        Assert.Equal(5, undone.Changes.Count);
        Assert.Equal(revision, file.Model.Edits.Revision);
        Assert.False(editor.History.CanUndo);
        SameParts(before, await Parts(file, folder));
    }

    [Fact]
    public async Task Redo()
    {
        using var folder = new TempFolder();
        using var file = await NotesFile(folder);
        var editor = EditorOf(file.Model);
        Assert.NotNull(editor.ReplaceAll(Find(editor), "changed").Result);
        var revision = file.Model.Edits.Revision;
        var after = await Parts(file, folder);

        // Twice: a redone step undoes and redoes like a new one.
        for (var i = 0; i < 2; i++)
        {
            Assert.NotNull(editor.History.Undo());
            Assert.True(editor.History.CanRedo);

            var redone = editor.History.Redo();

            Assert.NotNull(redone);
            Assert.Equal(5, redone.Changes.Count);
            Assert.All(redone.Changes, c => Assert.Equal((1, 1, 1), (c.Removed, c.Added, c.OldBlocks.Count)));
            Assert.Same(redone.Changes[0].Container[redone.Changes[0].First], redone.Caret.Paragraph);
            Assert.Equal(revision, file.Model.Edits.Revision);
            Assert.False(editor.History.CanRedo);
            SameParts(after, await Parts(file, folder));
        }
    }

    [Fact]
    public void OlderStepsStillUndoAfterABatch()
    {
        var document = Doc(Body());
        var editor = EditorOf(document);
        var original = Dump(document);
        Type(editor, document, 0, "first ");
        var typed = Dump(document);
        Assert.Equal(5, editor.ReplaceAll(Find(editor), "x").Replaced);
        var replaced = Dump(document);
        Type(editor, document, 3, "after ");

        Assert.Equal(3, editor.History.UndoCount);
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(replaced, Dump(document));
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(typed, Dump(document));
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(original, Dump(document));
        Assert.NotNull(editor.History.Redo());
        Assert.NotNull(editor.History.Redo());
        Assert.Equal(replaced, Dump(document));
    }

    [Fact]
    public void ABatchNeverTakesTyping()
    {
        var document = Doc(P(R("ab")));
        var editor = EditorOf(document);
        Type(editor, document, 0, "q");
        var result = editor.ReplaceAll(Find(editor), "x").Result!;
        editor.InsertText(new TextRange(result.Caret, result.Caret), "z");

        Assert.Equal(3, editor.History.UndoCount);
    }

    [Fact]
    public void AStepLargerThanTheByteLimitIsStillKept()
    {
        var document = Doc(Body());
        var editor = EditorOf(document, new HistoryLimits(10, 64));
        var original = Dump(document);
        Type(editor, document, 0, "q");
        var typed = Dump(document);

        Assert.Equal(5, editor.ReplaceAll(Find(editor), "x").Replaced);

        // The batch alone is over the limit: it stays and the older step goes.
        Assert.Equal(1, editor.History.UndoCount);
        Assert.True(editor.History.UndoBytes > 64);
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(typed, Dump(document));
        Assert.NotEqual(original, typed);
    }

    [Fact]
    public void TheStepCountsEveryChangedParagraphAgainstTheLimit()
    {
        long BytesOf(int paragraphs)
        {
            var document = Doc(string.Concat(Enumerable.Repeat(P(R("ab " + new string('y', 100))), paragraphs)));
            var editor = EditorOf(document);
            Assert.Equal(paragraphs, editor.ReplaceAll(Find(editor), "x").Replaced);
            return editor.History.UndoBytes;
        }

        var one = BytesOf(1);
        Assert.True(one > 2 * 2 * 100, one.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(50 * one, BytesOf(50));
    }

    [Fact]
    public void ADerivedRefreshAttachedToABatchUndoesWithIt()
    {
        var document = Doc(Body());
        var editor = EditorOf(document);
        Type(editor, document, 0, "q");
        var before = Dump(document);
        Assert.Equal(5, editor.ReplaceAll(Find(editor), "x").Replaced);

        // What a refresh does: two paragraphs go in above everything, so every block index of the body shifts by two.
        var above = new[] { new Paragraph(), new Paragraph() };
        document.Body.Blocks.Insert(0, above[0]);
        document.Body.Blocks.Insert(1, above[1]);
        Assert.Equal(AttachOutcome.Attached, editor.History.AttachDerived(new DerivedRecord([new BlockChange(StoryRef.Body, document.Body.Blocks, 0, 0, 2, [])])));
        var both = Dump(document);

        var undone = editor.History.Undo();

        Assert.NotNull(undone);
        Assert.Equal(before, Dump(document));
        Assert.True(undone.DerivedFirst);
        Assert.Single(undone.DerivedChanges!);
        var redone = editor.History.Redo();
        Assert.NotNull(redone);
        Assert.Equal(both, Dump(document));
        Assert.False(redone.DerivedFirst);
        Assert.NotNull(editor.History.Undo());
        Assert.NotNull(editor.History.Undo());
        Assert.False(editor.History.CanUndo);
    }

    [Fact]
    public void ABatchWhoseBlocksNoLongerFitUndoesNothing()
    {
        var document = Doc(Body());
        var editor = EditorOf(document);
        Assert.Equal(5, editor.ReplaceAll(Find(editor), "x").Replaced);

        // The model changed behind the history's back without a new revision: the last block of the step is not there any more.
        document.Body.Blocks.RemoveAt(document.Body.Blocks.Count - 1);
        var broken = Dump(document);

        Assert.Null(editor.History.Undo());
        Assert.Equal(broken, Dump(document));
        Assert.False(editor.History.CanUndo);
    }

    [Fact]
    public void ABlockTheHistoryCannotPlaceClearsIt()
    {
        var document = Doc(Body());
        var editor = EditorOf(document);
        Type(editor, document, 0, "q");
        var revision = editor.History.BeginOperation();
        var stranger = new List<Block> { new Paragraph() };
        document.Edits.Raise();
        var result = new EditResult(new TextPosition(StoryRef.Body, (Paragraph)stranger[0], 0), [new BlockChange(StoryRef.Body, stranger, 0, 1, 1, [new Paragraph()])]);

        editor.History.RecordBatch(result, default, revision);

        Assert.False(editor.History.CanUndo);
    }
}
