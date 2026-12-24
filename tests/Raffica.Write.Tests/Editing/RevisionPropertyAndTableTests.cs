using System.Xml.Linq;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;
using static Raffica.Write.Tests.Editing.RevisionEditingTests;
using static Raffica.Write.Tests.Layout.ChromeTestKit;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// Accepting and rejecting the property, row and section revisions (milestone 4.6a, task 6): <c>rPrChange</c>, <c>pPrChange</c>, <c>sectPrChange</c>, <c>tblPrChange</c>, <c>tblGridChange</c>, <c>tblPrExChange</c>,
/// <c>trPrChange</c>, <c>tcPrChange</c> and the inserted and deleted rows. Word's behaviour is in <c>Docs/write-word-check.md</c>, "Tracked changes (milestone 4.6a)"; the fixtures are <c>TestData/Word46a</c>.
/// </summary>
public sealed class RevisionPropertyAndTableTests
{
    private static readonly XNamespace Wn = LayoutModel.W;

    private static string FixtureBody(string name, string step = "tracked")
    {
        var path = Path.Combine(Raffica.TestSupport.TestData.Root, "tests", "Raffica.Write.Tests", "TestData", "Word46a", name + ".xml");
        var element = XDocument.Load(path).Descendants("step").First(s => (string?)s.Attribute("name") == step);
        return string.Concat(element.Element(Wn + "body")!.Nodes().Select(n => n.ToString()));
    }

    // The document part with every paragraph reduced to its properties and its text (Word merges runs, which is not what is compared) and no namespace declarations.
    private static string Skeleton(WordDocument document)
    {
        var root = ModelSnapshot.Of(document).Elements("part").First(p => (string?)p.Attribute("name") == "document").Elements().First();
        foreach (var paragraph in root.Descendants(Wn + "p").ToList())
        {
            var text = string.Concat(paragraph.Descendants().Where(e => e.Name == Wn + "t" || e.Name == Wn + "delText").Select(e => e.Value));
            var properties = paragraph.Element(Wn + "pPr");
            paragraph.RemoveNodes();
            if (properties is not null)
            {
                paragraph.Add(properties);
            }

            if (text.Length > 0)
            {
                paragraph.Add(text);
            }
        }

        root.DescendantsAndSelf().Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        return root.ToString(SaveOptions.DisableFormatting);
    }

    private static string SkeletonOfFixture(string name, string step) => Skeleton(LayoutModel.Document(FixtureBody(name, step)));

    private static List<Table> Tables(WordDocument document) => [.. document.Body.Blocks.OfType<Table>()];

    private static string Xml(PropertyBag bag) => string.Concat(bag.Children.Select(c => StripNamespaces(c).ToString(SaveOptions.DisableFormatting)));

    private static XElement StripNamespaces(XElement element)
    {
        var copy = new XElement(element);
        copy.DescendantsAndSelf().Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        return copy;
    }

    [Theory]
    [InlineData("format-run-change")]
    [InlineData("format-paragraph-change")]
    [InlineData("row-property-change")]
    [InlineData("table-cell-revisions")]
    public void AcceptingAPropertyChangeDropsTheChangeElementOnly(string fixture)
    {
        var document = LayoutModel.Document(FixtureBody(fixture));
        var editor = Editor(document);
        var before = RevisionScanner.Scan(document).Items.Count;

        var result = Resolve(editor, RevisionAction.Accept, new RevisionSelector.All());

        Assert.True(result.Batch);
        Assert.Empty(RevisionScanner.Scan(document).Items);
        Assert.Equal(before, editor.LastRevisionOutcome.Changed);
        Assert.Equal(0, editor.LastRevisionOutcome.Left);
        Assert.Equal(SkeletonOfFixture(fixture, "accept-all"), Skeleton(document));

        // The runs of the exact fixtures are the runs Word writes.
        if (fixture is "format-run-change" or "format-paragraph-change")
        {
            Assert.Equal(Dump(LayoutModel.Document(FixtureBody(fixture, "accept-all"))), Dump(document));
        }
    }

    [Theory]
    [InlineData("format-run-change")]
    [InlineData("format-paragraph-change")]
    [InlineData("table-cell-revisions")]
    public void RejectingAPropertyChangePutsTheOldPropertiesBackExactly(string fixture)
    {
        var document = LayoutModel.Document(FixtureBody(fixture));
        var editor = Editor(document);

        Resolve(editor, RevisionAction.Reject, new RevisionSelector.All());

        Assert.Empty(RevisionScanner.Scan(document).Items);
        Assert.Equal(SkeletonOfFixture(fixture, "reject-all"), Skeleton(document));
        if (fixture is "format-run-change" or "format-paragraph-change")
        {
            // Word's own bytes: the old properties as the change held them, an old empty rPr or pPr removes the element.
            Assert.Equal(Dump(LayoutModel.Document(FixtureBody(fixture, "reject-all"))), Dump(document));
        }
    }

    [Fact]
    public void ARunWhoseOldPropertiesWereEmptyLosesItsRPrOnReject()
    {
        var document = LayoutModel.Document(FixtureBody("format-run-change"));
        var runs = () => document.Body.Blocks.OfType<Paragraph>().Single().Inlines.OfType<Run>().ToList();
        Assert.Equal(4, runs().Count);

        Resolve(Editor(document), RevisionAction.Reject, new RevisionSelector.One(Only(document, i => i.Excerpt == "here")));

        var here = runs()[3];
        Assert.Empty(here.Properties.Children);
        Assert.False(here.Properties.WasPresent);
        // The other change is still there.
        Assert.Single(RevisionScanner.Scan(document).Items);
        Assert.True(runs()[1].Properties.Bold);
    }

