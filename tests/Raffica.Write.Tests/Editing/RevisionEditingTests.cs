using System.Xml.Linq;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;
using static Raffica.Write.Tests.Layout.ChromeTestKit;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// Accepting and rejecting the text revisions (milestone 4.6a): insertions, deletions, move pairs and paragraph marks, in every story the scan lists as supported. Word's behaviour is in
/// <c>Docs/write-word-check.md</c>, "Tracked changes (milestone 4.6a)"; the fixtures are <c>TestData/Word46a</c>.
/// </summary>
public sealed class RevisionEditingTests
{
    private const string Date = "2026-01-01T00:00:00Z";

    private static readonly XNamespace Wn = LayoutModel.W;

    internal static string Stamped(string tag, string inner = "", int id = 1, string author = "Ann") => $"<w:{tag} w:id=\"{id}\" w:author=\"{author}\" w:date=\"{Date}\">{inner}</w:{tag}>";

    internal static string Mark(string tag, int id = 1, string author = "Ann") => $"<w:{tag} w:id=\"{id}\" w:author=\"{author}\" w:date=\"{Date}\"/>";

    internal static string Run(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    internal static string DelRun(string text) => $"<w:r><w:delText xml:space=\"preserve\">{text}</w:delText></w:r>";

    internal static string Range(string tag, int id, string? name = null) =>
        $"<w:{tag} w:id=\"{id}\" w:author=\"Ann\" w:date=\"{Date}\"" + (name is null ? string.Empty : $" w:name=\"{name}\"") + "/>";

    internal static string Para(string inner, string pPr = "") => "<w:p>" + (pPr.Length == 0 ? string.Empty : "<w:pPr>" + pPr + "</w:pPr>") + inner + "</w:p>";

    internal static string MarkedPara(string tag, string inner, string pPr = "", int id = 1, string author = "Ann") =>
        Para(inner, pPr + "<w:rPr>" + Mark(tag, id, author) + "</w:rPr>");

    internal static TextEditor Editor(WordDocument document) => new(document, (_, _) => ProjectionHost.Plain);

    internal static string Dump(WordDocument document) => ModelSnapshot.Of(document).ToString(SaveOptions.DisableFormatting);

    internal static string TextOf(Paragraph paragraph) => ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text;

    internal static List<Paragraph> Paragraphs(WordDocument document) => [.. document.Body.Blocks.OfType<Paragraph>()];

    internal static EditResult Resolve(TextEditor editor, RevisionAction action, RevisionSelector selector)
    {
        var result = editor.ResolveRevisions(action, selector);
        Assert.NotNull(result);
        return result;
    }

    internal static RevisionItem Only(WordDocument document, Func<RevisionItem, bool> where) => Assert.Single(RevisionScanner.Scan(document).Items, i => where(i));

    private static string FixtureBody(string name, string step = "tracked")
    {
        var path = Path.Combine(Raffica.TestSupport.TestData.Root, "tests", "Raffica.Write.Tests", "TestData", "Word46a", name + ".xml");
        var element = XDocument.Load(path).Descendants("step").First(s => (string?)s.Attribute("name") == step);
        return string.Concat(element.Element(Wn + "body")!.Nodes().Select(n => n.ToString()));
    }

    [Fact]
    public void AcceptingAnInsertionUnwrapsItAndRejectingRemovesIt()
    {
        string Body() => Para(Run("keep ") + Stamped("ins", Run("new "), 1) + Run("end")) + Para(Run("last"));
        var accepted = LayoutModel.Document(Body());
        var editor = Editor(accepted);
        var result = Resolve(editor, RevisionAction.Accept, new RevisionSelector.All());

        Assert.True(result.Batch);
        Assert.Empty(RevisionScanner.Scan(accepted).Items);
        Assert.Equal("keep new end", TextOf(Paragraphs(accepted)[0]));
        Assert.DoesNotContain(Paragraphs(accepted)[0].Inlines, i => i is TrackedChange);
        Assert.Equal(new RevisionOutcome(1, 0), editor.LastRevisionOutcome);

        var rejected = LayoutModel.Document(Body());
        var other = Editor(rejected);
        Resolve(other, RevisionAction.Reject, new RevisionSelector.All());

        Assert.Empty(RevisionScanner.Scan(rejected).Items);
        Assert.Equal("keep end", TextOf(Paragraphs(rejected)[0]));
        Assert.Equal(new RevisionOutcome(1, 0), other.LastRevisionOutcome);
    }

    [Fact]
    public void AcceptingADeletionRemovesItAndRejectingTurnsDelTextBackToText()
    {
        // A deletion with text and a whole field (instruction and result are deleted text).
        var field = "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:delInstrText xml:space=\"preserve\"> PAGE </w:delInstrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>"
            + DelRun("7") + "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>";
        string Body() => Para(Run("a ") + Stamped("del", DelRun("gone ") + field, 1) + Run("b"));

        var accepted = LayoutModel.Document(Body());
        Resolve(Editor(accepted), RevisionAction.Accept, new RevisionSelector.All());
        var left = Paragraphs(accepted)[0];
        Assert.Equal("a b", TextOf(left));
        Assert.Empty(RevisionScanner.Scan(accepted).Items);
        Assert.DoesNotContain(ModelWalk.Inlines(left.Inlines).OfType<Run>().SelectMany(r => r.Content), c => c is FieldChar or UnknownRunContent or DeletedText);

        var rejected = LayoutModel.Document(Body());
        Resolve(Editor(rejected), RevisionAction.Reject, new RevisionSelector.All());
        var back = Paragraphs(rejected)[0];
        var contents = ModelWalk.Inlines(back.Inlines).OfType<Run>().SelectMany(r => r.Content).ToList();
        Assert.Empty(RevisionScanner.Scan(rejected).Items);
        Assert.DoesNotContain(contents, c => c is DeletedText or UnknownRunContent);
        Assert.Contains(contents, c => c is InstructionText { Text: " PAGE " });
        Assert.Contains(contents, c => c is TextContent { Text: "gone " });
        Assert.Equal(3, contents.Count(c => c is FieldChar));
        Assert.True(FieldScanner.Scan(back.Inlines).Count > 0, "the field is whole again");
    }

    [Fact]
    public void AMovePairIsResolvedTogether()
    {
        string Body() =>
            Para(Range("moveFromRangeStart", 1, "m") + Stamped("moveFrom", Run("moved "), 2) + Range("moveFromRangeEnd", 1) + Run("tail"))
            + Para(Run("x") + Range("moveToRangeStart", 3, "m") + Stamped("moveTo", Run("moved "), 4) + Range("moveToRangeEnd", 3))
            + Para(Run("end"));

        // One half stands for both, whichever half it is; the range markers go.
        foreach (var half in new[] { RevisionKind.MoveFrom, RevisionKind.MoveTo })
        {
            var accepted = LayoutModel.Document(Body());
            var editor = Editor(accepted);
            var item = Only(accepted, i => i.Kind == half && i.Target == RevisionTarget.Content);
            Resolve(editor, RevisionAction.Accept, new RevisionSelector.One(item));
            Assert.Equal(["tail", "xmoved ", "end"], Paragraphs(accepted).Select(TextOf));
            Assert.Empty(RevisionScanner.Scan(accepted).Items);
            Assert.DoesNotContain(Paragraphs(accepted).SelectMany(p => p.Inlines), i => i is TrackedChange or UnknownInline);
            Assert.Equal(new RevisionOutcome(2, 0), editor.LastRevisionOutcome);

            var rejected = LayoutModel.Document(Body());
            Resolve(Editor(rejected), RevisionAction.Reject, new RevisionSelector.One(Only(rejected, i => i.Kind == half && i.Target == RevisionTarget.Content)));
            Assert.Equal(["moved tail", "x", "end"], Paragraphs(rejected).Select(TextOf));
            Assert.Empty(RevisionScanner.Scan(rejected).Items);
            Assert.DoesNotContain(Paragraphs(rejected).SelectMany(p => p.Inlines), i => i is TrackedChange or UnknownInline);
        }
    }

    [Fact]
    public void ADeletedParagraphMarkMergesOnAcceptWithTheRecordedProperties()
    {
        // Word: the merged paragraph has the later paragraph's properties; the earlier one's are dropped (a heading style, then a right-aligned paragraph).
        var document = LayoutModel.Document(FixtureBody("mark-delete-crafted-different-styles-no-pprchange"));
        var before = Paragraphs(document);
        Assert.Equal(3, before.Count);
        var texts = before.Select(TextOf).ToList();
        var survivor = before[1];

        var result = Resolve(Editor(document), RevisionAction.Accept, new RevisionSelector.All());

        var after = Paragraphs(document);
        Assert.Equal(2, after.Count);
        var paragraph = after[0];
        Assert.Same(survivor, paragraph);
        Assert.Equal(texts[0] + texts[1], TextOf(paragraph));
        Assert.Null(paragraph.Properties.StyleId);
        Assert.Equal("right", (string?)paragraph.Properties.Get(Wn + "jc")?.Attribute(Wn + "val"));
        Assert.Empty(RevisionScanner.Scan(document).Items);
        var change = Assert.Single(result.Changes);
        Assert.Equal(2, change.Removed);
        Assert.Equal(1, change.Added);
        Assert.Equal(texts[0].Length, result.Caret.Offset);
        Assert.Same(paragraph, result.Caret.Paragraph);
    }

    [Fact]
    public void AnInsertedParagraphMarkMergesOnReject()
    {
        var document = LayoutModel.Document(FixtureBody("mark-insert-crafted-different-styles"));
        var before = Paragraphs(document);
        var texts = before.Take(2).Select(TextOf).ToList();
        var later = before[1];

        Resolve(Editor(document), RevisionAction.Reject, new RevisionSelector.All());

        var after = Paragraphs(document);
        Assert.Equal(before.Count - 1, after.Count);
        Assert.Same(later, after[0]);
        Assert.Equal(texts[0] + texts[1], TextOf(after[0]));
        Assert.Null(after[0].Properties.StyleId);
        Assert.Equal("right", (string?)after[0].Properties.Get(Wn + "jc")?.Attribute(Wn + "val"));

        // Accepting the same mark only drops the marker; both paragraphs stay with their own properties.
        var accepted = LayoutModel.Document(FixtureBody("mark-insert-crafted-different-styles"));
        Resolve(Editor(accepted), RevisionAction.Accept, new RevisionSelector.All());
        Assert.Equal(before.Count, Paragraphs(accepted).Count);
        Assert.NotNull(Paragraphs(accepted)[0].Properties.StyleId);
        Assert.DoesNotContain(Paragraphs(accepted)[0].Properties.Children, c => c.Name == Wn + "rPr");
    }

    [Fact]
    public void RemovingTextTakesItsNoteAndKeepsAnchors()
    {
        var comment = "<w:commentRangeStart w:id=\"7\"/>" + Run("noted") + "<w:commentRangeEnd w:id=\"7\"/><w:r><w:commentReference w:id=\"7\"/></w:r>";
        var bookmark = "<w:bookmarkStart w:id=\"3\" w:name=\"mark\"/>" + Run("b") + "<w:bookmarkEnd w:id=\"3\"/>";
        string Body() => Para(Run("a") + Stamped("del", DelRun("gone") + FootnoteRef(1) + comment + bookmark, 1) + Run("tail")) + Para(Run("z"));
        var notes = FootnotesPart(Footnote(1, "the note"));

        var document = ChromeTestKit.Document(Body(), footnotes: notes);
        var editor = Editor(document);
        var original = Dump(document);
        Assert.NotNull(document.Footnotes!.Find(1));

        var result = Resolve(editor, RevisionAction.Accept, new RevisionSelector.All());

        Assert.Null(document.Footnotes.Find(1));
        var removed = Assert.Single(result.Objects!.NotesRemoved);
        Assert.Equal(1, removed.Id);
        var paragraph = Paragraphs(document)[0];
        // The comment reference is one atomic unit of the text, as it always is.
        Assert.Equal("a\uFFFCtail", TextOf(paragraph));
        Assert.DoesNotContain(paragraph.Inlines, i => i is TrackedChange);

        // The comment's range markers, its reference and the bookmark's markers moved to where the deletion was, in order; nothing was deleted.
        var order = paragraph.Inlines.Select(i => i switch
        {
            CommentRangeStart => "cs",
            CommentRangeEnd => "ce",
            BookmarkStart => "bs",
            BookmarkEnd => "be",
            Run r when r.Content.Any(c => c is CommentReference { Id: 7 }) => "cr",
            Run r when r.Content.Any(c => c is TextContent { Text: "a" }) => "a",
            Run r when r.Content.Any(c => c is TextContent { Text: "tail" }) => "tail",
            _ => "?",
        }).ToList();
        Assert.Equal(["a", "cs", "ce", "cr", "bs", "be", "tail"], order);
        var reference = paragraph.Inlines.OfType<Run>().Single(r => r.Content.Any(c => c is CommentReference));
        Assert.Single(reference.Content);

        // Undo brings text, note and anchors back (the same bytes); redo takes the note again.
        Assert.NotNull(editor.History.Undo());
        Assert.NotNull(document.Footnotes.Find(1));
        Assert.Equal(original, Dump(document));
        Assert.NotNull(editor.History.Redo());
        Assert.Null(document.Footnotes.Find(1));
    }

    [Fact]
    public void ByAuthorTouchesOnlyThatAuthor()
    {
        var body = Para(Run("a") + Stamped("ins", Run("1"), 1, "Ann") + Run("b") + Stamped("ins", Run("2"), 2, "Bob") + Stamped("del", DelRun("3"), 3, "Ann") + Run("c")) + Para(Run("z"));
        var document = LayoutModel.Document(body);
        var editor = Editor(document);

        Resolve(editor, RevisionAction.Accept, new RevisionSelector.ByAuthor("Ann"));

        var remaining = RevisionScanner.Scan(document).Items;
        var left = Assert.Single(remaining);
        Assert.Equal("Bob", left.Author);
        Assert.Equal(RevisionKind.Insert, left.Kind);
        Assert.Equal("a1b2c", TextOf(Paragraphs(document)[0]));
        Assert.Equal(new RevisionOutcome(2, 0), editor.LastRevisionOutcome);

        Assert.Null(editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.ByAuthor("Nobody")));
        Assert.Equal(new RevisionOutcome(0, 0), editor.LastRevisionOutcome);
    }

