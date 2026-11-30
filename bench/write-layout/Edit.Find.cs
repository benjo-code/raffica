using System.Diagnostics;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;

namespace WriteLayoutBench;

/// <summary>
/// The find part of <c>edit</c>: the cases of <see cref="FindCases.Names"/> through the editor and the layout, without a window: a search up to the first hit at or behind the middle of the body and its range
/// (<c>first-hit</c>), the range and the page of the first hit of a complete search with the layout complete (<c>next-far</c>), "Replace all" of a word with hundreds of hits with the layout through the second page
/// (<c>replace-all</c>) and a link made of a word in the middle (<c>link-insert</c>). Every change is undone outside the timing. The rows are for the record: the limits are judged on the app
/// (<c>--measure-find</c>). <see cref="FindCases"/> is a near copy of the app's <c>FindPlaces</c>, and the words are the app's: change them together.
/// </summary>
internal static partial class EditCommand
{
    private const int FindRuns = 8;

    // EditSession.BatchRestartThreshold of the app: above it a replace starts the layout over instead of applying its changes one by one.
    private const int FindRestartThreshold = 200;

    /// <summary>The rows of the find measurement, one per case.</summary>
    internal static List<EditRow> MeasureFind(string file, int count, TextWriter error)
    {
        var bytes = File.ReadAllBytes(file);
        using var docx = DocxFile.Open(bytes);
        var model = docx.Model;
        var fonts = FontCatalog.CreateShipped();
        var layout = LayOut(model, fonts, new PackageImages(bytes), LayoutMode.Pages);
        var format = new RefreshingFormat(model);
        var editor = new TextEditor(model, (story, paragraph) => layout.ProjectionHost(story, paragraph), format: format)
        {
            // The app's rules for an address belong to the app (Raffica.Core); the one of this measurement is a constant.
            AcceptsAddress = static _ => true,
        };
        var blocks = model.Body.Blocks;
        var rows = new List<EditRow>();

        string TextOf(Paragraph paragraph) => ParagraphProjection.Build(paragraph, layout.ProjectionHost(StoryRef.Body, paragraph)).Text;

        var half = blocks.Count / 2;
        var middle = Enumerable.Range(0, blocks.Count)
            .Where(i => blocks[i] is Paragraph { SectionBreak: null, Properties.StyleId: null or "Normal" } p && !FieldView.IsInTableOfContents(blocks, i) && !FieldView.AnyIn([p]) && TextOf(p).Length >= 200)
            .OrderBy(i => Math.Abs(i - half)).ThenBy(i => i).DefaultIfEmpty(-1).First();
        if (middle < 0)
        {
            error.WriteLine("error: the document has no long paragraph in the middle");
            return rows;
        }

        void Apply(EditResult? result)
        {
            if (result is null)
            {
                throw new InvalidOperationException("an operation of the find measurement was refused");
            }

            var through = Math.Min(Math.Max(0, layout.LaidOutPages - 1), 1);
            if (result.Style is not null)
            {
                format.Invalidate();
                layout.Restyle(through);
            }
            else if (result.Changes.Count > FindRestartThreshold)
            {
                layout.Restyle(through);
            }
            else
            {
                foreach (var change in result.ChangesInApplyOrder())
                {
                    layout.ApplyEdit(change, through);
                }
            }
        }

        SearchRun Searched()
        {
            var run = editor.Search(new SearchQuery(FindWord), SearchScope.BodyAndNotes);
            while (!run.IsDone)
            {
                run.Step(1);
            }

            return run;
        }

        // One case: the preparation, then the timed operation, then every change undone.
        void Add(string name, Action prepare, Action timed)
        {
            var millis = new double[count];
            var characters = blocks.OfType<Paragraph>().Sum(p => TextOf(p).Length);
            for (var i = 0; i < count; i++)
            {
                Complete(layout);
                prepare();
                Complete(layout);
                var start = Stopwatch.GetTimestamp();
                timed();
                millis[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                while (editor.History.UndoCount > 0)
                {
                    Apply(editor.History.Undo());
                    Complete(layout);
                }
            }

            if (blocks.OfType<Paragraph>().Sum(p => TextOf(p).Length) != characters)
            {
                throw new InvalidOperationException($"the case '{name}' did not leave the document as it found it");
            }

            rows.Add(new EditRow(name, "page", string.Empty, millis, 0, 0, null));
        }

        SearchRun? found = null;
        Add(
            FindCases.FirstHit,
            () => { },
            () =>
            {
                var run = editor.Search(new SearchQuery(FindWord), SearchScope.BodyAndNotes);
                run.Watched = (Paragraph)blocks[middle];
                while (!run.IsDone && !(run.HitsBeforeWatched is { } before && run.Hits.Count > before))
                {
                    run.Step(1);
                }

                _ = editor.RangeOf(run.Hits[Math.Min(run.HitsBeforeWatched ?? 0, run.Hits.Count - 1)]) ?? throw new InvalidOperationException("the first hit has no range");
            });
        Add(
            FindCases.NextFar,
            () => found = Searched(),
            () =>
            {
                var range = editor.RangeOf(found!.Hits[0]) ?? throw new InvalidOperationException("the first hit has no range");
                _ = layout.Caret(range.Start, 0);
            });
        Add(FindCases.ReplaceAll, () => found = Searched(), () => Apply(editor.ReplaceAll(found!.Hits, "measured").Result));
        Add(
            FindCases.LinkInsert,
            () => { },
            () =>
            {
                var paragraph = (Paragraph)blocks[middle];
                var text = TextOf(paragraph);
                var space = text.IndexOf(' ', StringComparison.Ordinal);
                var end = space > 0 ? space : Math.Min(8, text.Length);
                var selection = new TextRange(new TextPosition(StoryRef.Body, paragraph, 0), new TextPosition(StoryRef.Body, paragraph, end));
                Apply(editor.InsertLink(selection, text[..end], new LinkDestination("https://example.org/", null)));
            });
        return rows;
    }

    // The frequent word of the generated thesis that the app's run replaces (Measurement.FindWords).
    private const string FindWord = "laeruquon";
}

/// <summary>The cases of the find measurement (<c>FindPlaces.Names</c> of the Write app and <c>WriteRun.FindNames</c> of measure.cs, near copies: change the three together).</summary>
internal static class FindCases
{
    public const string FirstHit = "first-hit";
    public const string NextFar = "next-far";
    public const string ReplaceAll = "replace-all";
    public const string LinkInsert = "link-insert";

    /// <summary>The cases in the order of the rows.</summary>
    public static readonly string[] Names = [FirstHit, NextFar, ReplaceAll, LinkInsert];
}