    [Fact]
    public void AParagraphMarkPropertyChangeIsResolvedInTheMarkAndKeepsItsMarker()
    {
        // The mark carries a deletion and a change of its own formatting; rejecting the change puts the old formatting back and leaves the deletion.
        var change = "<w:rPrChange w:id=\"5\" w:author=\"Ann\" w:date=\"2026-01-01T00:00:00Z\"><w:rPr><w:i/></w:rPr></w:rPrChange>";
        string Body() => Para(Run("one"), "<w:rPr>" + Mark("del", 4) + "<w:b/>" + change + "</w:rPr>") + Para(Run("two")) + Para(Run("z"));

        var rejected = LayoutModel.Document(Body());
        Resolve(Editor(rejected), RevisionAction.Reject, new RevisionSelector.One(Only(rejected, i => i.Target == RevisionTarget.RunProperties)));
        var mark = Paragraphs(rejected)[0].Properties.Children.Single(c => c.Name == Wn + "rPr");
        Assert.Equal(["del", "i"], mark.Elements().Select(e => e.Name.LocalName));

        var accepted = LayoutModel.Document(Body());
        Resolve(Editor(accepted), RevisionAction.Accept, new RevisionSelector.One(Only(accepted, i => i.Target == RevisionTarget.RunProperties)));
        Assert.Equal(["del", "b"], Paragraphs(accepted)[0].Properties.Children.Single(c => c.Name == Wn + "rPr").Elements().Select(e => e.Name.LocalName));
    }