    [Fact]
    public void AStaleItemIsRefusedAndChangesNothing()
    {
        var document = LayoutModel.Document(Para(Run("a") + Stamped("ins", Run("1"), 1) + Run("b")) + Para(Run("z")));
        var editor = Editor(document);
        var item = Only(document, i => i.Target == RevisionTarget.Content);

        // Any edit makes the item stale.
        Assert.NotNull(editor.InsertText(new TextRange(new TextPosition(StoryRef.Body, Paragraphs(document)[1], 0), new TextPosition(StoryRef.Body, Paragraphs(document)[1], 0)), "q"));
        var dump = Dump(document);
        var revision = document.Edits.Revision;
        var steps = editor.History.UndoCount;

        Assert.Throws<StalePositionException>(() => editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.One(item)));

        Assert.Equal(dump, Dump(document));
        Assert.Equal(revision, document.Edits.Revision);
        Assert.Equal(steps, editor.History.UndoCount);

        // A fresh item of the same revision works.
        Resolve(editor, RevisionAction.Accept, new RevisionSelector.One(Only(document, i => i.Target == RevisionTarget.Content)));
        Assert.Empty(RevisionScanner.Scan(document).Items);
    }

    [Fact]
    public async Task AllIsOneUndoStepAndTheRedoGivesTheSameBytes()
    {
        var token = TestContext.Current.CancellationToken;
        foreach (var action in new[] { RevisionAction.Accept, RevisionAction.Reject })
        {
            using var file = DocxFile.Open(GeneratedRevisions.Build());
            var model = file.Model!;
            var options = new LayoutOptions();
            var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, options);
            await layout.LayOutRestAsync(null, token);
            var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p));
            var original = Dump(model);
            var steps = editor.History.UndoCount;
            var deletedRows = ParagraphsInDeletedRows(model);
            bool Resolvable(RevisionItem i) => i.Support == RevisionSupport.Supported && IsTextKind(i) && !deletedRows.Contains(i.Position.Paragraph);
            var supported = RevisionScanner.Scan(model).Items.Count(Resolvable);

            var result = Resolve(editor, action, new RevisionSelector.All());
            Assert.Equal(steps + 1, editor.History.UndoCount);
            var remaining = RevisionScanner.Scan(model).Items.Where(Resolvable).Select(i => $"{i.Kind}/{i.Target}/{i.Story.Kind}/{i.Excerpt}").ToList();
            Assert.True(editor.LastRevisionOutcome.Changed >= supported, "left: " + string.Join("; ", remaining));
            // Every revision of the file is resolved, the move that has no partner included (Word resolves such a half by itself).
            Assert.Equal(0, editor.LastRevisionOutcome.Left);
            await Settle(layout, result, token);
            LayoutOracle.AssertEqualToFull(layout, model, options, action + " all");
            var resolved = Dump(model);
            Assert.NotEqual(original, resolved);
            Assert.DoesNotContain(RevisionScanner.Scan(model).Items, Resolvable);

            var undone = editor.History.Undo();
            Assert.NotNull(undone);
            await Settle(layout, undone, token);
            LayoutOracle.AssertEqualToFull(layout, model, options, action + " all, undone");
            Assert.Equal(original, Dump(model));

            var redone = editor.History.Redo();
            Assert.NotNull(redone);
            await Settle(layout, redone, token);
            LayoutOracle.AssertEqualToFull(layout, model, options, action + " all, redone");
            Assert.Equal(resolved, Dump(model));

            // The file written and read again gives the same model.
            using var folder = new TempFolder();
            var path = folder.File("resolved.docx");
            await file.SaveAsync(path, token);
            using var reopened = DocxFile.Open(path);
            Assert.True(XNode.DeepEquals(ModelSnapshot.Of(model), ModelSnapshot.Of(reopened.Model!)), "the file read again gives another model");
        }

        // The rows of a tracked deletion are a revision of their own (4.6b): their paragraphs are not reached by the text operations.
        static HashSet<Paragraph> ParagraphsInDeletedRows(WordDocument model)
        {
            var found = new HashSet<Paragraph>(ReferenceEqualityComparer.Instance);
            foreach (var table in ModelWalk.Blocks(model.Body.Blocks).OfType<Table>())
            {
                foreach (var row in table.Rows.OfType<TableRow>().Where(r => r.Properties.Get(Wn + "del") is not null))
                {
                    foreach (var cell in row.Items.OfType<TableCell>())
                    {
                        found.UnionWith(ModelWalk.Blocks(cell.Blocks).OfType<Paragraph>());
                    }
                }
            }

            return found;
        }

        static bool IsTextKind(RevisionItem item) =>
            item.Target == RevisionTarget.Content || item.Target == RevisionTarget.ParagraphMark;

        static async Task Settle(DocumentLayout layout, EditResult result, CancellationToken token)
        {
            foreach (var change in result.ChangesInApplyOrder())
            {
                layout.ApplyEdit(change, 2);
            }

            await layout.LayOutRestAsync(null, token);
        }
    }

    [Fact]
    public void TheOutcomeCountsWhatWasLeft()
    {
        // One supported insertion, a mark on the last block of the body (left by "all") and a change of numbering (a kind Write does not resolve).
        var body = Para(Run("a") + Stamped("ins", Run("1"), 1))
            + Para(Run("b"), "<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/>" + Mark("ins", 2) + "</w:numPr>")
            + MarkedPara("ins", Run("last"), id: 3);
        var document = LayoutModel.Document(body);
        var editor = Editor(document);
        var items = RevisionScanner.Scan(document).Items;
        Assert.Equal(3, items.Count);

        var result = Resolve(editor, RevisionAction.Accept, new RevisionSelector.All());

        Assert.NotNull(result);
        Assert.Equal(new RevisionOutcome(1, 2), editor.LastRevisionOutcome);
        Assert.Equal(2, RevisionScanner.Scan(document).Items.Count);

        // A single unsupported item: nothing changes and the outcome says one was left.
        var dump = Dump(document);
        var revision = document.Edits.Revision;
        var property = Only(document, i => i.Target == RevisionTarget.Numbering);
        Assert.Null(editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.One(property)));
        Assert.Equal(new RevisionOutcome(0, 1), editor.LastRevisionOutcome);
        Assert.Equal(dump, Dump(document));
        Assert.Equal(revision, document.Edits.Revision);

        // The last body mark alone is resolved by the pane: the marker goes, nothing is merged.
        var last = Only(document, i => i.Support == RevisionSupport.UnsupportedMarkAtBodyEnd);
        var count = Paragraphs(document).Count;
        Resolve(editor, RevisionAction.Reject, new RevisionSelector.One(last));
        Assert.Equal(count, Paragraphs(document).Count);
        Assert.DoesNotContain(RevisionScanner.Scan(document).Items, i => i.Target == RevisionTarget.ParagraphMark);
    }

    [Fact]
    public void AMarkBeforeATableIsRejectedByRemovingTheMarkerAndNeverAccepted()
    {
        var table = "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"1000\"/></w:tblGrid><w:tr><w:tc><w:tcPr/><w:p><w:r><w:t>cell</w:t></w:r></w:p></w:tc></w:tr></w:tbl>";
        string Body() => MarkedPara("del", Run("before")) + table + Para(Run("after"));

        var accepted = LayoutModel.Document(Body());
        var editor = Editor(accepted);
        Assert.Null(editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.All()));
        Assert.Equal(new RevisionOutcome(0, 1), editor.LastRevisionOutcome);
        Assert.Equal(Dump(LayoutModel.Document(Body())), Dump(accepted));

        var rejected = LayoutModel.Document(Body());
        Resolve(Editor(rejected), RevisionAction.Reject, new RevisionSelector.All());
        Assert.Equal("before", TextOf(Paragraphs(rejected)[0]));
        Assert.Empty(RevisionScanner.Scan(rejected).Items);
    }

    [Fact]
    public void AMarkWhoseNextBlockIsNotAParagraphIsLeftAlone()
    {
        // The scan judges the raw neighbour: an unknown block between the mark and the next paragraph, or a table behind it, means nothing may be merged.
        var body = MarkedPara("del", Run("one")) + "<w:bookmarkEnd w:id=\"9\"/>" + Para(Run("two")) + Para(Run("three"));
        var document = LayoutModel.Document(body);
        var editor = Editor(document);
        var dump = Dump(document);

        Assert.Null(editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.All()));

        Assert.Equal(new RevisionOutcome(0, 1), editor.LastRevisionOutcome);
        Assert.Equal(dump, Dump(document));
    }

    [Fact]
    public void ADocumentOfWhichOnlyAPrefixIsOpenIsNeverChanged()
    {
        var document = LayoutModel.Document(Para(Stamped("ins", Run("1"))) + Para(Run("z")));
        var editor = Editor(document);
        var dump = Dump(document);

        Assert.Null(editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.All(), prefixDocument: true));

        Assert.Equal(new RevisionOutcome(0, 1), editor.LastRevisionOutcome);
        Assert.Equal(dump, Dump(document));
        Assert.False(editor.History.CanUndo);
    }

    [Fact]
    public void RejectingAnInsertionOverAWholeLinkLeavesNoEmptyLinkElement()
    {
        var link = "<w:hyperlink w:anchor=\"top\">" + Stamped("ins", Run("only"), 1) + "</w:hyperlink>";
        var document = LayoutModel.Document(Para(Run("a") + link + Run("b")));

        Resolve(Editor(document), RevisionAction.Reject, new RevisionSelector.All());

        var paragraph = Paragraphs(document)[0];
        Assert.Equal("ab", TextOf(paragraph));
        Assert.DoesNotContain(paragraph.Inlines, i => i is Hyperlink);
    }

    [Fact]
    public void ADeletionThatWouldLeaveAFieldWithoutItsBeginIsLeftAlone()
    {
        // The deletion holds the end of a field whose start stays: accepting would cut the field in two.
        var body = Para("<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText> PAGE </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>"
            + Run("3") + Stamped("del", "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>", 1))
            + Para(Run("z"));
        var document = LayoutModel.Document(body);
        var editor = Editor(document);
        var dump = Dump(document);

        Assert.Null(editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.All()));

        Assert.Equal(new RevisionOutcome(0, 1), editor.LastRevisionOutcome);
        Assert.Equal(dump, Dump(document));
    }

    [Fact]
    public void ARevisionInsideAFieldOverSeveralParagraphsIsLeftAlone()
    {
        var body = Para("<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText> TOC </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>" + Run("entry one"))
            + Para(Stamped("ins", Run("entry two"), 1))
            + Para(Run("entry three") + "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>")
            + Para(Run("after"));
        var document = LayoutModel.Document(body);
        var editor = Editor(document);
        var dump = Dump(document);

        Assert.Null(editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.All()));

        Assert.Equal(new RevisionOutcome(0, 1), editor.LastRevisionOutcome);
        Assert.Equal(dump, Dump(document));
    }

    [Theory]
    [InlineData("mark-insert-in-heading")]
    [InlineData("mark-insert-at-end-of-centered")]
    [InlineData("mark-insert-crafted-different-styles")]
    [InlineData("mark-delete-crafted-different-styles-no-pprchange")]
    [InlineData("two-first-mark-delete-crafted")]
    [InlineData("two-first-mark-insert-crafted")]
    [InlineData("move-pair-crafted")]
    [InlineData("delete-with-field")]
    [InlineData("ins-wrapping-del-other-author-crafted")]
    [InlineData("author-absent-crafted")]
    public void TheResultOfAcceptAllAndRejectAllIsWhatWordMakes(string fixture)
    {
        foreach (var (action, step) in new[] { (RevisionAction.Accept, "accept-all"), (RevisionAction.Reject, "reject-all") })
        {
            var document = LayoutModel.Document(FixtureBody(fixture));
            Editor(document).ResolveRevisions(action, new RevisionSelector.All());

            var expected = Shape(LayoutModel.Document(FixtureBody(fixture, step)));
            Assert.Equal(expected, Shape(document));
        }
    }

    // What the paragraphs say: the properties without their change elements, and the visible text; run boundaries are not part of it (Word merges runs).
    private static List<string> Shape(WordDocument document) =>
    [
        .. document.Body.Blocks.OfType<Paragraph>().Select(p => string.Join(",", p.Properties.Children.Select(c => (c.Name.LocalName, (string?)c.Attribute(Wn + "val"))).Select(x => x.LocalName + "=" + x.Item2)) + "|" + TextOf(p)),
    ];
}
