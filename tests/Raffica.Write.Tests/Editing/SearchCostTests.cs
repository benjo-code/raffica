using System.Diagnostics;
using System.Globalization;
using System.Xml.Linq;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Xunit;
using static Raffica.Write.Tests.Support.TocDocument;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// The cost of a search does not grow with the square of what a file repeats: paragraphs, hits, containers, fields or notes. Each bound is far above the time the linear work takes and far below that of a quadratic
/// walk. The class runs alone (<see cref="WallClockGroup"/>).
/// </summary>
[Collection(WallClockGroup.Name)]
public sealed class SearchCostTests
{
    private const int Many = 40_000;
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(5);

    private static TextEditor EditorOf(WordDocument document) => new(document, (_, _) => ProjectionHost.Plain, format: new LayoutEffectiveFormat(document));

    private static SearchRun Whole(TextEditor editor, string text, bool wholeWord = false)
    {
        var run = editor.Search(new SearchQuery(text, WholeWord: wholeWord), SearchScope.BodyAndNotes);
        run.Step(int.MaxValue);
        Assert.True(run.IsDone);
        return run;
    }

    private static T Timed<T>(string label, Func<T> work)
    {
        var watch = Stopwatch.StartNew();
        var result = work();
        watch.Stop();
        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{label}: {watch.Elapsed.TotalMilliseconds:0.0} ms"));
        Assert.True(watch.Elapsed < Bound, string.Create(CultureInfo.InvariantCulture, $"{label}: {watch.Elapsed.TotalSeconds:0.0} s"));
        return result;
    }

    private static void SearchAndPlace(string label, WordDocument document, int hits, string text = "a", bool wholeWord = false)
    {
        var editor = EditorOf(document);
        var run = Timed(label + ", search", () => Whole(editor, text, wholeWord));
        Assert.Equal(hits, run.Hits.Count);
        var ranges = Timed(label + ", ranges", () => editor.RangesOf(run.Hits));
        Assert.All(ranges, r => Assert.NotNull(r));
    }

    [Fact]
    public void AParagraphWithManyLinksAndFields()
    {
        var paragraph = new Paragraph();
        for (var i = 0; i < Many; i++)
        {
            switch (i % 4)
            {
                case 0:
                    var link = new Hyperlink { Anchor = "x" };
                    link.Inlines.Add(Text("a "));
                    paragraph.Inlines.Add(link);
                    break;
                case 1:
                    var field = new SimpleField(" DATE ");
                    field.Inlines.Add(Text("a "));
                    paragraph.Inlines.Add(field);
                    break;
                case 2:
                    paragraph.Inlines.Add(Mark(FieldCharKind.Begin));
                    paragraph.Inlines.Add(Code(" DATE "));
                    paragraph.Inlines.Add(Mark(FieldCharKind.Separate));
                    paragraph.Inlines.Add(Text("a "));
                    paragraph.Inlines.Add(Mark(FieldCharKind.End));
                    break;
                default:
                    paragraph.Inlines.Add(Text("a "));
                    break;
            }
        }

        SearchAndPlace("links and fields in one paragraph", Document(paragraph), Many);
    }

    [Fact]
    public void AParagraphWithManyFieldsThatShowValues()
    {
        var paragraph = new Paragraph();
        for (var i = 0; i < Many / 2; i++)
        {
            paragraph.Inlines.Add(Mark(FieldCharKind.Begin));
            paragraph.Inlines.Add(Code(" PAGE "));
            paragraph.Inlines.Add(Mark(FieldCharKind.Separate));
            paragraph.Inlines.Add(Text("1"));
            paragraph.Inlines.Add(Text("a"));
            paragraph.Inlines.Add(Mark(FieldCharKind.End));
        }

        var document = Document(paragraph);
        var editor = new TextEditor(document, (_, _) => new Values(), format: new LayoutEffectiveFormat(document));
        var run = Timed("shown values, search", () => Whole(editor, "a"));
        var ranges = Timed("shown values, ranges", () => editor.RangesOf(run.Hits));

        Assert.Equal(Many / 2, ranges.Count(r => r is not null));
    }

