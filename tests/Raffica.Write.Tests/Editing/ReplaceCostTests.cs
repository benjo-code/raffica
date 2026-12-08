using System.Diagnostics;
using System.Globalization;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// The cost of "replace all" grows with the text and the hits, not with their product: tens of thousands of hits in one paragraph or in as many paragraphs must not freeze the app. The bound is wide on purpose, many times
/// what the linear code takes on a slow machine; code that reads a paragraph or a story once per hit needs minutes here.
/// </summary>
[Collection(WallClockGroup.Name)]
public sealed class ReplaceCostTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private static string R(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string P(string inner) => $"<w:p>{inner}</w:p>";

    private static string Many(int count, Func<int, string> one) => string.Concat(Enumerable.Range(0, count).Select(one));

    private static TextEditor EditorOf(WordDocument document) => new(document, (_, _) => ProjectionHost.Plain, format: new LayoutEffectiveFormat(document));

    // With <paramref name="foreign"/> the hits come from the search of another editor, so the editor that replaces looks every paragraph up itself.
    private static void Run(string label, WordDocument document, string query, string by, int expected, bool foreign = false)
    {
        var editor = EditorOf(document);
        var search = (foreign ? EditorOf(document) : editor).Search(new SearchQuery(query), SearchScope.BodyAndNotes);
        while (!search.IsDone)
        {
            search.Step(1000);
        }

        var watch = Stopwatch.StartNew();
        var result = editor.ReplaceAll(search.Hits, by);
        var replaced = watch.Elapsed;
        Assert.NotNull(editor.History.Undo());
        var undone = watch.Elapsed;
        Assert.NotNull(editor.History.Redo());
        var redone = watch.Elapsed;
        Assert.Equal(expected, result.Replaced);
        TestContext.Current.TestOutputHelper!.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{label}: {result.Replaced} hits in {result.Result!.Changes.Count} paragraphs, replace {replaced.TotalMilliseconds:0} ms, undo {(undone - replaced).TotalMilliseconds:0} ms, redo {(redone - undone).TotalMilliseconds:0} ms, step {editor.History.UndoBytes / 1024} KiB"));
        Assert.True(redone < Bound, $"{label}: {redone.TotalSeconds:0.0} s");
    }

    [Fact]
    public void ManyHitsInOneRun() => Run("one run", LayoutModel.Document(P(R(new string('a', 100_000)))), "a", "b\tc", 100_000);

    [Fact]
    public void ManyHitsInOneParagraphOfManyRuns() =>
        Run("many runs", LayoutModel.Document(P(Many(40_000, _ => R("xa") + R("by")))), "ab", "cd", 40_000);

    // Every hit crosses the end of a bookmark, so every new text waits for it.
    [Fact]
    public void ManyHitsThatCrossABookmark() =>
        Run(
            "crossed bookmarks",
            LayoutModel.Document(P(Many(20_000, i => $"<w:bookmarkStart w:id=\"{i}\" w:name=\"m{i}\"/>" + R("xa") + $"<w:bookmarkEnd w:id=\"{i}\"/>" + R("by")))),
            "ab",
            "cd",
            20_000);

    [Fact]
    public void ManyParagraphsWithAHit() => Run("paragraphs", LayoutModel.Document(Many(50_000, _ => P(R("an ab here")))), "ab", "cd", 50_000);

    [Fact]
    public void ManyCellsAndControlsWithAHit()
    {
        var rows = Many(10_000, _ => "<w:tr><w:tc>" + P(R("ab")) + "</w:tc><w:tc><w:sdt><w:sdtPr/><w:sdtContent>" + P(R("ab")) + "</w:sdtContent></w:sdt></w:tc></w:tr>");
        var controls = Many(10_000, _ => "<w:sdt><w:sdtPr/><w:sdtContent>" + P(R("ab")) + "</w:sdtContent></w:sdt>");
        Run("cells and controls", LayoutModel.Document("<w:tbl><w:tblPr/><w:tblGrid/>" + rows + "</w:tbl>" + controls), "ab", "cd", 30_000);
    }

    // One hit in each note, half footnotes and half endnotes: every note is a story of its own, which must not be looked up by walking all notes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManyNotesWithAHit(bool foreign)
    {
        const int Each = 32_000;
        var document = LayoutModel.Document(P(R("body")));
        var body = (Paragraph)document.Body.Blocks[0];
        foreach (var type in new[] { NoteType.Footnote, NoteType.Endnote })
        {
            var notes = NotesParts.Ensure(document, type);
            for (var id = 1; id <= Each; id++)
            {
                var reference = new Run();
                reference.Content.Add(type == NoteType.Footnote ? new FootnoteReference(id) : new EndnoteReference(id));
                body.Inlines.Add(reference);
                var run = new Run();
                run.Content.Add(new TextContent("an ab here"));
                var paragraph = new Paragraph();
                paragraph.Inlines.Add(run);
                var note = new Note(id, NoteKind.Normal, new Story(new OoxmlRoot(System.Xml.Linq.XName.Get("footnote", LayoutModel.W), [])));
                note.Content.Blocks.Add(paragraph);
                notes.Notes.Add(note);
            }
        }

        Run(foreign ? "notes, hits of another editor" : "notes", document, "ab", "cd", 2 * Each, foreign);
    }

    [Fact]
    public void AWordOfTheThesis()
    {
        using var file = DocxFile.Open(Path.Combine(TestData.Root, "testdata", "write-corpus", "thesis", "thesis.docx"));
        var editor = new TextEditor(file.Model, (_, _) => ProjectionHost.Plain, format: new LayoutEffectiveFormat(file.Model));
        var search = editor.Search(new SearchQuery("um"), SearchScope.BodyAndNotes);
        while (!search.IsDone)
        {
            search.Step(1000);
        }

        Run("thesis", file.Model, "um", "UM", search.Hits.Count(h => h.Replaceable));
    }
}
