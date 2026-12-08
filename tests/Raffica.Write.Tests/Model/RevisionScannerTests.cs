using System.Diagnostics;
using System.Text;
using System.Xml.Linq;
using Raffica.Write.Docx;
using Raffica.Write.Docx.Xml;
using Raffica.Write.Model;
using Raffica.Write.Tests.Editing;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Model;

[Collection(WallClockGroup.Name)]
public sealed class RevisionScannerTests
{
    private const string W = LayoutModel.W;

    private static string Stamped(string tag, string inner = "", int id = 1) => $"<w:{tag} w:id=\"{id}\" w:author=\"Ann\" w:date=\"2026-01-01T00:00:00Z\">{inner}</w:{tag}>";

    private static string Mark(string tag, int id = 1) => $"<w:{tag} w:id=\"{id}\" w:author=\"Ann\" w:date=\"2026-01-01T00:00:00Z\"/>";

    private static string Run(string text) => $"<w:r><w:t>{text}</w:t></w:r>";

    private static int Count(RevisionScan scan, RevisionKind kind, RevisionTarget target) => scan.Items.Count(i => i.Kind == kind && i.Target == target);

    [Fact]
    public void TheScanFindsEveryKindInDocumentOrder()
    {
        using var file = DocxFile.Open(GeneratedRevisions.Build());
        var document = file.Model!;
        var scan = RevisionScanner.Scan(document);

        Assert.Equal(7, Count(scan, RevisionKind.Insert, RevisionTarget.Content));
        Assert.Equal(6, Count(scan, RevisionKind.Delete, RevisionTarget.Content));
        Assert.Equal(2, Count(scan, RevisionKind.MoveFrom, RevisionTarget.Content));
        Assert.Equal(1, Count(scan, RevisionKind.MoveTo, RevisionTarget.Content));
        Assert.Equal(2, scan.Items.Count(i => i.Kind == RevisionKind.ParagraphMark));
        Assert.Equal(1, Count(scan, RevisionKind.Insert, RevisionTarget.Row));
        Assert.Equal(1, Count(scan, RevisionKind.Delete, RevisionTarget.Row));
        Assert.Equal(1, Count(scan, RevisionKind.PropertyChange, RevisionTarget.RunProperties));
        Assert.Equal(1, Count(scan, RevisionKind.PropertyChange, RevisionTarget.ParagraphProperties));
        Assert.Equal(1, Count(scan, RevisionKind.PropertyChange, RevisionTarget.TableProperties));
        Assert.Equal(23, scan.Count);
        Assert.Equal(scan.Count, scan.Items.Count);
        Assert.Equal(["Ada Reviewer", "Ben Editor", "Cleo Author"], scan.Authors);

        // move2 has no moveTo: the only unpaired move; move1 is a pair.
        var unpaired = Assert.Single(scan.Items, i => i.Support == RevisionSupport.UnpairedMove);
        Assert.Equal(RevisionKind.MoveFrom, unpaired.Kind);
        Assert.All(scan.Items.Where(i => i != unpaired), i => Assert.Equal(RevisionSupport.Supported, i.Support));

        // Document order: body first, the footnote last; inside the body the paragraph order.
        var body = scan.Items.Where(i => i.Story == StoryRef.Body).ToList();
        var note = Assert.Single(scan.Items, i => i.Story.Kind == StoryKind.Note);
        Assert.Equal(new StoryRef(StoryKind.Note, "1"), note.Story);
        Assert.Same(note, scan.Items[^1]);
        var blocks = document.Body.Blocks;
        var index = body.Select(i => IndexOf(blocks, i.Position.Paragraph)).ToList();
        Assert.Equal(index.OrderBy(x => x), index);

        // The mark of paragraph 14 comes after the paragraph's own start and has the accepted-text offset of the paragraph end.
        var mark = Assert.Single(body, i => i.Kind == RevisionKind.ParagraphMark && i.Change == TrackedChangeKind.Insert);
        var projection = ParagraphProjection.Build(mark.Position.Paragraph, ProjectionHost.Plain);
        Assert.Equal(projection.Text.Length, mark.Position.Offset);

        // An insertion starts where its text starts, a deletion where the text after it starts.
        var insertion = body.First(i => i.Kind == RevisionKind.Insert && i.Target == RevisionTarget.Content);
        var text = ParagraphProjection.Build(insertion.Position.Paragraph, ProjectionHost.Plain).Text;
        Assert.Equal(insertion.Excerpt, text.Substring(insertion.Position.Offset, insertion.Excerpt.Length));
        Assert.All(scan.Items, i => Assert.True(i.Excerpt.Length <= 60));

        // The same stamp gives the same items.
        var again = RevisionScanner.Scan(document);
        Assert.Equal(scan.Items.Select(i => (i.Kind, i.Author, i.Position.Offset, i.Story)), again.Items.Select(i => (i.Kind, i.Author, i.Position.Offset, i.Story)));
        Assert.Equal(document.Edits.Stamp, scan.Items[0].Stamp);
    }