    [Fact]
    public void OneHugeRunOfOneLetter()
    {
        var text = new string('a', 400_000);
        SearchAndPlace("one huge word", Document(Plain(text)), 0, new string('a', 2_000) + "b");
        SearchAndPlace("one huge word, whole words", Document(Plain(text)), 0, new string('a', 2_000), wholeWord: true);
        SearchAndPlace("one huge paragraph of hits", Document(Plain(text)), 200_000, "aa");
    }

    [Fact]
    public void ManyParagraphsInContentControlsAndTables()
    {
        var blocks = new List<Block>();
        for (var i = 0; i < Many / 2; i++)
        {
            blocks.Add(Plain("a"));
            var control = new ContentControlBlock();
            control.Content.Add(Plain("a"));
            blocks.Add(control);
        }

        var cell = new TableCell();
        for (var i = 0; i < Many / 4; i++)
        {
            cell.Blocks.Add(Plain("a"));
        }

        var row = new TableRow();
        row.Items.Add(cell);
        var table = new Table();
        table.Rows.Add(row);
        blocks.Add(table);

        SearchAndPlace("paragraphs in controls and cells", Document([.. blocks]), Many + (Many / 4));
    }

    [Fact]
    public void ManyFieldsOverParagraphsAndManyNotes()
    {
        var body = new System.Text.StringBuilder();
        var notes = new System.Text.StringBuilder($"<w:footnotes xmlns:w=\"{LayoutModel.W}\">");
        for (var i = 1; i <= Many / 4; i++)
        {
            body.Append("<w:p><w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>a</w:t></w:r></w:p>")
                .Append("<w:p><w:r><w:fldChar w:fldCharType=\"end\"/></w:r>").Append(ChromeTestKit.FootnoteRef(i)).Append("</w:p>");
            notes.Append(CultureInfo.InvariantCulture, $"<w:footnote w:id=\"{i}\"><w:p><w:r><w:t>a</w:t></w:r></w:p></w:footnote>");
        }

        var document = ChromeTestKit.Document(body.ToString(), footnotes: notes.Append("</w:footnotes>").ToString());

        SearchAndPlace("fields and notes", document, Many / 2);
    }

    [Fact]
    public void ManyHitsWhoseStateIsOld()
    {
        var document = Document([.. Enumerable.Range(0, Many).Select(_ => (Block)Plain("a"))]);
        var editor = EditorOf(document);
        var run = Whole(editor, "a");
        document.Edits.Raise();

        var ranges = Timed("old hits, ranges", () => editor.RangesOf(run.Hits));

        Assert.All(ranges, r => Assert.NotNull(r));
    }

    [Fact]
    public void TheThesisIsSearchedInSmallSteps()
    {
        var path = Path.Combine(TestData.Root, "testdata", "write-corpus", "thesis", "thesis.docx");

        // Warm the code, then measure on a fresh document.
        using (var warm = DocxFile.Open(path))
        {
            Whole(EditorOf(warm.Model), "um");
        }

        using var file = DocxFile.Open(path);
        var editor = EditorOf(file.Model);
        var first = Timed("thesis, whole search, first query", () => Whole(editor, "um"));
        Timed("thesis, whole search, second query on the same state", () => Whole(editor, "and"));
        Timed("thesis, ranges of all hits", () => editor.RangesOf(first.Hits));

        file.Model.Edits.Raise();
        var run = editor.Search(new SearchQuery("um"), SearchScope.BodyAndNotes);
        var times = new List<double>();
        while (!run.IsDone)
        {
            var watch = Stopwatch.StartNew();
            run.Step(20);
            times.Add(watch.Elapsed.TotalMilliseconds);
        }

        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"thesis, {first.Hits.Count} hits, {times.Count} steps of 20: first {times[0]:0.00} ms, slowest {times.Max():0.00} ms, median {times.Order().ElementAt(times.Count / 2):0.00} ms"));
        Assert.True(times.Max() < 500, string.Create(CultureInfo.InvariantCulture, $"slowest step {times.Max():0} ms"));
    }

    private sealed class Values : IProjectionHost
    {
        public string? FieldValue(string instruction) => "v";

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => false;
    }
}
