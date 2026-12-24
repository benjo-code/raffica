using System.Xml.Linq;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using WriteCorpus;
using Xunit;

namespace Raffica.Write.Tests.Layout;

/// <summary>
/// The oracle of "replace all" (milestone 4.5c) on every corpus file in both views: replacements of a few paragraphs and of many, in the body, tables, content controls and notes, each with its undo and redo, brought into the
/// layout in both ways the session does it (change by change, and starting the layout over) and compared with a full layout, exactly. At the end the file is saved and read again, and gives the same model.
/// </summary>
public sealed class ReplaceOracleTests
{
    private const int Few = 4;

    // More changed paragraphs than the session brings in one by one.
    private const int Many = 150;

    private static string Root => Path.Combine(TestData.Root, "testdata", "write-corpus");

    public static TheoryData<string, LayoutMode> Cases()
    {
        var data = new TheoryData<string, LayoutMode>();
        foreach (var entry in CorpusManifest.Load(Root).Files)
        {
            data.Add(entry.Id, LayoutMode.Pages);
            data.Add(entry.Id, LayoutMode.Flow);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReplaceAllEqualsAFullLayoutAndUndoAndRedoDo(string id, LayoutMode mode)
    {
        var token = TestContext.Current.CancellationToken;
        using var file = DocxFile.Open(Path.Combine(Root, id, id + ".docx"));
        var model = file.Model;
        var options = new LayoutOptions(mode);
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, options);
        await layout.LayOutRestAsync(null, token);
        var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p), format: new FormattingSteps.RefreshableFormat(model));
        var original = Dump(model);

        // The letter or digit the file has most of in its body.
        var query = string.Concat(TestEdit.Paragraphs(model).Select(p => TestEdit.TextOf(p.Paragraph))).Where(char.IsLetterOrDigit).GroupBy(char.ToLowerInvariant).OrderByDescending(g => g.Count()).Select(g => g.Key.ToString()).FirstOrDefault() ?? "e";
        var all = Hits(editor, query);
        if (!all.Any(h => h.Replaceable))
        {
            // A file without text of its own (empty, a field, text boxes): there is nothing a replace may change.
            Assert.Null(editor.ReplaceAll(all, "x").Result);
            Assert.Equal(original, Dump(model));
            return;
        }

        var paragraphs = all.Where(h => h.Replaceable).Select(h => h.Paragraph).Distinct(ReferenceEqualityComparer.Instance).Cast<Paragraph>().ToList();

        // Every round takes its hits spread over the whole document, so the changes lie far apart, and ends where it began.
        foreach (var (count, by, startOver) in new (int, string, bool)[]
        {
            (Few, "a replacement that is much longer than what it replaces, so that lines and pages move", false),
            (Few, string.Empty, true),
            (Many, string.Empty, false),
            (Many, "two\twords of text", false),
            (int.MaxValue, "xyzzy ", true),
        })
        {
            var step = Math.Max(1, paragraphs.Count / Math.Min(count, paragraphs.Count));
            var chosen = new HashSet<Paragraph>(paragraphs.Where((_, i) => i % step == 0).Take(count), ReferenceEqualityComparer.Instance);
            var hits = Hits(editor, query).Where(h => chosen.Contains(h.Paragraph)).ToList();
            if (!hits.Any(h => h.Replaceable))
            {
                continue;
            }

            var label = $"{id} {mode} {Math.Min(count, paragraphs.Count)} paragraphs {(startOver ? "restart" : "change by change")}";
            var before = Dump(model);

            var result = editor.ReplaceAll(hits, by);

            Assert.Equal(hits.Count(h => h.Replaceable), result.Replaced);
            await Check(result.Result, startOver, label + " replace");
            var after = Dump(model);
            Assert.NotEqual(before, after);
            await Check(editor.History.Undo(), startOver, label + " undo");
            Assert.Equal(before, Dump(model));
            await Check(editor.History.Redo(), startOver, label + " redo");
            Assert.Equal(after, Dump(model));
            await Check(editor.History.Undo(), startOver, label + " undo again");

            // The undo put other objects in: the next round searches again.
        }

        Assert.Equal(original, Dump(model));
        Assert.NotNull(editor.ReplaceAll(Hits(editor, query), "saved").Result);
        using var folder = new TempFolder();
        var path = folder.File("replaced.docx");
        await file.SaveAsync(path, token);
        using var reopened = DocxFile.Open(path);
        Assert.True(XNode.DeepEquals(ModelSnapshot.Of(model), ModelSnapshot.Of(reopened.Model)), "the file read again gives another model");

        async Task Check(EditResult? result, bool startOver, string label)
        {
            Assert.NotNull(result);
            Assert.True(result.Batch, label);
            if (startOver)
            {
                layout.Restyle(2);
            }
            else
            {
                foreach (var change in result.ChangesInApplyOrder())
                {
                    layout.ApplyEdit(change, 2);
                }
            }

            await layout.LayOutRestAsync(null, token);
            LayoutOracle.AssertEqualToFull(layout, model, options, label);
        }
    }

    private static string Dump(WordDocument model) => ModelSnapshot.Of(model).ToString(SaveOptions.DisableFormatting);

    private static List<SearchHit> Hits(TextEditor editor, string query)
    {
        var run = editor.Search(new SearchQuery(query), SearchScope.BodyAndNotes);
        while (!run.IsDone)
        {
            run.Step(500);
        }

        return [.. run.Hits];
    }
}