    private static int IndexOf(IList<Block> blocks, Paragraph paragraph)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            if (ReferenceEquals(blocks[i], paragraph) || (blocks[i] is Table table && table.Rows.OfType<TableRow>().Any(r => r.Items.OfType<TableCell>().Any(c => c.Blocks.Contains(paragraph)))))
            {
                return i;
            }
        }

        return blocks.Count;
    }

    [Fact]
    public void ARevisionInsideATableCellAContentControlAndANoteIsFound()
    {
        var cell = "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"1000\"/></w:tblGrid><w:tr><w:tc><w:tcPr/><w:p>" + Stamped("ins", Run("cell")) + "</w:p></w:tc></w:tr></w:tbl>";
        var block = "<w:sdt><w:sdtContent><w:p>" + Stamped("del", "<w:r><w:delText>gone</w:delText></w:r>", 2) + "</w:p></w:sdtContent></w:sdt>";
        var inline = "<w:p><w:sdt><w:sdtContent>" + Stamped("ins", Run("inline"), 3) + "</w:sdtContent></w:sdt></w:p>";
        var document = LayoutModel.Document(cell + block + inline + "<w:p/>");

        var scan = RevisionScanner.Scan(document);

        Assert.Equal([RevisionKind.Insert, RevisionKind.Delete, RevisionKind.Insert], scan.Items.Select(i => i.Kind));
        Assert.Equal(["cell", "gone", "inline"], scan.Items.Select(i => i.Excerpt));
        Assert.All(scan.Items, i => Assert.Equal(StoryRef.Body, i.Story));

        // Notes, endnotes and comments are stories of their own.
        using var notes = new MemoryStream(Encoding.UTF8.GetBytes($"<w:footnotes xmlns:w=\"{W}\"><w:footnote w:id=\"1\"><w:p>{Stamped("ins", Run("fn"), 4)}</w:p></w:footnote></w:footnotes>"));
        document.Footnotes = NotesXml.Read(notes, "footnotes");
        using var ends = new MemoryStream(Encoding.UTF8.GetBytes($"<w:endnotes xmlns:w=\"{W}\"><w:endnote w:id=\"2\"><w:p>{Stamped("del", "<w:r><w:delText>en</w:delText></w:r>", 5)}</w:p></w:endnote></w:endnotes>"));
        document.Endnotes = NotesXml.Read(ends, "endnotes");
        using var comments = new MemoryStream(Encoding.UTF8.GetBytes($"<w:comments xmlns:w=\"{W}\"><w:comment w:id=\"7\" w:author=\"X\"><w:p>{Stamped("ins", Run("cm"), 6)}</w:p></w:comment></w:comments>"));
        document.Comments = CommentsXml.Read(comments, null);

        var all = RevisionScanner.Scan(document).Items;
        Assert.Equal(6, all.Count);
        Assert.Equal(new StoryRef(StoryKind.Note, "1"), all[3].Story);
        Assert.Equal(new StoryRef(StoryKind.Note, "endnote:2"), all[4].Story);
        Assert.Equal(new StoryRef(StoryKind.Comment, "7"), all[5].Story);
        Assert.Equal(RevisionSupport.UnsupportedInComment, all[5].Support);
        Assert.All(all.Take(5), i => Assert.Equal(RevisionSupport.Supported, i.Support));
    }

    [Fact]
    public void OddRevisionsAreListedAndNeverThrow()
    {
        var tcPr = "<w:tcPr>" + Mark("cellIns", 1) + Mark("cellDel", 2) + Mark("cellMerge", 3) + Stamped("tcPrChange", "<w:tcPr/>", 4) + "</w:tcPr>";
        var table = "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"1000\"/>" + Stamped("tblGridChange", "<w:tblGrid/>", 5) + "</w:tblGrid>"
            + "<w:tr><w:tblPrEx>" + Stamped("tblPrExChange", "<w:tblPrEx/>", 6) + "</w:tblPrEx><w:trPr>" + Stamped("trPrChange", "<w:trPr/>", 7) + "</w:trPr><w:tc>" + tcPr + "<w:p/></w:tc></w:tr>"
            + "<w:sdt><w:sdtContent><w:tr><w:tc><w:p/></w:tc></w:tr>" + Stamped("ins", "<w:tr><w:tc><w:p/></w:tc></w:tr>", 8) + "</w:sdtContent></w:sdt>"
            + "</w:tbl>";
        var numbering = "<w:p><w:pPr><w:numPr>" + Mark("ins", 9) + "</w:numPr></w:pPr></w:p>";
        var bare = "<w:p><w:ins w:id=\"10\"><w:r><w:t>no attributes</w:t></w:r></w:ins><w:del w:id=\"11\" w:date=\"nonsense\"/></w:p>";
        var document = LayoutModel.Document(table + "<w:p/>" + numbering + bare + "<w:p/>");

        var scan = RevisionScanner.Scan(document);

        Assert.Contains(scan.Items, i => i.Support == RevisionSupport.UnsupportedCellChange && i.Kind == RevisionKind.Insert);
        Assert.Contains(scan.Items, i => i.Support == RevisionSupport.UnsupportedCellChange && i.Kind == RevisionKind.Delete);
        Assert.Equal(3, scan.Items.Count(i => i.Support == RevisionSupport.UnsupportedCellChange));
        Assert.Single(scan.Items, i => i.Support == RevisionSupport.UnsupportedRowOrCell);
        Assert.Single(scan.Items, i => i.Support == RevisionSupport.UnsupportedNumbering);
        Assert.Equal(1, Count(scan, RevisionKind.PropertyChange, RevisionTarget.TableGrid));
        Assert.Equal(1, Count(scan, RevisionKind.PropertyChange, RevisionTarget.TableRowExceptions));
        Assert.Equal(1, Count(scan, RevisionKind.PropertyChange, RevisionTarget.RowProperties));
        Assert.Equal(1, Count(scan, RevisionKind.PropertyChange, RevisionTarget.CellProperties));

        // A missing author is the empty string, a bad date is null, a bad id does not stop the scan.
        var plain = scan.Items.Where(i => i.Target == RevisionTarget.Content).ToList();
        Assert.True(plain.Count == 2, string.Join(",", scan.Items.Select(i => i.Target + ":" + i.Kind)));
        Assert.All(plain, i => Assert.Equal(string.Empty, i.Author));
        Assert.All(plain, i => Assert.Null(i.Date));
        Assert.DoesNotContain(string.Empty, scan.Authors);

        // A move with no range marker is unpaired; a moveTo without moveFrom too.
        var moves = LayoutModel.Document("<w:p>" + Stamped("moveFrom", Run("a"), 1) + Stamped("moveTo", Run("b"), 2) + "</w:p><w:p/>");
        Assert.All(RevisionScanner.Scan(moves).Items, i => Assert.Equal(RevisionSupport.UnpairedMove, i.Support));

        // Nesting far beyond the scanner's depth limit (the reader refuses more than 256 levels, so a model like this cannot come from a file) neither throws nor overflows the stack, and reports no text of the document.
        var deep = new StringBuilder("<w:p>");
        for (var i = 0; i < 120; i++)
        {
            deep.Append("<w:sdt><w:sdtContent>");
        }

        deep.Append(Stamped("ins", Run("deep")));
        for (var i = 0; i < 120; i++)
        {
            deep.Append("</w:sdtContent></w:sdt>");
        }

        deep.Append("</w:p><w:p/>");
        var deepScan = RevisionScanner.Scan(LayoutModel.Document(deep.ToString()));
        Assert.True(deepScan.Count <= 1);
    }

    [Fact]
    public void AScanOfManyRevisionsIsLinear()
    {
        var body = new StringBuilder();
        for (var i = 0; i < 20_000; i++)
        {
            body.Append("<w:p>").Append(Run("some text ")).Append(Stamped(i % 2 == 0 ? "ins" : "del", i % 2 == 0 ? Run("added") : "<w:r><w:delText>cut</w:delText></w:r>", i + 1)).Append("</w:p>");
        }

        var document = LayoutModel.Document(body.ToString() + "<w:p/>");
        _ = RevisionScanner.Scan(document);
        var clock = Stopwatch.StartNew();
        var scan = RevisionScanner.Scan(document);
        clock.Stop();

        Assert.Equal(20_000, scan.Count);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"The scan took {clock.ElapsedMilliseconds} ms.");

        // One paragraph with 20,000 revisions is linear as well.
        var one = new StringBuilder("<w:p>");
        for (var i = 0; i < 20_000; i++)
        {
            one.Append(Run("x")).Append(Stamped("ins", Run("y"), i + 1));
        }

        one.Append("</w:p><w:p/>");
        var big = LayoutModel.Document(one.ToString());
        clock.Restart();
        var bigScan = RevisionScanner.Scan(big);
        clock.Stop();
        Assert.Equal(20_000, bigScan.Count);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"The scan took {clock.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public void TheScanOfTheOldListIsEqualToTrackedChangesList()
    {
        using var file = DocxFile.Open(GeneratedRevisions.Build());
        var document = file.Model!;
        var scan = RevisionScanner.Scan(document);

        var old = TrackedChanges.List(document.Body).Select(r => (r.Kind, r.Id, r.Author ?? string.Empty, r.Change)).OrderBy(r => r.Kind).ThenBy(r => r.Id).ToList();
        var mine = scan.Items
            .Where(i => i.Story == StoryRef.Body && i.Position.Paragraph is var p && document.Body.Blocks.Contains(p))
            .Select(i => (i.Kind, i.Id, i.Author, i.Change))
            .OrderBy(r => r.Kind).ThenBy(r => r.Id).ToList();

        Assert.NotEmpty(old);
        Assert.Equal(old, mine);
    }

    private static string Range(string tag, int id, string? name = null) =>
        $"<w:{tag} w:id=\"{id}\"" + (name is null ? string.Empty : $" w:name=\"{name}\"") + "/>";

    private static List<RevisionItem> Moves(string body) =>
        [.. RevisionScanner.Scan(LayoutModel.Document(body + "<w:p/>")).Items.Where(i => i.Target == RevisionTarget.Content && i.Kind is RevisionKind.MoveFrom or RevisionKind.MoveTo)];

    [Fact]
    public void TwoWrappersInOneMoveRangePairWithTheOtherHalf()
    {
        var from = "<w:p>" + Range("moveFromRangeStart", 1, "m") + Stamped("moveFrom", Run("a"), 2) + Stamped("moveFrom", Run("b"), 3) + Range("moveFromRangeEnd", 1) + "</w:p>";
        var to = "<w:p>" + Range("moveToRangeStart", 4, "m") + Stamped("moveTo", Run("a"), 5) + Range("moveToRangeEnd", 4) + "</w:p>";

        var moves = Moves(from + to);

        Assert.Equal(3, moves.Count);
        Assert.All(moves, i => Assert.Equal(RevisionSupport.Supported, i.Support));
    }

    [Fact]
    public void AMoveRangeThatSpansParagraphsPairsEveryWrapperInIt()
    {
        var from = "<w:p>" + Range("moveFromRangeStart", 1, "m") + Stamped("moveFrom", Run("a"), 2) + "</w:p>"
            + "<w:p>" + Stamped("moveFrom", Run("b"), 3) + Range("moveFromRangeEnd", 1) + "</w:p>";
        var to = "<w:p>" + Range("moveToRangeStart", 4, "m") + Stamped("moveTo", Run("a"), 5) + "</w:p>"
            + "<w:p>" + Stamped("moveTo", Run("b"), 6) + Range("moveToRangeEnd", 4) + "</w:p>";

        var moves = Moves(from + to);

        Assert.Equal(4, moves.Count);
        Assert.All(moves, i => Assert.Equal(RevisionSupport.Supported, i.Support));
    }

    [Fact]
    public void AMoveHalfWithNoOtherHalfOrOutsideItsRangeStaysUnpaired()
    {
        // Two ranges with different names, and a wrapper after its range ended.
        var body = "<w:p>" + Range("moveFromRangeStart", 1, "x") + Stamped("moveFrom", Run("a"), 2) + Range("moveFromRangeEnd", 1) + Stamped("moveFrom", Run("late"), 3) + "</w:p>"
            + "<w:p>" + Range("moveToRangeStart", 4, "y") + Stamped("moveTo", Run("b"), 5) + Range("moveToRangeEnd", 4) + "</w:p>";

        var moves = Moves(body);

        Assert.Equal(3, moves.Count);
        Assert.All(moves, i => Assert.Equal(RevisionSupport.UnpairedMove, i.Support));
    }

    private static string FixtureBody(string name)
    {
        var path = Path.Combine(Raffica.TestSupport.TestData.Root, "tests", "Raffica.Write.Tests", "TestData", "Word46a", name + ".xml");
        var step = XDocument.Load(path).Descendants("step").First(s => (string?)s.Attribute("name") == "tracked");
        return string.Concat(step.Element(XName.Get("body", W))!.Nodes().Select(n => n.ToString()));
    }

    [Theory]
    [InlineData("mark-delete-before-table-crafted", RevisionSupport.UnsupportedMarkBeforeTable)]
    [InlineData("last-mark-delete-crafted", RevisionSupport.UnsupportedMarkAtBodyEnd)]
    [InlineData("last-mark-insert-crafted", RevisionSupport.UnsupportedMarkAtBodyEnd)]
    [InlineData("two-first-mark-delete-crafted", RevisionSupport.Supported)]
    [InlineData("two-first-mark-insert-crafted", RevisionSupport.Supported)]
    [InlineData("mark-insert-in-heading", RevisionSupport.Supported)]
    public void TheMarksOfTheWordFixturesAreJudgedWhereTheScanIs(string fixture, RevisionSupport expected)
    {
        var document = LayoutModel.Document(FixtureBody(fixture));
        var item = Assert.Single(RevisionScanner.Scan(document).Items, i => i.Target == RevisionTarget.ParagraphMark);
        Assert.Equal(expected, item.Support);
    }

    [Fact]
    public void OnlyADeletedMarkInFrontOfATableAndOnlyTheLastBodyMarkAreSpecial()
    {
        var table = "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"1000\"/></w:tblGrid><w:tr><w:tc><w:tcPr/>{0}</w:tc></w:tr></w:tbl>";
        string Marked(string tag) => $"<w:p><w:pPr><w:rPr>{Mark(tag)}</w:rPr></w:pPr>" + Run("x") + "</w:p>";

        // An inserted mark before a table, a deleted mark before a paragraph, a moved-away mark before a table (Word reads it as a deletion).
        Assert.Equal(RevisionSupport.Supported, Support(Marked("ins") + string.Format(System.Globalization.CultureInfo.InvariantCulture, table, "<w:p/>") + "<w:p/>"));
        Assert.Equal(RevisionSupport.Supported, Support(Marked("del") + "<w:p/>"));
        Assert.Equal(RevisionSupport.UnsupportedMarkBeforeTable, Support(Marked("moveFrom") + string.Format(System.Globalization.CultureInfo.InvariantCulture, table, "<w:p/>") + "<w:p/>"));

        // The last paragraph of a cell, of a content control or of a note is not the end of the body.
        Assert.Equal(RevisionSupport.Supported, Support(string.Format(System.Globalization.CultureInfo.InvariantCulture, table, Marked("ins")) + "<w:p/>"));
        Assert.Equal(RevisionSupport.Supported, Support("<w:sdt><w:sdtContent>" + Marked("del") + "</w:sdtContent></w:sdt><w:p/>"));

        // A moved mark at the end of the body is the body's last mark too; a property change on it is not a mark revision.
        Assert.Equal(RevisionSupport.UnsupportedMarkAtBodyEnd, Support("<w:p/>" + Marked("moveTo")));
        Assert.Equal(RevisionSupport.Supported, Support("<w:p/><w:p><w:pPr>" + Stamped("pPrChange", "<w:pPr/>") + "</w:pPr></w:p>", RevisionTarget.ParagraphProperties));
    }

    private static RevisionSupport Support(string body, RevisionTarget target = RevisionTarget.ParagraphMark) =>
        Assert.Single(RevisionScanner.Scan(LayoutModel.Document(body)).Items, i => i.Target == target).Support;
}
