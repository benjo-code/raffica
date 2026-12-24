using System.Text;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using WriteCorpus;
using Xunit;
using static Raffica.Write.Tests.Support.RevisionDocuments;

namespace Raffica.Write.Tests.Layout;

/// <summary>
/// The gate of milestone 4.6a: over every corpus file that holds a tracked change and the generated documents below, every accept and reject step (one revision, all of them, those of one author, undo and redo) is brought into
/// the layout as the session does, with the markup off and on, and compared, exactly, with a full layout; the paragraph texts are compared with the independent <see cref="ReferenceRevisions"/>. A file with no revision
/// has nothing to resolve (every step is a refusal), so only the files with revisions are laid out.
/// </summary>
public sealed class RevisionOracleTests
{
    private const int StepsPerFile = 12;

    private static string Root => Path.Combine(TestData.Root, "testdata", "write-corpus");

    private static string Corpus(string id) => Path.Combine(Root, id, id + ".docx");

    /// <summary>The corpus files and the generated documents.</summary>
    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (var entry in CorpusManifest.Load(Root).Files)
        {
            data.Add(entry.Id);
        }

        data.Add("revisions-gen-tables");
        data.Add("revisions-gen-inline");
        data.Add("revisions-gen-stories");
        return data;
    }

    private static uint Fnv1a(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text)
        {
            hash = unchecked((hash ^ c) * 16777619u);
        }

        return hash;
    }

    private static Random RandomFor(string name) => new(unchecked((int)Fnv1a("revisions " + name)));

    private static DocxFile Open(string name, TempFolder folder)
    {
        if (!name.StartsWith("revisions-gen-", StringComparison.Ordinal))
        {
            return DocxFile.Open(Corpus(name));
        }

        var path = folder.File(name + ".docx");
        switch (name)
        {
            case "revisions-gen-tables":
                DocxBuilder.WithBody(path, RevisionDocuments.Tables());
                break;
            case "revisions-gen-stories":
                DocxBuilder.WithStories(path, RevisionDocuments.Stories());
                break;
            default:
                DocxBuilder.WithBody(path, RevisionDocuments.Inline());
                break;
        }

        return DocxFile.Open(path);
    }

    // ----------------------------------------------------------------------------------------------------------------------------

    private static async Task<(DocumentLayout Plain, DocumentLayout Markup)> LaidAsync(WordDocument model)
    {
        var plain = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        var markup = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions(Markup: true));
        await plain.LayOutRestAsync(null, CancellationToken.None);
        await markup.LayOutRestAsync(null, CancellationToken.None);
        Assert.True(plain.IsComplete && markup.IsComplete);
        return (plain, markup);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task RevisionStepsEqualAFullLayoutAndTheReferenceTexts(string name)
    {
        using var folder = new TempFolder();
        using var file = Open(name, folder);
        if (RevisionScanner.Scan(file.Model).Count == 0)
        {
            Assert.False(name.StartsWith("revisions-gen-", StringComparison.Ordinal) || name is "generated-revisions" or "poi-58067", name + " holds no revision");
            return;
        }

        var (plain, markup) = await LaidAsync(file.Model);
        var steps = new RevisionSteps(file.Model, plain, markup);
        var compared = await steps.RunAsync(RandomFor(name), StepsPerFile, name);

        Assert.True(compared > 0, $"{name}: no step changed anything");
        if (name.StartsWith("revisions-gen-", StringComparison.Ordinal) || name == "generated-revisions")
        {
            // A generated document has something for every kind: a pass that skipped one would prove less than it claims.
            foreach (var kind in Enum.GetValues<RevisionStepKind>())
            {
                Assert.True(steps.RanPerKind[(int)kind] > 0, $"{name}: the step kind {kind} never ran (refused {steps.RefusedPerKind[(int)kind]} times)");
            }
        }

        TestContext.Current.SendDiagnosticMessage($"{name}: {compared} steps compared, resolved {steps.Resolved}, left {steps.Left}, refused {steps.RefusedPerKind.Sum()}, restarts {steps.Restarts}");
    }

    [Fact]
    public async Task EveryRevisionStepKindRanOnTheCorpus()
    {
        var totals = new int[RevisionSteps.Kinds];
        var withRevisions = 0;
        using var folder = new TempFolder();
        foreach (var entry in CorpusManifest.Load(Root).Files)
        {
            using var file = Open(entry.Id, folder);
            if (RevisionScanner.Scan(file.Model).Count == 0)
            {
                continue;
            }

            withRevisions++;
            var (plain, markup) = await LaidAsync(file.Model);
            var steps = new RevisionSteps(file.Model, plain, markup);
            await steps.RunAsync(RandomFor("kinds " + entry.Id), StepsPerFile, entry.Id);
            for (var k = 0; k < totals.Length; k++)
            {
                totals[k] += steps.RanPerKind[k];
            }
        }

        Assert.True(withRevisions >= 3, $"only {withRevisions} corpus files hold a revision");
        foreach (var kind in Enum.GetValues<RevisionStepKind>())
        {
            Assert.True(totals[(int)kind] > 0, $"the step kind {kind} never ran a step that changed something in the corpus (ran per kind: {string.Join(", ", Enum.GetValues<RevisionStepKind>().Select(k => k + " " + totals[(int)k]))})");
        }

        TestContext.Current.SendDiagnosticMessage("steps per kind on the corpus: " + string.Join(", ", Enum.GetValues<RevisionStepKind>().Select(k => k + " " + totals[(int)k])) + $"; {withRevisions} files with revisions");
    }

    [Theory]
    [InlineData("revisions-gen-tables")]
    [InlineData("revisions-gen-inline")]
    [InlineData("revisions-gen-stories")]
    [InlineData("generated-revisions")]
    public async Task UndoAllThenRedoAllReturnsToTheSameTexts(string name)
    {
        using var folder = new TempFolder();
        using var file = Open(name, folder);
        var model = file.Model;
        var (plain, markup) = await LaidAsync(model);
        var steps = new RevisionSteps(model, plain, markup);
        var start = Fingerprint(model);
        var startRevision = model.Edits.Revision;
        var random = RandomFor("undo " + name);
        await steps.RunAsync(random, StepsPerFile / 2, name);
        while (steps.Editor.History.CanRedo)
        {
            Assert.True(await steps.RunKindAsync(RevisionStepKind.Redo, random, name + " settle"));
        }

        var final = Fingerprint(model);
        var finalRevision = model.Edits.Revision;
        var undoable = steps.Editor.History.UndoCount;
        var undone = 0;
        while (steps.Editor.History.CanUndo)
        {
            Assert.True(await steps.RunKindAsync(RevisionStepKind.Undo, random, $"{name} undo all {undone}"), $"{name}: undo {undone} changed nothing");
            undone++;
        }

        Assert.Equal(undoable, undone);
        Assert.Equal(start, Fingerprint(model));
        Assert.Equal(startRevision, model.Edits.Revision);
        var redone = 0;
        while (steps.Editor.History.CanRedo)
        {
            Assert.True(await steps.RunKindAsync(RevisionStepKind.Redo, random, $"{name} redo all {redone}"), $"{name}: redo {redone} changed nothing");
            redone++;
        }

        Assert.Equal(undoable, redone);
        Assert.Equal(final, Fingerprint(model));
        Assert.Equal(finalRevision, model.Edits.Revision);
    }

    private static string Fingerprint(WordDocument model) =>
        string.Join("\n", ReferenceRevisions.ResolvedStories(model, RevisionAction.Accept)) + "\n--\n" + string.Join("\n", ReferenceRevisions.ResolvedStories(model, RevisionAction.Reject)) + "\n--\n"
        + ModelSnapshot.Of(model).ToString(System.Xml.Linq.SaveOptions.DisableFormatting);

    // Word resolves a move half that has no partner on its own (probed on 2026-12-03, Docs/write-word-check.md): a moveFrom goes when accepted and stays when rejected, a moveTo the other way round.
    [Theory]
    [InlineData("named", true)]
    [InlineData("nameless", false)]
    public void AMoveHalfWithNoPartnerIsResolvedOnItsOwnAsWordDoes(string kind, bool named)
    {
        string Start(string tag, int id) => named ? $"<w:{tag}RangeStart w:id=\"{id}\" w:name=\"lonely{id}\"/>" : string.Empty;
        string End(string tag, int id) => named ? $"<w:{tag}RangeEnd w:id=\"{id}\"/>" : string.Empty;
        var body = P(Run("x ") + Start("moveFrom", 40) + $"<w:moveFrom w:id=\"41\" w:author=\"Ann\" w:date=\"{Date}\">{Run("away")}</w:moveFrom>" + End("moveFrom", 40) + Run(" y"))
            + P(Run("z ") + Start("moveTo", 42) + $"<w:moveTo w:id=\"43\" w:author=\"Ann\" w:date=\"{Date}\">{Run("here")}</w:moveTo>" + End("moveTo", 42) + Run(" w"));
        foreach (var (action, expected) in new[] { (RevisionAction.Accept, new[] { "x  y", "z here w" }), (RevisionAction.Reject, new[] { "x away y", "z  w" }) })
        {
            using var folder = new TempFolder();
            var path = folder.File(kind + ".docx");
            DocxBuilder.WithBody(path, body);
            using var file = DocxFile.Open(path);
            Assert.Equal(expected, ReferenceRevisions.Resolved(file.Model, action));
            var editor = new TextEditor(file.Model, (_, _) => ProjectionHost.Plain);

            var result = editor.ResolveRevisions(action, new RevisionSelector.All());

            Assert.NotNull(result);
            Assert.Equal(2, editor.LastRevisionOutcome.Changed);
            Assert.Equal(0, editor.LastRevisionOutcome.Left);
            Assert.Equal(expected, file.Model.Body.Blocks.OfType<Paragraph>().Select(p => TestEdit.TextOf(p)));
            Assert.Equal(0, RevisionScanner.Scan(file.Model).Count);
        }
    }
    // The expected lines are worked out by hand from the XML of RevisionDocuments.Stories: a note shows only when a reference that is shown names it (the note of a deleted reference is gone once that is accepted,
    // the note of an inserted one once that is rejected), a header or footer is always read, and a deleted (accepted) or inserted (rejected) paragraph mark joins its paragraph to the next of its own story.
    [Fact]
    public void TheReferenceReadsTheStoriesOfTheGeneratedDocumentAsWordWould()
    {
        using var folder = new TempFolder();
        using var file = Open("revisions-gen-stories", folder);
        Assert.Equal(
            [
                "body: Body text with a footnote and an endnote.",
                "body: A deleted reference  and  ends here.",
                "body: An inserted reference to a footnote and to an endnote ends here.",
                "body: Last body paragraph.",
                "footnote 1:  Footnote one with an insertion",
                "footnote 3:  note of inserted text",
                "footnote 3: second paragraph of note three",
                "endnote 1:  inserted in endnote one",
                "endnote 3:  endnote of inserted text",
                "footer rIdFtr: Footer: inserted in the footer",
                "footer rIdFtr: footer tail added",
                "header rIdHdr: Header: inserted in the header ",
                "header rIdHdr: header joined header second",
                "header rIdHdr: an inserted header line",
                "header rIdHdr: header tail",
            ],
            ReferenceRevisions.ResolvedStories(file.Model, RevisionAction.Accept));
        Assert.Equal(
            [
                "body: Body text with a footnote and an endnote.",
                "body: A deleted reference to a footnote and to an endnote ends here.",
                "body: An inserted reference  and  ends here.",
                "body: Last body paragraph.",
                "footnote 1:  Footnote one  and a deletion",
                "footnote 2:  Note of deleted text gone ",
                "footnote 2: second paragraph of note two",
                "endnote 1:  deleted in endnote one",
                "endnote 2:  Endnote two gone",
                "endnote 2: second paragraph of endnote two",
                "footer rIdFtr: Footer: deleted in the footer ",
                "footer rIdFtr: a deleted footer line",
                "footer rIdFtr: footer tail",
                "header rIdHdr: Header: deleted in the header",
                "header rIdHdr: header joined gone ",
                "header rIdHdr: header second",
                "header rIdHdr: header tail",
            ],
            ReferenceRevisions.ResolvedStories(file.Model, RevisionAction.Reject));
        // Counted by hand: 4 in the body, 6 in the header, 5 in the footer, 6 in the footnotes and 5 in the endnotes (every wrapper and every paragraph mark once).
        Assert.Equal(26, ReferenceRevisions.Remaining(file.Model, _ => true));
    }

    [Fact]
    public void TheReferenceReadsTheGeneratedDocumentsAsWordWould()
    {
        using var folder = new TempFolder();
        using var tables = Open("revisions-gen-tables", folder);
        var accept = ReferenceRevisions.Resolved(tables.Model, RevisionAction.Accept);
        var reject = ReferenceRevisions.Resolved(tables.Model, RevisionAction.Reject);
        // The first table has only deleted rows: it is gone when accepted and its place holds nothing (a paragraph stands each side). The nested table that is gone between two others leaves an empty paragraph.
        Assert.DoesNotContain("first table row", accept);
        Assert.Contains("first table row", reject);
        Assert.Contains("A deleted paragraph before a table. ", reject);
        Assert.Contains(string.Empty, accept);

        using var inline = Open("revisions-gen-inline", folder);
        var acceptInline = ReferenceRevisions.Resolved(inline.Model, RevisionAction.Accept);
        Assert.Equal("Opening line.", acceptInline[0]);
        // The deleted mark joins "one inserted" with the whole-deleted paragraph (empty text), which joins "two joined new part" (its own deleted mark) and then "the last of the chain.".
        Assert.Equal("one insertedtwo joined new partthe last of the chain.", acceptInline[1]);
        var rejectInline = ReferenceRevisions.Resolved(inline.Model, RevisionAction.Reject);
        Assert.Equal("one deleted ", rejectInline[1]);
        Assert.Equal("a whole deleted paragraph ", rejectInline[2]);
    }
}