    [Fact]
    public void AMarkThatMergesTakesItsOwnPropertyChangeWithIt()
    {
        // The paragraph whose deleted mark takes effect has a change of its properties: with "all" both are resolved in one step and nothing is left; one by one the paragraph is left.
        var change = "<w:pPrChange w:id=\"6\" w:author=\"Ann\" w:date=\"2026-01-01T00:00:00Z\"><w:pPr><w:jc w:val=\"center\"/></w:pPr></w:pPrChange>";
        string Body() => Para(Run("one "), "<w:jc w:val=\"right\"/><w:rPr>" + Mark("del", 4) + "</w:rPr>" + change) + Para(Run("two")) + Para(Run("z"));

        var all = LayoutModel.Document(Body());
        var editor = Editor(all);
        Resolve(editor, RevisionAction.Accept, new RevisionSelector.All());
        Assert.Equal(["one two", "z"], Paragraphs(all).Select(TextOf));
        Assert.Empty(RevisionScanner.Scan(all).Items);
        Assert.Equal(new RevisionOutcome(2, 0), editor.LastRevisionOutcome);

        var single = LayoutModel.Document(Body());
        var other = Editor(single);
        var dump = Dump(single);
        Assert.Null(other.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.One(Only(single, i => i.Target == RevisionTarget.ParagraphMark))));
        Assert.Equal(dump, Dump(single));
        Assert.Equal(new RevisionOutcome(0, 1), other.LastRevisionOutcome);
    }

    [Theory]
    [InlineData("mark-delete-heading-then-normal")]
    [InlineData("mark-delete-normal-then-heading")]
    [InlineData("mark-delete-centered-then-right")]
    public void AWordMarkDeletionWithItsPropertyChangeLeavesNothingToResolve(string fixture)
    {
        foreach (var (action, step) in new[] { (RevisionAction.Accept, "accept-all"), (RevisionAction.Reject, "reject-all") })
        {
            var document = LayoutModel.Document(FixtureBody(fixture));
            var editor = Editor(document);
            Resolve(editor, action, new RevisionSelector.All());

            Assert.Equal(0, editor.LastRevisionOutcome.Left);
            Assert.Empty(RevisionScanner.Scan(document).Items);
            Assert.Equal(Shape(LayoutModel.Document(FixtureBody(fixture, step))), Shape(document));
        }

        static List<string> Shape(WordDocument document) =>
        [
            .. document.Body.Blocks.OfType<Paragraph>().Select(p => string.Join(",", p.Properties.Children.Select(c => c.Name.LocalName + "=" + (string?)c.Attribute(Wn + "val"))) + "|" + TextOf(p)),
        ];
    }

    [Fact]
    public void AcceptingAndRejectingARowRevisionKeepsOrRemovesTheRow()
    {
        foreach (var (fixture, accept, reject) in new[] { ("row-insert", true, false), ("row-delete", false, true) })
        {
            // "All" and the one revision of the row give what Word makes: an accepted insertion and a rejected deletion keep the row (markers gone), the other two remove it.
            foreach (var (action, step) in new[] { (RevisionAction.Accept, "accept-all"), (RevisionAction.Reject, "reject-all") })
            {
                foreach (var one in new[] { false, true })
                {
                    var document = LayoutModel.Document(FixtureBody(fixture));
                    var editor = Editor(document);
                    var row = Only(document, i => i.Target == RevisionTarget.Row);
                    var original = Dump(document);
                    var table = Tables(document).Single();
                    var rows = table.Rows.Count;

                    var result = Resolve(editor, action, one ? new RevisionSelector.One(row) : new RevisionSelector.All());

                    Assert.Equal(SkeletonOfFixture(fixture, step), Skeleton(document));
                    Assert.Equal(0, editor.LastRevisionOutcome.Left);
                    Assert.Empty(RevisionScanner.Scan(document).Items);
                    var keeps = action == RevisionAction.Accept ? accept : reject;
                    Assert.Equal(keeps ? rows : rows - 1, Tables(document).Single().Rows.Count);
                    var change = Assert.Single(result.Changes);
                    Assert.Equal(1, change.Removed);
                    Assert.Equal(1, change.Added);
                    Assert.True(TextEditor.FindIn(document.Body.Blocks, result.Caret.Paragraph) is not null, "the caret is in the document");

                    // One undo step, and the same bytes after undo and redo.
                    var resolved = Dump(document);
                    Assert.NotNull(editor.History.Undo());
                    Assert.Equal(original, Dump(document));
                    Assert.NotNull(editor.History.Redo());
                    Assert.Equal(resolved, Dump(document));
                    Assert.False(editor.History.CanRedo);
                }
            }
        }
    }

    [Fact]
    public void ARowRevisionByAnotherAuthorIsLeftByAuthor()
    {
        var document = LayoutModel.Document(FixtureBody("row-delete"));
        var editor = Editor(document);
        var dump = Dump(document);

        Assert.Null(editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.ByAuthor("Somebody Else")));

        Assert.Equal(dump, Dump(document));
        Assert.Equal(new RevisionOutcome(0, 0), editor.LastRevisionOutcome);
        Resolve(editor, RevisionAction.Accept, new RevisionSelector.ByAuthor("Probe Author"));
        Assert.Empty(RevisionScanner.Scan(document).Items);
    }

    private static string Row(string cells, string trPr = "") => "<w:tr>" + (trPr.Length == 0 ? string.Empty : "<w:trPr>" + trPr + "</w:trPr>") + cells + "</w:tr>";

    private static string Cell(string blocks, string tcPr = "<w:tcW w:w=\"2000\" w:type=\"dxa\"/>") => "<w:tc><w:tcPr>" + tcPr + "</w:tcPr>" + blocks + "</w:tc>";

    private static string Table(string rows) => "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/></w:tblGrid>" + rows + "</w:tbl>";

    private static string DeletedRow(string text, int id) => Row(Cell(MarkedPara("del", Stamped("del", DelRun(text), id + 1), id: id + 2)), Mark("del", id));

    [Fact]
    public void AcceptingRowDeletionsNeverLeavesATableLastOrTwoTogether()
    {
        // The table is the whole body but a first paragraph; the next block is another table; the table is the only block of a cell; two tables stand side by side around it; a nested table is last in its cell.
        var plain = Table(Row(Cell(Para(Run("keep")))));
        var cases = new Dictionary<string, string>
        {
            ["last in the body"] = Para(Run("intro")) + Table(DeletedRow("gone", 1) + DeletedRow("also", 4)),
            ["only block of the body"] = Table(DeletedRow("gone", 1)),
            ["between two tables"] = plain + Table(DeletedRow("gone", 1)) + plain + Para(Run("after")),
            ["after a table, last"] = plain + Table(DeletedRow("gone", 1)),
            ["only block of a cell"] = Table(Row(Cell(Table(DeletedRow("gone", 1))))) + Para(Run("after")),
            ["nested after a table, last in its cell"] = Table(Row(Cell(plain + Table(DeletedRow("gone", 1))))) + Para(Run("after")),
        };
        foreach (var (name, body) in cases)
        {
            var document = LayoutModel.Document(body);
            var editor = Editor(document);
            var original = Dump(document);

            var result = Resolve(editor, RevisionAction.Accept, new RevisionSelector.All());

            Assert.Empty(RevisionScanner.Scan(document).Items);
            Assert.False(document.Body.Blocks[^1] is Table, name + ": the body ends in a table");
            AssertNoTableLastOrTwoTogether(document.Body.Blocks, name);
            Assert.True(TextEditor.FindIn(document.Body.Blocks, result.Caret.Paragraph) is not null, name + ": the caret is in the document");
            Assert.Equal(0, editor.LastRevisionOutcome.Left);

            var resolved = Dump(document);
            Assert.NotNull(editor.History.Undo());
            Assert.Equal(original, Dump(document));
            Assert.NotNull(editor.History.Redo());
            Assert.Equal(resolved, Dump(document));
        }
    }

    private static void AssertNoTableLastOrTwoTogether(IList<Block> blocks, string name)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] is Table table)
            {
                if (i + 1 < blocks.Count)
                {
                    Assert.False(blocks[i + 1] is Table, name + ": two tables side by side");
                }

                foreach (var cell in table.Rows.OfType<TableRow>().SelectMany(r => r.Items).OfType<TableCell>())
                {
                    Assert.NotEmpty(cell.Blocks);
                    Assert.False(cell.Blocks[^1] is Table, name + ": a table last in a cell");
                    AssertNoTableLastOrTwoTogether(cell.Blocks, name);
                }
            }
        }
    }

    [Fact]
    public void AWholeTableOfDeletedRowsLeavesNoTableAtTheEndOfTheBody()
    {
        // Word's own shapes: the body ends in a table when Word opens a hand-written file, and then gets a paragraph after it.
        var document = LayoutModel.Document(Para(Run("Intro text")) + Table(DeletedRow("cell1", 1) + DeletedRow("cell2", 4)));
        Resolve(Editor(document), RevisionAction.Accept, new RevisionSelector.All());

        Assert.Empty(document.Body.Blocks.OfType<Table>());
        Assert.Equal(["Intro text"], Paragraphs(document).Select(TextOf));

        var rejected = LayoutModel.Document(FixtureBody("row-delete-all-last-in-body"));
        Resolve(Editor(rejected), RevisionAction.Reject, new RevisionSelector.All());
        Assert.Equal(SkeletonOfFixture("row-delete-all-last-in-body", "reject-all"), Skeleton(rejected));
        var accepted = LayoutModel.Document(FixtureBody("row-delete-all-last-in-body"));
        Resolve(Editor(accepted), RevisionAction.Accept, new RevisionSelector.All());
        Assert.Equal(SkeletonOfFixture("row-delete-all-last-in-body", "accept-all"), Skeleton(accepted));
    }

    [Fact]
    public void ADeletedRowsOwnRevisionsGoWithItOrAreRestoredWithIt()
    {
        // The text deleted in the row is part of the row's revision: accepted it goes with the row (and its note with it), rejected it comes back as text.
        var row = Row(Cell(MarkedPara("del", Stamped("del", DelRun("gone ") + FootnoteRef(1), 2), id: 3)), Mark("del", 1));
        string Body() => Para(Run("intro")) + Table(row + Row(Cell(Para(Run("stay"))))) + Para(Run("end"));
        var notes = FootnotesPart(Footnote(1, "the note"));

        var accepted = ChromeTestKit.Document(Body(), footnotes: notes);
        var editor = Editor(accepted);
        var result = Resolve(editor, RevisionAction.Accept, new RevisionSelector.All());
        Assert.Single(Tables(accepted).Single().Rows);
        Assert.Null(accepted.Footnotes!.Find(1));
        Assert.Single(result.Objects!.NotesRemoved);
        Assert.Equal(new RevisionOutcome(2, 0), editor.LastRevisionOutcome);
        Assert.NotNull(editor.History.Undo());
        Assert.NotNull(accepted.Footnotes.Find(1));

        var rejected = ChromeTestKit.Document(Body(), footnotes: notes);
        var other = Editor(rejected);
        Resolve(other, RevisionAction.Reject, new RevisionSelector.All());
        var restored = Tables(rejected).Single();
        Assert.Equal(2, restored.Rows.Count);
        Assert.Empty(RevisionScanner.Scan(rejected).Items);
        Assert.Equal("gone ￼", TextOf(restored.Rows.OfType<TableRow>().First().Items.OfType<TableCell>().Single().Blocks.OfType<Paragraph>().Single()));
        Assert.NotNull(rejected.Footnotes!.Find(1));
        Assert.Equal(new RevisionOutcome(2, 0), other.LastRevisionOutcome);
    }

    [Fact]
    public void AnUnsupportedRevisionIsLeftAloneAndCounted()
    {
        // Row 1: a cell insertion (unsupported, left) next to a change of the cell's properties (resolved); row 2: a deleted row that holds a cell merge (unsupported: the row would drop it, so the row is left);
        // row 3: a deleted row with a vertically merged cell (left); and a change of numbering in a paragraph.
        var tcChange = "<w:tcPrChange w:id=\"9\" w:author=\"Ann\" w:date=\"2026-01-01T00:00:00Z\"><w:tcPr/></w:tcPrChange>";
        var cellIns = "<w:cellIns w:id=\"8\" w:author=\"Ann\" w:date=\"2026-01-01T00:00:00Z\"/>";
        var cellMerge = "<w:cellMerge w:id=\"7\" w:author=\"Ann\" w:date=\"2026-01-01T00:00:00Z\"/>";
        var numbering = "<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/>" + Mark("ins", 20) + "</w:numPr>";
        var body = Table(
                Row(Cell(Para(Run("one")), "<w:tcW w:w=\"2000\" w:type=\"dxa\"/>" + cellIns + tcChange))
                + Row(Cell(MarkedPara("del", Stamped("del", DelRun("two"), 11), id: 12), "<w:tcW w:w=\"2000\" w:type=\"dxa\"/>" + cellMerge), Mark("del", 10))
                + Row(Cell(MarkedPara("del", Stamped("del", DelRun("three"), 14), id: 15), "<w:tcW w:w=\"2000\" w:type=\"dxa\"/><w:vMerge/>"), Mark("del", 13)))
            + Para(Run("after"), numbering) + Para(Run("end"));
        var document = LayoutModel.Document(body);
        var editor = Editor(document);
        var items = RevisionScanner.Scan(document).Items;

        var result = Resolve(editor, RevisionAction.Accept, new RevisionSelector.All());

        var remaining = RevisionScanner.Scan(document).Items;
        Assert.DoesNotContain(remaining, i => i.Target == RevisionTarget.CellProperties);
        Assert.Contains(remaining, i => i.Target == RevisionTarget.CellChange && i.Kind == RevisionKind.Insert);
        Assert.Contains(remaining, i => i.Target == RevisionTarget.CellChange && i.Kind == RevisionKind.PropertyChange);
        Assert.Contains(remaining, i => i.Target == RevisionTarget.Numbering);
        Assert.True(remaining.Count(i => i.Target == RevisionTarget.Row) == 2, "both deleted rows stay");
        Assert.Equal(3, Tables(document).Single().Rows.Count);
        Assert.Equal(items.Count - remaining.Count, editor.LastRevisionOutcome.Changed);
        Assert.Equal(remaining.Count, editor.LastRevisionOutcome.Left);
        Assert.Single(result.Changes);

        // The same shape rejected: the deleted rows are restored (nothing in them is unsupported to lose), the unsupported rest stays.
        var rejected = LayoutModel.Document(body);
        var rejecting = Editor(rejected);
        Resolve(rejecting, RevisionAction.Reject, new RevisionSelector.All());
        Assert.DoesNotContain(RevisionScanner.Scan(rejected).Items, i => i.Target == RevisionTarget.Row);
        Assert.Contains(RevisionScanner.Scan(rejected).Items, i => i.Target == RevisionTarget.CellChange);
    }

    [Fact]
    public void ATableGridChangeIsRejectedOnlyWhenTheColumnsAreTheSame()
    {
        // Word's own table-cell-revisions is covered above; here the old grid has two columns for a one-column table (a hand-made inconsistency Word repairs): rejecting would make a grid the cells do not fit.
        var document = LayoutModel.Document(FixtureBody("row-property-change-crafted"));
        var editor = Editor(document);

        Resolve(editor, RevisionAction.Reject, new RevisionSelector.All());

        var remaining = RevisionScanner.Scan(document).Items;
        var left = Assert.Single(remaining);
        Assert.Equal(RevisionTarget.TableGrid, left.Target);
        Assert.Equal(1, editor.LastRevisionOutcome.Left);
        var table = Tables(document).Single();
        Assert.Equal([4000], table.GridColumns);
        var rows = table.Rows.OfType<TableRow>().ToList();
        // The old row properties as the file holds them (Word also drops the gridAfter it does not need).
        var gridAfter = Assert.Single(rows[0].Properties.Children);
        Assert.Equal("gridAfter", gridAfter.Name.LocalName);
        Assert.Equal("1", (string?)gridAfter.Attribute(Wn + "val"));
        Assert.Equal(["gridAfter", "trHeight"], rows[1].Properties.Children.Select(c => c.Name.LocalName));
        Assert.Equal("300", (string?)rows[1].Properties.Get(Wn + "trHeight")!.Attribute(Wn + "val"));
        Assert.Equal("auto", (string?)rows[0].Items.OfType<TableCell>().Single().Properties.Get(Wn + "tcW")!.Attribute(Wn + "type"));

        // Accepting all of it drops every change element and writes the file's own values.
        var accepted = LayoutModel.Document(FixtureBody("row-property-change-crafted"));
        Resolve(Editor(accepted), RevisionAction.Accept, new RevisionSelector.All());
        Assert.Empty(RevisionScanner.Scan(accepted).Items);
        Assert.Equal(SkeletonOfFixture("row-property-change-crafted", "accept-all"), Skeleton(accepted));
    }

    private const string Margins = "<w:tblCellMar><w:top w:w=\"0\" w:type=\"dxa\"/><w:bottom w:w=\"0\" w:type=\"dxa\"/></w:tblCellMar>";

    private static string RowExceptions(string current, string old, int id = 30) =>
        "<w:tblPrEx>" + current + "<w:tblPrExChange w:id=\"" + id + "\" w:author=\"Ann\" w:date=\"2026-01-01T00:00:00Z\"><w:tblPrEx>" + old + "</w:tblPrEx></w:tblPrExChange></w:tblPrEx>";

    private static string RowWithExceptions(string exceptions, string trPr, string cells) =>
        "<w:tr>" + exceptions + (trPr.Length == 0 ? string.Empty : "<w:trPr>" + trPr + "</w:trPr>") + cells + "</w:tr>";

    [Fact]
    public void ARejectedRowPropertyChangeWordRecordsAsATblPrExChangeIsLeftWhileTheRowKeepsPropertiesWriteCannotRestore()
    {
        // Word records a changed row property (a height, "do not split") as tblPrExChange and keeps the old trPr to itself: rejecting would put back the exceptions but leave the new trPr, so the revision is left and counted.
        var document = LayoutModel.Document(FixtureBody("row-property-change"));
        var editor = Editor(document);
        var exceptions = RevisionScanner.Scan(document).Items.Count(i => i.Target == RevisionTarget.TableRowExceptions);
        Assert.True(exceptions >= 2, "the fixture has a row exceptions revision per row");

        Resolve(editor, RevisionAction.Reject, new RevisionSelector.All());

        var remaining = RevisionScanner.Scan(document).Items;
        Assert.Equal(exceptions, remaining.Count(i => i.Target == RevisionTarget.TableRowExceptions));
        Assert.Equal(remaining.Count, editor.LastRevisionOutcome.Left);
        var rows = Tables(document).Single().Rows.OfType<TableRow>().ToList();
        Assert.Equal(["cantSplit"], rows[0].Properties.Children.Select(c => c.Name.LocalName));
        Assert.Equal(["trHeight"], rows[1].Properties.Children.Select(c => c.Name.LocalName));

        // Accepting resolves every one of them.
        var accepted = LayoutModel.Document(FixtureBody("row-property-change"));
        Resolve(Editor(accepted), RevisionAction.Accept, new RevisionSelector.All());
        Assert.Empty(RevisionScanner.Scan(accepted).Items);
    }

    [Fact]
    public void ARefusedRowPropertyRejectChangesNothingAndMakesNoHistoryStep()
    {
        var body = Para(Run("intro")) + Table(RowWithExceptions(RowExceptions(Margins, Margins), "<w:cantSplit/>", Cell(Para(Run("one"))))) + Para(Run("after"));
        var document = LayoutModel.Document(body);
        var editor = Editor(document);
        var original = Dump(document);
        var steps = editor.History.UndoCount;

        var result = editor.ResolveRevisions(RevisionAction.Reject, new RevisionSelector.All());

        Assert.Null(result);
        Assert.Equal(original, Dump(document));
        Assert.Equal(steps, editor.History.UndoCount);
        Assert.Equal(new RevisionOutcome(0, 1), editor.LastRevisionOutcome);
        Assert.False(editor.History.CanUndo);
    }

    [Fact]
    public void ARowPropertyRejectIsResolvedWhereNothingVisibleCanStay()
    {
        var other = "<w:tblCellMar><w:top w:w=\"60\" w:type=\"dxa\"/></w:tblCellMar>";
        // Old exceptions that differ from the current ones: the exceptions are the changed part. No row properties and equal exceptions (the shape of table-cell-revisions): nothing could stay.
        var body = Para(Run("intro"))
            + Table(RowWithExceptions(RowExceptions(Margins, other, 30), "<w:cantSplit/>", Cell(Para(Run("one")))) + RowWithExceptions(RowExceptions(Margins, Margins, 31), string.Empty, Cell(Para(Run("two")))))
            + Para(Run("after"));
        var document = LayoutModel.Document(body);
        var editor = Editor(document);

        Resolve(editor, RevisionAction.Reject, new RevisionSelector.All());

        Assert.Empty(RevisionScanner.Scan(document).Items);
        var rows = Tables(document).Single().Rows.OfType<TableRow>().ToList();
        var restored = rows[0].Items.OfType<UnknownRowItem>().Single().Content.Element;
        Assert.Contains("60", restored.ToString(SaveOptions.DisableFormatting));
        Assert.Equal(["cantSplit"], rows[0].Properties.Children.Select(c => c.Name.LocalName));
        Assert.DoesNotContain("tblPrExChange", rows[1].Items.OfType<UnknownRowItem>().Single().Content.Element.ToString(SaveOptions.DisableFormatting));
    }

    [Fact]
    public void ATableChangeIsMadeOnTheLiveTableAndTheHistoryKeepsTheSharedContentUntouched()
    {
        // The grid and the row exceptions are unknown content shared with the history's snapshot: a reject replaces them by changed copies, so undo gives back the very old element.
        var document = LayoutModel.Document(FixtureBody("table-cell-revisions"));
        var editor = Editor(document);
        var original = Dump(document);
        var gridBefore = Tables(document).Single().KeptGrid!.Element.ToString(SaveOptions.DisableFormatting);

        Resolve(editor, RevisionAction.Reject, new RevisionSelector.All());
        Assert.DoesNotContain("tblGridChange", Dump(document));
        Assert.DoesNotContain("tblPrExChange", Dump(document));

        Assert.NotNull(editor.History.Undo());
        Assert.Equal(original, Dump(document));
        Assert.Equal(gridBefore, Tables(document).Single().KeptGrid!.Element.ToString(SaveOptions.DisableFormatting));
        Assert.Contains("tblGridChange", Dump(document));
    }

    private static string Sect(string width, string change = "") =>
        $"<w:sectPr><w:pgSz w:w=\"{width}\" w:h=\"15840\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/>{change}</w:sectPr>";

    private static string SectChange(string oldWidth, int id) =>
        $"<w:sectPrChange w:id=\"{id}\" w:author=\"Ann\" w:date=\"2026-01-01T00:00:00Z\"><w:sectPr><w:pgSz w:w=\"{oldWidth}\" w:h=\"15840\"/></w:sectPr></w:sectPrChange>";

    private static string SectionsBody()
    {
        static string Text(string label) => string.Concat(Enumerable.Range(0, 30).Select(i => PageTestKit.P($"{label} paragraph {i} " + new string('x', 200))));
        return Text("one") + PageTestKit.PEnd("end one", Sect("12240", SectChange("8000", 1))) + Text("two") + PageTestKit.PEnd("end two", Sect("12240")) + Text("three") + Sect("12240", SectChange("9000", 2));
    }

    [Fact]
    public async Task ASectionPropertyChangeIsResolvedWithItsSection()
    {
        var token = TestContext.Current.CancellationToken;
        foreach (var action in new[] { RevisionAction.Accept, RevisionAction.Reject })
        {
            var model = LayoutModel.Document(SectionsBody());
            var options = new LayoutOptions();
            var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, options);
            await layout.LayOutRestAsync(null, token);
            var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p));
            var original = Dump(model);
            var pagesBefore = layout.LaidOutPages;
            Assert.Equal(2, RevisionScanner.Scan(model).Items.Count(i => i.Target == RevisionTarget.SectionProperties));

            var result = Resolve(editor, action, new RevisionSelector.All());

            Assert.NotNull(result.Sections);
            Assert.Equal(2, result.Sections.Swaps.Count);
            Assert.Empty(RevisionScanner.Scan(model).Items);
            Assert.Equal(new RevisionOutcome(2, 0), editor.LastRevisionOutcome);
            var sections = SectionList.Of(model);
            var widths = sections.Select(s => (string?)s.Properties.Get(Wn + "pgSz")!.Attribute(Wn + "w")).ToList();
            Assert.Equal(action == RevisionAction.Accept ? ["12240", "12240"] : ["8000", "12240"], widths.Take(2));
            Assert.Equal(action == RevisionAction.Accept ? "12240" : "9000", (string?)model.Body.FinalSection!.Get(Wn + "pgSz")!.Attribute(Wn + "w"));

            layout.Resection(2);
            await layout.LayOutRestAsync(null, token);
            LayoutOracle.AssertEqualToFull(layout, model, options, action + " all");
            var resolved = Dump(model);

            var undone = editor.History.Undo();
            Assert.NotNull(undone?.Sections);
            layout.Resection(2);
            await layout.LayOutRestAsync(null, token);
            LayoutOracle.AssertEqualToFull(layout, model, options, action + " all, undone");
            Assert.Equal(original, Dump(model));
            Assert.Equal(pagesBefore, layout.LaidOutPages);

            var redone = editor.History.Redo();
            Assert.NotNull(redone?.Sections);
            layout.Resection(2);
            await layout.LayOutRestAsync(null, token);
            LayoutOracle.AssertEqualToFull(layout, model, options, action + " all, redone");
            Assert.Equal(resolved, Dump(model));
        }
    }

    [Fact]
    public async Task ASectionChangeAndABlockChangeAreOneStep()
    {
        var token = TestContext.Current.CancellationToken;
        var body = PageTestKit.PEnd("a", Sect("12240", SectChange("8000", 1))) + Para(Run("b ") + Stamped("ins", Run("new"), 5)) + Para(Run("z")) + Sect("12240");
        var model = LayoutModel.Document(body);
        var options = new LayoutOptions();
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, options);
        await layout.LayOutRestAsync(null, token);
        var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p));
        var original = Dump(model);
        var steps = editor.History.UndoCount;

        var result = Resolve(editor, RevisionAction.Reject, new RevisionSelector.All());

        Assert.Equal(steps + 1, editor.History.UndoCount);
        Assert.NotNull(result.Sections);
        Assert.Single(result.Changes);
        Assert.Equal(["a", "b ", "z"], Paragraphs(model).Select(TextOf));
        Assert.Equal("8000", (string?)SectionList.Of(model)[0].Properties.Get(Wn + "pgSz")!.Attribute(Wn + "w"));
        await Settle(layout, result, token);
        LayoutOracle.AssertEqualToFull(layout, model, options, "section and block change");
        var resolved = Dump(model);
        var undone = editor.History.Undo();
        Assert.NotNull(undone);
        await Settle(layout, undone, token);
        LayoutOracle.AssertEqualToFull(layout, model, options, "section and block change, undone");
        Assert.Equal(original, Dump(model));
        var redone = editor.History.Redo();
        Assert.NotNull(redone);
        await Settle(layout, redone, token);
        LayoutOracle.AssertEqualToFull(layout, model, options, "section and block change, redone");
        Assert.Equal(resolved, Dump(model));
    }

    [Theory]
    [InlineData("format-run-change")]
    [InlineData("format-paragraph-change")]
    [InlineData("table-cell-revisions")]
    [InlineData("row-insert")]
    [InlineData("row-delete")]
    [InlineData("row-property-change")]
    [InlineData("row-delete-all-last-in-body")]
    [InlineData("mark-delete-heading-then-normal")]
    public async Task EveryResolutionEqualsAFullLayoutAfterwardsAndAfterUndoAndRedo(string fixture)
    {
        var token = TestContext.Current.CancellationToken;
        foreach (var action in new[] { RevisionAction.Accept, RevisionAction.Reject })
        {
            var model = LayoutModel.Document(FixtureBody(fixture));
            var options = new LayoutOptions();
            var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, options);
            await layout.LayOutRestAsync(null, token);
            var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p));
            var original = Dump(model);

            var result = Resolve(editor, action, new RevisionSelector.All());
            await Settle(layout, result, token);
            LayoutOracle.AssertEqualToFull(layout, model, options, fixture + " " + action);
            var resolved = Dump(model);

            var undone = editor.History.Undo();
            Assert.NotNull(undone);
            await Settle(layout, undone, token);
            LayoutOracle.AssertEqualToFull(layout, model, options, fixture + " " + action + ", undone");
            Assert.Equal(original, Dump(model));

            var redone = editor.History.Redo();
            Assert.NotNull(redone);
            await Settle(layout, redone, token);
            LayoutOracle.AssertEqualToFull(layout, model, options, fixture + " " + action + ", redone");
            Assert.Equal(resolved, Dump(model));
        }
    }

    private static async Task Settle(DocumentLayout layout, EditResult result, CancellationToken token)
    {
        if (result.Sections is not null)
        {
            layout.Resection(2);
        }
        else
        {
            foreach (var change in result.ChangesInApplyOrder())
            {
                layout.ApplyEdit(change, 2);
            }
        }

        await layout.LayOutRestAsync(null, token);
    }

    [Theory]
    [InlineData("format-run-change")]
    [InlineData("format-paragraph-change")]
    [InlineData("table-cell-revisions")]
    [InlineData("row-delete")]
    [InlineData("row-insert")]
    [InlineData("row-property-change")]
    public async Task AFileWrittenAfterResolvingAndReadAgainGivesTheSameModel(string fixture)
    {
        var token = TestContext.Current.CancellationToken;
        foreach (var action in new[] { RevisionAction.Accept, RevisionAction.Reject })
        {
            using var folder = new TempFolder();
            var source = folder.File("source.docx");
            DocxBuilder.WithBody(source, "<w:p><w:r><w:t>Before.</w:t></w:r></w:p>" + FixtureBody(fixture) + "<w:p><w:r><w:t>After.</w:t></w:r></w:p>");
            using var file = Raffica.Write.Docx.DocxFile.Open(source);
            var editor = new TextEditor(file.Model!, (_, _) => ProjectionHost.Plain);
            Resolve(editor, action, new RevisionSelector.All());

            var path = folder.File("resolved.docx");
            await file.SaveAsync(path, token);
            using var reopened = Raffica.Write.Docx.DocxFile.Open(path);

            Assert.True(XNode.DeepEquals(ModelSnapshot.Of(file.Model!), ModelSnapshot.Of(reopened.Model!)), fixture + " " + action + ": the file read again gives another model");
            Assert.DoesNotContain(RevisionScanner.Scan(reopened.Model!).Items, i => i.Target is RevisionTarget.RunProperties or RevisionTarget.ParagraphProperties or RevisionTarget.TableProperties or RevisionTarget.RowProperties or RevisionTarget.CellProperties or RevisionTarget.Row);
        }
    }

    private static readonly string ObjectReplacement = ((char)0xFFFC).ToString();

    private static string Change(string tag, string inner = "") => $"<w:{tag} w:id=\"90\" w:author=\"Ann\" w:date=\"2026-01-01T00:00:00Z\">{inner}</w:{tag}>";

    private static string CommentEnd(int id) => "<w:commentRangeEnd w:id=\"" + id + "\"/><w:r><w:commentReference w:id=\"" + id + "\"/></w:r>";

    private static string BookmarkPair(int id) => "<w:bookmarkStart w:id=\"" + id + "\" w:name=\"bm" + id + "\"/><w:bookmarkEnd w:id=\"" + id + "\"/>";

    // A deleted row (accepted: removed) or an inserted row (rejected: removed) whose paragraph holds a comment end with its reference and a bookmark.
    private static string RowWithAnchors(string kind, int id) => kind == "del"
        ? Row(Cell(MarkedPara("del", Stamped("del", DelRun("gone"), id + 1) + CommentEnd(id) + BookmarkPair(id), id: id + 2)), Mark("del", id))
        : Row(Cell(MarkedPara("ins", Stamped("ins", Run("new"), id + 1) + CommentEnd(id) + BookmarkPair(id), id: id + 2)), Mark("ins", id));

    private static (int Starts, int Ends, int References, int BookmarkStarts, int BookmarkEnds) AnchorCounts(WordDocument document)
    {
        var inlines = new List<Inline>();
        foreach (var paragraph in TableRevisions.ParagraphsUnder(document.Body.Blocks))
        {
            inlines.AddRange(RevisionOperations.Flatten(paragraph.Inlines));
        }

        return (
            inlines.OfType<CommentRangeStart>().Count(),
            inlines.OfType<CommentRangeEnd>().Count(),
            inlines.OfType<Run>().Count(r => r.Content.OfType<CommentReference>().Any()),
            inlines.OfType<BookmarkStart>().Count(),
            inlines.OfType<BookmarkEnd>().Count());
    }

    [Theory]
    [InlineData("del", "survives")]
    [InlineData("ins", "survives")]
    [InlineData("del", "whole")]
    [InlineData("ins", "whole")]
    [InlineData("del", "nested")]
    public async Task ARemovedRowKeepsItsCommentAndBookmarkAnchors(string kind, string shape)
    {
        var token = TestContext.Current.CancellationToken;
        var action = kind == "del" ? RevisionAction.Accept : RevisionAction.Reject;
        var intro = Para("<w:commentRangeStart w:id=\"5\"/>" + Run("intro"));
        var keep = Row(Cell(Para(Run("keep"))));
        var rows = shape switch
        {
            "survives" => keep + RowWithAnchors(kind, 5),
            "whole" => RowWithAnchors(kind, 5) + RowWithAnchors(kind, 20),
            _ => keep + Row(Cell(Para(Run("outer")) + Table(RowWithAnchors(kind, 5)) + Para(Run("tail")))),
        };
        var body = intro + Table(rows) + Para(Run("after")) + Para(Run("end"));
        var model = LayoutModel.Document(body);
        var options = new LayoutOptions();
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, options);
        await layout.LayOutRestAsync(null, token);
        var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p));
        var original = Dump(model);
        var before = AnchorCounts(model);
        Assert.Equal(shape == "whole" ? 2 : 1, before.Ends);

        var result = Resolve(editor, action, new RevisionSelector.All());
        await Settle(layout, result, token);
        LayoutOracle.AssertEqualToFull(layout, model, options, kind + " " + shape);

        Assert.Equal(before, AnchorCounts(model));
        Assert.Empty(RevisionScanner.Scan(model).Items);
        if (shape == "survives")
        {
            // The anchors stand in the last paragraph of the nearest surviving row, after its text.
            var table = Tables(model).Single();
            Assert.Single(table.Rows);
            var kept = ((TableCell)((TableRow)table.Rows[0]).Items.OfType<TableCell>().Single()).Blocks.OfType<Paragraph>().Single();
            Assert.Equal("keep", TextOf(kept).Replace(ObjectReplacement, string.Empty));
            Assert.Contains(RevisionOperations.Flatten(kept.Inlines), i => i is CommentRangeEnd);
            Assert.Contains(RevisionOperations.Flatten(kept.Inlines), i => i is BookmarkStart);
        }
        else if (shape == "whole")
        {
            Assert.Empty(Tables(model));
            var holder = Paragraphs(model).Single(p => RevisionOperations.Flatten(p.Inlines).Any(i => i is CommentRangeEnd));
            Assert.Equal(string.Empty, TextOf(holder).Replace(ObjectReplacement, string.Empty));
            Assert.Equal(["intro", string.Empty, "after", "end"], Paragraphs(model).Select(p => TextOf(p).Replace(ObjectReplacement, string.Empty)));
        }

        var resolved = Dump(model);
        var undone = editor.History.Undo();
        Assert.NotNull(undone);
        await Settle(layout, undone, token);
        LayoutOracle.AssertEqualToFull(layout, model, options, kind + " " + shape + ", undone");
        Assert.Equal(original, Dump(model));
        Assert.Equal(before, AnchorCounts(model));

        var redone = editor.History.Redo();
        Assert.NotNull(redone);
        await Settle(layout, redone, token);
        LayoutOracle.AssertEqualToFull(layout, model, options, kind + " " + shape + ", redone");
        Assert.Equal(resolved, Dump(model));
    }

    [Theory]
    [InlineData("del", "survives")]
    [InlineData("ins", "whole")]
    public async Task AFileWithARemovedRowsAnchorsReadAgainGivesTheSameModel(string kind, string shape)
    {
        var token = TestContext.Current.CancellationToken;
        var rows = shape == "survives" ? Row(Cell(Para(Run("keep")))) + RowWithAnchors(kind, 5) : RowWithAnchors(kind, 5);
        using var folder = new TempFolder();
        var source = folder.File("source.docx");
        DocxBuilder.WithBody(source, Para("<w:commentRangeStart w:id=\"5\"/>" + Run("intro")) + Table(rows) + Para(Run("after")));
        using var file = Raffica.Write.Docx.DocxFile.Open(source);
        var editor = new TextEditor(file.Model!, (_, _) => ProjectionHost.Plain);
        var before = AnchorCounts(file.Model!);
        Resolve(editor, kind == "del" ? RevisionAction.Accept : RevisionAction.Reject, new RevisionSelector.All());

        var path = folder.File("resolved.docx");
        await file.SaveAsync(path, token);
        using var reopened = Raffica.Write.Docx.DocxFile.Open(path);

        Assert.True(XNode.DeepEquals(ModelSnapshot.Of(file.Model!), ModelSnapshot.Of(reopened.Model!)), "the file read again gives another model");
        Assert.Equal(before, AnchorCounts(reopened.Model!));
    }

    [Fact]
    public void AMarkAloneIsLeftWhileAnRPrChangeOnThatMarkStays()
    {
        var change = Change("rPrChange", "<w:rPr/>");
        var body = Para(Run("a"), "<w:rPr>" + Mark("del", 1) + change + "</w:rPr>") + Para(Run("b"));
        var document = LayoutModel.Document(body);
        var editor = Editor(document);
        var original = Dump(document);
        var mark = RevisionScanner.Scan(document).Items.Single(i => i.Target == RevisionTarget.ParagraphMark);

        var result = editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.One(mark));

        Assert.Null(result);
        Assert.Equal(original, Dump(document));
        Assert.True(editor.LastRevisionOutcome.Left >= 1);
        Assert.Equal(0, editor.LastRevisionOutcome.Changed);
    }

    [Fact]
    public void AnInsertedRowWithAVerticallyMergedCellIsKeptAndUnmarkedByAccept()
    {
        var merged = Row(Cell(Para(Run("m")), "<w:tcW w:w=\"2000\" w:type=\"dxa\"/><w:vMerge w:val=\"restart\"/>"), Mark("ins", 1))
            + Row(Cell(Para(Run("n")), "<w:tcW w:w=\"2000\" w:type=\"dxa\"/><w:vMerge/>"), Mark("ins", 2));
        var document = LayoutModel.Document(Para(Run("intro")) + Table(merged) + Para(Run("after")));
        var editor = Editor(document);

        Resolve(editor, RevisionAction.Accept, new RevisionSelector.All());

        Assert.DoesNotContain(RevisionScanner.Scan(document).Items, i => i.Target == RevisionTarget.Row);
        Assert.Equal(2, Tables(document).Single().Rows.Count);
        Assert.Equal(new RevisionOutcome(2, 0), editor.LastRevisionOutcome);
    }

    [Fact]
    public void AGridChangeIsLeftWhenTheGridWasEditedAfterTheReadWhateverTheAction()
    {
        foreach (var action in new[] { RevisionAction.Accept, RevisionAction.Reject })
        {
            var document = LayoutModel.Document(FixtureBody("table-cell-revisions"));
            var table = Tables(document).Single();
            table.GridColumns[0] += 100;
            var editor = Editor(document);

            editor.ResolveRevisions(action, new RevisionSelector.All());

            Assert.Contains(RevisionScanner.Scan(document).Items, i => i.Target == RevisionTarget.TableGrid);
            Assert.True(editor.LastRevisionOutcome.Left >= 1, action.ToString());
        }
    }
}
