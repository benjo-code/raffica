using System.Xml.Linq;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Xunit;
using static Raffica.Write.Tests.Editing.RevisionEditingTests;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// What accepting and rejecting revisions refuses to do (the guards that protect text, breaks and notes), the places it reaches (headers, footers, endnotes, block-level move markers) and its history through the layout oracle.
/// All text is made up.
/// </summary>
public sealed class RevisionGuardTests
{
    private static readonly XNamespace Wn = LayoutModel.W;

    private const string Section = "<w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/></w:sectPr>";

    private static string Block(string tag, int id, string? name = null) => Range(tag, id, name);

    private static string Change(string tag, string inner = "") => $"<w:{tag} w:id=\"90\" w:author=\"Ann\" w:date=\"2026-01-01T00:00:00Z\">{inner}</w:{tag}>";

    private static async Task SettleAsync(DocumentLayout layout, EditResult result, CancellationToken token)
    {
        foreach (var change in result.ChangesInApplyOrder())
        {
            layout.ApplyEdit(change, 2);
        }

        await layout.LayOutRestAsync(null, token);
    }

    // The operation, its undo and its redo on a document with a layout: after each one the layout equals a fresh one, and the undo gives the bytes back.
    private static async Task<(string Original, string Resolved)> CheckedAsync(WordDocument model, RevisionAction action, Func<WordDocument, RevisionSelector> selector, string label)
    {
        var token = TestContext.Current.CancellationToken;
        var options = new LayoutOptions();
        var layout = DocumentLayout.Create(model, PageTestKit.Fonts, options);
        await layout.LayOutRestAsync(null, token);
        var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p));
        var original = Dump(model);
        var result = Resolve(editor, action, selector(model));
        await SettleAsync(layout, result, token);
        LayoutOracle.AssertEqualToFull(layout, model, options, label + ": resolved");
        var resolved = Dump(model);
        Assert.NotEqual(original, resolved);

        var undone = editor.History.Undo();
        Assert.NotNull(undone);
        await SettleAsync(layout, undone, token);
        LayoutOracle.AssertEqualToFull(layout, model, options, label + ": undone");
        Assert.Equal(original, Dump(model));

        var redone = editor.History.Redo();
        Assert.NotNull(redone);
        await SettleAsync(layout, redone, token);
        LayoutOracle.AssertEqualToFull(layout, model, options, label + ": redone");
        Assert.Equal(resolved, Dump(model));
        return (original, resolved);
    }

    private static void AssertLeftAlone(WordDocument document, RevisionAction action, RevisionSelector selector, int left)
    {
        var editor = Editor(document);
        var dump = Dump(document);
        var steps = editor.History.UndoCount;
        Assert.Null(editor.ResolveRevisions(action, selector));
        Assert.Equal(new RevisionOutcome(0, left), editor.LastRevisionOutcome);
        Assert.Equal(dump, Dump(document));
        Assert.Equal(steps, editor.History.UndoCount);
    }

    public static TheoryData<string> BlockMarkerBodies() => new()
    {
        // The end of the range stands between blocks, right after the first paragraph (nothing is "before" a marker in front of it but that paragraph).
        "after-first",

        // Both ranges stand between blocks, the first one in front of the first paragraph.
        "before-first",
    };

    private static string MoveBody(string shape) => shape == "after-first"
        ? Para(Range("moveFromRangeStart", 1, "m") + Stamped("moveFrom", Run("moved "), 2)) + Block("moveFromRangeEnd", 1)
            + Para(Run("mid")) + Para(Range("moveToRangeStart", 3, "m") + Stamped("moveTo", Run("moved "), 4) + Range("moveToRangeEnd", 3)) + Para(Run("end"))
        : Block("moveFromRangeStart", 1, "m") + Para(Stamped("moveFrom", Run("moved "), 2)) + Block("moveFromRangeEnd", 1)
            + Para(Run("mid")) + Block("moveToRangeStart", 3, "m") + Para(Stamped("moveTo", Run("moved "), 4)) + Block("moveToRangeEnd", 3) + Para(Run("end"));

    [Theory]
    [MemberData(nameof(BlockMarkerBodies))]
    public async Task MoveRangeMarkersBetweenBlocksAreResolvedWithTheMove(string shape)
    {
        foreach (var action in new[] { RevisionAction.Accept, RevisionAction.Reject })
        {
            foreach (var single in new[] { false, true })
            {
                var document = LayoutModel.Document(MoveBody(shape));
                var markersBefore = document.Body.Blocks.OfType<UnknownBlock>().Count() + document.Body.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines).OfType<UnknownInline>().Count();
                Assert.True(markersBefore >= 2);
                RevisionSelector Selector(WordDocument d) => single
                    ? new RevisionSelector.One(Only(d, i => i.Kind == RevisionKind.MoveTo && i.Target == RevisionTarget.Content))
                    : new RevisionSelector.All();

                await CheckedAsync(document, action, Selector, $"{shape} {action} {(single ? "one" : "all")}");

                Assert.Empty(RevisionScanner.Scan(document).Items);
                Assert.DoesNotContain(document.Body.Blocks, b => b is UnknownBlock);
                Assert.DoesNotContain(Paragraphs(document).SelectMany(p => p.Inlines), i => i is UnknownInline or TrackedChange);
                Assert.Equal(action == RevisionAction.Accept ? ["mid", "moved ", "end"] : ["moved ", "mid", "end"], Paragraphs(document).Select(TextOf).Where(t => t.Length > 0).ToArray());
            }
        }
    }

    [Fact]
    public void ADeletedMarkOfAParagraphThatEndsASectionLeavesTheMarkAndTheBreak()
    {
        foreach (var tag in new[] { "del", "ins" })
        {
            var action = tag == "del" ? RevisionAction.Accept : RevisionAction.Reject;
            var body = "<w:p><w:pPr><w:rPr>" + Mark(tag) + "</w:rPr>" + Section + "</w:pPr>" + Run("one") + "</w:p>" + Para(Run("two"));
            var document = LayoutModel.Document(body);
            var carrier = Paragraphs(document)[0];
            Assert.NotNull(carrier.SectionBreak);
            AssertLeftAlone(document, action, new RevisionSelector.All(), 1);
            Assert.Equal(2, Paragraphs(document).Count);
            Assert.NotNull(Paragraphs(document)[0].SectionBreak);
            Assert.Single(RevisionScanner.Scan(document).Items);
        }
    }

    [Fact]
    public void AMarkWhoseParagraphHoldsAnotherRevisionOfItsPropertiesIsLeft()
    {
        var change = Change("pPrChange", "<w:pPr/>");
        var run = Change("rPrChange", "<w:rPr/>");
        var numbering = "<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/>" + Mark("ins", 91) + "</w:numPr>";
        var bodies = new[]
        {
            // pPrChange next to the deleted mark.
            Para(Run("a"), "<w:rPr>" + Mark("del") + "</w:rPr>" + change) + Para(Run("b")),

            // rPrChange in the rPr of the mark.
            Para(Run("a"), "<w:rPr>" + Mark("del") + run + "</w:rPr>") + Para(Run("b")),

            // A numbering revision of the paragraph.
            Para(Run("a"), numbering + "<w:rPr>" + Mark("del") + "</w:rPr>") + Para(Run("b")),
        };
        foreach (var body in bodies)
        {
            var document = LayoutModel.Document(body);
            var editor = Editor(document);
            var dump = Dump(document);
            editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.All());
            // The mark is never accepted over the other revision: two paragraphs stay, and the deleted mark with them.
            Assert.Equal(["a", "b"], Paragraphs(document).Select(TextOf));
            Assert.Contains(RevisionScanner.Scan(document).Items, i => i.Target == RevisionTarget.ParagraphMark && i.Change == TrackedChangeKind.Delete);
            Assert.True(editor.LastRevisionOutcome.Left >= 1);
            Assert.Equal(0, editor.LastRevisionOutcome.Changed);
            Assert.Equal(dump, Dump(document));
        }
    }

    [Fact]
    public void AnotherAuthorsMarkInTheSameParagraphStopsTheMergeOfAByAuthorCall()
    {
        var body = Para(Run("a"), "<w:rPr>" + Mark("del", 1, "Ann") + Mark("ins", 2, "Bob") + "</w:rPr>") + Para(Run("b"));
        var document = LayoutModel.Document(body);
        var editor = Editor(document);
        var dump = Dump(document);
        var items = RevisionScanner.Scan(document).Items;
        Assert.Contains(items, i => i.Author == "Bob");

        editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.ByAuthor("Ann"));

        Assert.Equal(["a", "b"], Paragraphs(document).Select(TextOf));
        Assert.Equal(dump, Dump(document));
    }

    [Fact]
    public void ContentThatALockForbidsEditingIsLeftAndAControlThatOnlyCannotBeDeletedIsNot()
    {
        string Body(string lockValue) => Para(Run("before")) + ChromeTestKit.Para(string.Empty).Replace("<w:p></w:p>", string.Empty)
            + $"<w:sdt><w:sdtPr><w:lock w:val=\"{lockValue}\"/></w:sdtPr><w:sdtContent>{Para(Run("in ") + Stamped("ins", Run("control"), 1))}</w:sdtContent></w:sdt>" + Para(Run("after"));

        AssertLeftAlone(LayoutModel.Document(Body("contentLocked")), RevisionAction.Accept, new RevisionSelector.All(), 1);
        AssertLeftAlone(LayoutModel.Document(Body("sdtContentLocked")), RevisionAction.Reject, new RevisionSelector.All(), 1);

        var open = LayoutModel.Document(Body("sdtLocked"));
        var editor = Editor(open);
        Assert.NotNull(editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.All()));
        Assert.Empty(RevisionScanner.Scan(open).Items);
    }

    [Fact]
    public async Task RevisionsInAHeaderAFooterAndAnEndnoteAreResolvedAndUndone()
    {
        const string Sections = "<w:sectPr><w:headerReference w:type=\"default\" r:id=\"rIdH\"/><w:footerReference w:type=\"default\" r:id=\"rIdF\"/><w:pgSz w:w=\"12240\" w:h=\"15840\"/></w:sectPr>";
        var header = ChromeTestKit.HeaderPart(Para(Run("head ") + Stamped("ins", Run("new"), 1)));
        var footer = ChromeTestKit.FooterPart(Para(Run("foot ") + Stamped("del", DelRun("old"), 2)));
        var endnote = $"<w:endnote w:id=\"1\"><w:p><w:r><w:endnoteRef/></w:r>{Run(" end ")}{Stamped("ins", Run("added"), 3)}</w:p></w:endnote>";
        WordDocument Build() => ChromeTestKit.Document(
            Para(Run("body") + ChromeTestKit.EndnoteRef(1)) + Sections,
            new Dictionary<string, string> { ["rIdH"] = header, ["rIdF"] = footer },
            endnotes: ChromeTestKit.EndnotesPart(endnote));

        foreach (var action in new[] { RevisionAction.Accept, RevisionAction.Reject })
        {
            var document = Build();
            var kinds = RevisionScanner.Scan(document).Items.Select(i => i.Story.Kind).OrderBy(k => k).ToList();
            Assert.Equal(3, kinds.Count);
            await CheckedAsync(document, action, _ => new RevisionSelector.All(), "chrome " + action);
            Assert.Empty(RevisionScanner.Scan(document).Items);
        }

        var accepted = Build();
        Resolve(Editor(accepted), RevisionAction.Accept, new RevisionSelector.All());
        Assert.Equal("head new", TextOf(accepted.HeadersFooters["rIdH"].Content.Blocks.OfType<Paragraph>().Single()));
        Assert.Equal("foot ", TextOf(accepted.HeadersFooters["rIdF"].Content.Blocks.OfType<Paragraph>().Single()));
    }

    [Fact]
    public async Task RemovingTextThatHoldsANoteIsProvedThroughTheLayoutOracle()
    {
        var body = Para(Run("a") + Stamped("del", DelRun("gone") + ChromeTestKit.FootnoteRef(1), 1) + Run("tail") + ChromeTestKit.FootnoteRef(2)) + Para(Run("z"));
        var notes = ChromeTestKit.FootnotesPart(ChromeTestKit.Footnote(1, "first note"), ChromeTestKit.Footnote(2, "second note"));
        var document = ChromeTestKit.Document(body, footnotes: notes);

        await CheckedAsync(document, RevisionAction.Accept, _ => new RevisionSelector.All(), "note removed");

        Assert.Null(document.Footnotes!.Find(1));
        Assert.NotNull(document.Footnotes.Find(2));
    }

    [Fact]
    public void ARevisionInANoteThatGoesWithItsReferenceIsNeitherChangedNorLeft()
    {
        var body = Para(Run("a") + Stamped("del", DelRun("gone") + ChromeTestKit.FootnoteRef(1), 1) + Run("tail"));
        var note = $"<w:footnote w:id=\"1\"><w:p><w:r><w:footnoteRef/></w:r>{Run(" n ")}{Stamped("ins", Run("inside"), 5)}</w:p></w:footnote>";
        var document = ChromeTestKit.Document(body, footnotes: ChromeTestKit.FootnotesPart(note));
        var editor = Editor(document);
        Assert.Equal(2, RevisionScanner.Scan(document).Items.Count);

        Resolve(editor, RevisionAction.Accept, new RevisionSelector.All());

        Assert.Equal(new RevisionOutcome(1, 0), editor.LastRevisionOutcome);
        Assert.Null(document.Footnotes!.Find(1));
    }

    [Fact]
    public void AnItemWhoseStateIsBackAfterAnUndoButWhoseElementIsGoneIsRefused()
    {
        var document = LayoutModel.Document(Para(Run("a") + Stamped("ins", Run("1"), 1) + Run("b")) + Para(Run("z")));
        var editor = Editor(document);
        var item = Only(document, i => i.Target == RevisionTarget.Content);
        Resolve(editor, RevisionAction.Accept, new RevisionSelector.One(item));
        Assert.NotNull(editor.History.Undo());
        var dump = Dump(document);
        var steps = editor.History.UndoCount;
        var redoable = editor.History.CanRedo;

        Assert.Throws<StalePositionException>(() => editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.One(item)));

        Assert.Equal(dump, Dump(document));
        Assert.Equal(steps, editor.History.UndoCount);
        Assert.Equal(redoable, editor.History.CanRedo);
    }

    [Fact]
    public void ACommentReferenceKeptFromADeletionDoesNotRepeatTheRevisionOfItsRunFormatting()
    {
        var reference = "<w:r><w:rPr><w:b/>" + Change("rPrChange", "<w:rPr/>") + "</w:rPr><w:commentReference w:id=\"7\"/></w:r>";
        var document = LayoutModel.Document(Para(Run("a") + Stamped("del", DelRun("gone") + reference, 1) + Run("tail")));

        Resolve(Editor(document), RevisionAction.Accept, new RevisionSelector.All());

        var stub = Paragraphs(document)[0].Inlines.OfType<Run>().Single(r => r.Content.Any(c => c is CommentReference));
        Assert.Null(stub.Properties.Get(Wn + "rPrChange"));
        Assert.NotNull(stub.Properties.Get(Wn + "b"));
    }
}
