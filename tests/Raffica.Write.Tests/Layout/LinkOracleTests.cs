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
/// The oracle of the link operations (milestone 4.5c) on every corpus file in both views: seeded inserts (to an address and to a heading), edits, removals, typing at the links, undo and redo, each made by the real
/// <see cref="TextEditor"/>, brought into the layout as the session does and compared with a full layout, exactly. At the end the file is saved and read again, and gives the same text.
/// </summary>
public sealed class LinkOracleTests
{
    private const int Steps = 14;
    private const int ThesisSteps = 4;

    private enum Kind
    {
        Insert,
        InsertHeading,
        Edit,
        Type,
        Remove,
        Undo,
        Redo,
    }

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
    public async Task LinkOperationsStayEqualToAFullLayoutAndSurviveASave(string id, LayoutMode mode)
    {
        var token = TestContext.Current.CancellationToken;
        using var file = DocxFile.Open(Path.Combine(Root, id, id + ".docx"));
        var model = file.Model;
        var options = new LayoutOptions(mode);
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, options);
        await layout.LayOutRestAsync(null, token);
        var format = new FormattingSteps.RefreshableFormat(model);
        var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p), format: format) { AcceptsAddress = a => a.StartsWith("https://", StringComparison.Ordinal) };
        uint hash = 2166136261;
        foreach (var c in id)
        {
            hash = (hash ^ c) * 16777619;
        }

        var seed = (int)(hash & 0x7fffffff) + (int)mode;
        var random = new Random(seed);
        var ran = new HashSet<Kind>();
        var kinds = Enum.GetValues<Kind>();
        var steps = id == "thesis" ? ThesisSteps : Steps;

        int Len(Paragraph paragraph) => ParagraphProjection.Build(paragraph, layout.ProjectionHost(StoryRef.Body, paragraph)).Text.Length;
        TextPosition At(Paragraph paragraph, int offset) => new(StoryRef.Body, paragraph, offset);
        string TextOf(LinkInfo link) => ParagraphProjection.Build(link.Paragraph, layout.ProjectionHost(StoryRef.Body, link.Paragraph)).Text[link.Start..link.End];

        EditResult? Insert(List<Paragraph> paragraphs, bool toHeading)
        {
            var headings = toHeading ? editor.LinkPlaces(new FakeFieldHost(model)).Where(p => p.Kind == LinkPlaceKind.Heading).ToList() : [];
            if (toHeading && headings.Count == 0)
            {
                return null;
            }

            for (var attempt = 0; attempt < 24; attempt++)
            {
                var paragraph = paragraphs[random.Next(paragraphs.Count)];
                var length = Len(paragraph);
                var start = random.Next(length + 1);
                var end = random.Next(3) == 0 ? start : Math.Min(length, start + 1 + random.Next(40));
                var range = new TextRange(At(paragraph, start), At(paragraph, end));
                if (editor.RefusalForLink(range) is not null)
                {
                    continue;
                }

                var to = toHeading ? new LinkDestination(null, headings[random.Next(headings.Count)]) : new LinkDestination("https://example.org/" + attempt, null);
                var text = start < end && random.Next(2) == 0 ? ParagraphProjection.Build(paragraph, layout.ProjectionHost(StoryRef.Body, paragraph)).Text[start..end] : "a link that was made here";

                // Content that takes no other text is wrapped as it is, so that the step is made.
                if (editor.LinkTextIsFixed(range))
                {
                    text = editor.LinkSiteText(range)!;
                }

                return editor.InsertLink(range, text, to);
            }

            return null;
        }

        for (var step = 0; step < kinds.Length + steps; step++)
        {
            var kind = step < kinds.Length ? kinds[step] : kinds[random.Next(kinds.Length)];
            var paragraphs = model.Body.Blocks.OfType<Paragraph>().ToList();
            if (paragraphs.Count == 0)
            {
                break;
            }

            var linked = new List<TextPosition>();
            if (kind is Kind.Edit or Kind.Remove or Kind.Type)
            {
                foreach (var paragraph in paragraphs.Where(p => p.Inlines.OfType<Hyperlink>().Any()))
                {
                    if (Enumerable.Range(0, Len(paragraph) + 1).Select(o => At(paragraph, o)).FirstOrDefault(p => editor.LinkAt(p) is not null) is { Paragraph: not null } at)
                    {
                        linked.Add(at);
                    }
                }
            }

            var place = linked.Count > 0 ? linked[random.Next(linked.Count)] : (TextPosition?)null;
            EditResult? result = kind switch
            {
                Kind.Insert => Insert(paragraphs, toHeading: false),
                Kind.InsertHeading => Insert(paragraphs, toHeading: true),
                Kind.Edit when place is { } at => editor.EditLink(at, editor.ExistingLinkTextIsFixed(at) ? TextOf(editor.LinkAt(at)!) : "the changed words of the link " + step, new LinkDestination("https://example.org/changed", null)),
                Kind.Remove when place is { } at => editor.RemoveLink(at),
                Kind.Type when place is { } at && editor.LinkAt(at) is { } info => editor.InsertText(new TextRange(At(at.Paragraph, info.End), At(at.Paragraph, info.End)), "typed behind "),
                Kind.Undo => editor.History.Undo(),
                Kind.Redo => editor.History.Redo(),
                _ => null,
            };
            if (result is null || (result.Changes.Count == 0 && result.Style is null))
            {
                continue;
            }

            if (result.Style is not null)
            {
                format.Invalidate();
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
            LayoutOracle.AssertEqualToFull(layout, model, options, $"{id} {mode} seed {seed} step {step} {kind}");
            ran.Add(kind);
        }

        Assert.Superset(new HashSet<Kind> { Kind.Insert, Kind.Edit, Kind.Remove, Kind.Type, Kind.Undo, Kind.Redo }, ran);
        TestContext.Current.SendDiagnosticMessage($"{id} {mode}: link kinds {string.Join(",", ran)}");
        using var folder = new TempFolder();
        var path = folder.File("links.docx");
        await file.SaveAsync(path, token);
        using var reopened = DocxFile.Open(path);
        Assert.Equal(
            string.Join("\n", TestEdit.Paragraphs(model).Select(p => TestEdit.TextOf(p.Paragraph))),
            string.Join("\n", TestEdit.Paragraphs(reopened.Model).Select(p => TestEdit.TextOf(p.Paragraph))));
    }
}
