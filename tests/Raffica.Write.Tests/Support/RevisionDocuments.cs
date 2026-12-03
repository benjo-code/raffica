using System.Text;

namespace Raffica.Write.Tests.Support;

/// <summary>
/// Generated body XML with tracked changes for the oracle gate and the Word check (milestone 4.6a): tables that go in every position, and marks, moves, controls and links. The ids are counted on, so every revision of a call has its own.
/// </summary>
internal static class RevisionDocuments
{
    public const string Date = "2026-03-02T09:00:00Z";
    private static int s_id;

    private static string Mark(string tag, string who) => $"<w:{tag} w:id=\"{Interlocked.Increment(ref s_id)}\" w:author=\"{who}\" w:date=\"{Date}\"/>";

    public static string Run(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string Ins(string who, string text) => $"<w:ins w:id=\"{Interlocked.Increment(ref s_id)}\" w:author=\"{who}\" w:date=\"{Date}\">{Run(text)}</w:ins>";

    private static string Del(string who, string text) =>
        $"<w:del w:id=\"{Interlocked.Increment(ref s_id)}\" w:author=\"{who}\" w:date=\"{Date}\"><w:r><w:delText xml:space=\"preserve\">{text}</w:delText></w:r></w:del>";

    // A deletion by one author inside an insertion by another (each wrapper has its own id).
    private static string DeletedInInserted(string inserter, string deleter, string text) =>
        $"<w:ins w:id=\"{Interlocked.Increment(ref s_id)}\" w:author=\"{inserter}\" w:date=\"{Date}\"><w:del w:id=\"{Interlocked.Increment(ref s_id)}\" w:author=\"{deleter}\" w:date=\"{Date}\"><w:r><w:delText>{text}</w:delText></w:r></w:del></w:ins>";

    // One half of a move: a range start and end that share ONE id (the id of the range, as Word writes it) around a wrapper with an id of its own.
    private static string MoveHalf(string kind, string name, string who, string content)
    {
        var range = Interlocked.Increment(ref s_id);
        var wrapper = Interlocked.Increment(ref s_id);
        return $"<w:{kind}RangeStart w:id=\"{range}\" w:name=\"{name}\"/><w:{kind} w:id=\"{wrapper}\" w:author=\"{who}\" w:date=\"{Date}\">{content}</w:{kind}><w:{kind}RangeEnd w:id=\"{range}\"/>";
    }

    public static string P(string inner, string? mark = null) => "<w:p>" + (mark is null ? string.Empty : $"<w:pPr><w:rPr>{mark}</w:rPr></w:pPr>") + inner + "</w:p>";

    private static string Row(string? rowMark, params string[] cells) =>
        "<w:tr>" + (rowMark is null ? string.Empty : $"<w:trPr>{rowMark}</w:trPr>") + string.Concat(cells.Select(c => "<w:tc><w:tcPr><w:tcW w:w=\"2400\" w:type=\"dxa\"/></w:tcPr>" + c + "</w:tc>")) + "</w:tr>";

    private static string Table(params string[] rows) => "<w:tbl><w:tblPr><w:tblW w:w=\"0\" w:type=\"auto\"/></w:tblPr><w:tblGrid><w:gridCol w:w=\"2400\"/><w:gridCol w:w=\"2400\"/></w:tblGrid>" + string.Concat(rows) + "</w:tbl>";

    private static string DeletedRow(string who, string text) =>
        Row(Mark("del", who), P(Del(who, text), Mark("del", who)), P(Del(who, text + " two"), Mark("del", who)));

    private static string InsertedRow(string who, string text) =>
        Row(Mark("ins", who), P(Ins(who, text), Mark("ins", who)), P(Ins(who, text + " two"), Mark("ins", who)));

    private static string Plain(string text) => Row(null, P(Run(text)), P(Run(text + " two")));

    // Tables that go, in every position: a whole table of deleted rows (accepted away), one of inserted rows (rejected away), a table that loses the rows between others, a nested table that goes from between two others
    // (two tables would be side by side), a deleted table whose rows carried a bookmark and a comment anchor, and one that is first and last in its cell.
    public static string Tables(bool forWord = false)
    {
        var body = new StringBuilder();
        body.Append(P(Run("Start of the document.")));
        body.Append(Table(DeletedRow("Ann", "first table row"), DeletedRow("Ann", "second table row")));
        body.Append(P(Run("Between the tables.")));
        body.Append(Table(Plain("kept one"), DeletedRow("Bob", "removed in the middle"), InsertedRow("Ann", "inserted row"), Plain("kept two")));
        body.Append(P(Run("After the second table ") + Ins("Bob", "and an insertion")));
        body.Append(Table(InsertedRow("Bob", "new table row"), InsertedRow("Ann", "another new row")));
        body.Append(P(Run("Before the anchors.")));
        body.Append(Table(Row(Mark("del", "Ann"), P("<w:bookmarkStart w:id=\"501\" w:name=\"gone\"/>" + Del("Ann", "anchored") + "<w:bookmarkEnd w:id=\"501\"/>" + (forWord ? string.Empty : "<w:commentRangeEnd w:id=\"7\"/><w:r><w:commentReference w:id=\"7\"/></w:r>"), Mark("del", "Ann")), P(Run("x")))));
        body.Append(P((forWord ? string.Empty : "<w:commentRangeStart w:id=\"7\"/>") + Run("A comment starts here and ends in the table above.")));
        // Word reads tables side by side as one: for a file Word opens, a paragraph stands between them.
        var between = forWord ? P(Run("between")) : string.Empty;
        var nested = Table(Plain("inner one")) + between + Table(DeletedRow("Bob", "inner deleted")) + between + Table(Plain("inner three"));
        body.Append(Table(Row(null, P(Run("outer cell")) + nested + P(Run("cell end")), P(Run("side"))), Row(Mark("del", "Bob"), P(Del("Bob", "outer deleted"), Mark("del", "Bob")), P(Run("tail")))));
        body.Append(Table(Row(null, Table(DeletedRow("Ann", "only a table in a cell")) + P(Run("cell end")), P(Run("x")))));
        body.Append(P(Del("Ann", "A deleted paragraph before a table. "), Mark("del", "Ann")));
        body.Append(Table(Plain("last table")));
        body.Append(P(Run("End of the document.")));
        return body.ToString();
    }

    // Marks and content in paragraphs: a chain of deleted marks, inserted marks, deletion inside insertion, a move pair and a moved-away paragraph mark, a content control with revisions, a link with a deleted word.
    public static string Inline()
    {
        var body = new StringBuilder();
        body.Append(P(Run("Opening line.")));
        body.Append(P(Run("one ") + Del("Ann", "deleted ") + Ins("Bob", "inserted"), Mark("del", "Ann")));
        body.Append(P(Del("Ann", "a whole deleted paragraph "), Mark("del", "Ann")));
        body.Append(P(Run("two joined ") + Ins("Ann", "new part"), Mark("del", "Bob")));
        body.Append(P(Run("the last of the chain.")));
        body.Append(P(Ins("Ann", "A freshly inserted paragraph."), Mark("ins", "Ann")));
        body.Append(P(Ins("Bob", "Inserted with ") + DeletedInInserted("Ann", "Bob", "deleted inside")));
        body.Append(P(Run("Move source: ") + MoveHalf("moveFrom", "move1", "Ann", Run("travelling words")) + Run(" and the rest.")));
        body.Append(P(MoveHalf("moveTo", "move1", "Ann", Run("travelling words")) + Run(" arrived here.")));
        body.Append(P(Run("Moved away paragraph."), Mark("moveFrom", "Bob")));
        body.Append(P(Run("Moved in paragraph."), Mark("moveTo", "Bob")));
        body.Append("<w:sdt><w:sdtPr><w:alias w:val=\"c\"/></w:sdtPr><w:sdtContent>" + P(Run("control ") + Del("Bob", "gone ") + Ins("Ann", "added"), Mark("del", "Ann")) + P(Run("second in control")) + "</w:sdtContent></w:sdt>");
        body.Append(P(Run("Link ") + "<w:hyperlink w:anchor=\"top\">" + Run("click ") + Del("Ann", "this ") + Ins("Bob", "here") + "</w:hyperlink>" + Run(" end.")));
        body.Append(P(Run("Final paragraph ") + Ins("Cleo", "with insert") + Del("Cleo", " and delete")));
        return body.ToString();
    }

    /// <summary>The parts of a document whose notes, header and footer hold revisions (the XML of each part, <c>xmlns:w</c> declared by the caller of <see cref="DocxBuilder.WithStories"/>).</summary>
    public sealed record StoryParts(string Body, string Header, string Footer, string Footnotes, string Endnotes);

    private static string NoteRef(string tag, int id) => $"<w:r><w:{tag}Reference w:id=\"{id}\"/></w:r>";

    private static string NoteMark(string tag) => $"<w:r><w:{tag}Ref/></w:r>";

    private static string DeletedWithRef(string who, string text, string tag, int id) =>
        $"<w:del w:id=\"{Interlocked.Increment(ref s_id)}\" w:author=\"{who}\" w:date=\"{Date}\"><w:r><w:delText xml:space=\"preserve\">{text}</w:delText></w:r>{NoteRef(tag, id)}</w:del>";

    private static string InsertedWithRef(string who, string text, string tag, int id) =>
        $"<w:ins w:id=\"{Interlocked.Increment(ref s_id)}\" w:author=\"{who}\" w:date=\"{Date}\">{Run(text)}{NoteRef(tag, id)}</w:ins>";

    // A document with a revision in a header, a footer, a footnote and an endnote: insertions, deletions, a deleted and an inserted paragraph mark in each, and notes whose reference is in kept text (note 1),
    // in deleted text (note 2) and in inserted text (note 3), so that accepting or rejecting changes which notes are shown. The notes of a deleted reference stay in the package until the text goes.
    public static StoryParts Stories()
    {
        var body = P(Run("Body text with a footnote") + NoteRef("footnote", 1) + Run(" and an endnote") + NoteRef("endnote", 1) + Run("."))
            + P(Run("A deleted reference ") + DeletedWithRef("Ann", "to a footnote", "footnote", 2) + Run(" and ") + DeletedWithRef("Bob", "to an endnote", "endnote", 2) + Run(" ends here."))
            + P(Run("An inserted reference ") + InsertedWithRef("Ann", "to a footnote", "footnote", 3) + Run(" and ") + InsertedWithRef("Cleo", "to an endnote", "endnote", 3) + Run(" ends here."))
            + P(Run("Last body paragraph."))
            + "<w:sectPr><w:headerReference w:type=\"default\" r:id=\"rIdHdr\"/><w:footerReference w:type=\"default\" r:id=\"rIdFtr\"/></w:sectPr>";

        var header = P(Run("Header: ") + Ins("Ann", "inserted in the header ") + Del("Bob", "deleted in the header"))
            + P(Run("header joined ") + Del("Cleo", "gone "), Mark("del", "Ann"))
            + P(Run("header second"))
            + P(Ins("Bob", "an inserted header line"), Mark("ins", "Bob"))
            + P(Run("header tail"));
        var footer = P(Run("Footer: ") + Del("Ann", "deleted in the footer ") + Ins("Bob", "inserted in the footer"))
            + P(Del("Cleo", "a deleted footer line"), Mark("del", "Cleo"))
            + P(Run("footer tail") + Ins("Ann", " added"));

        string Note(string tag, int id, string content) => $"<w:{tag} w:id=\"{id}\">{content}</w:{tag}>";
        var footnotes = "<w:footnote w:type=\"separator\" w:id=\"-1\"><w:p><w:r><w:separator/></w:r></w:p></w:footnote><w:footnote w:type=\"continuationSeparator\" w:id=\"0\"><w:p><w:r><w:continuationSeparator/></w:r></w:p></w:footnote>"
            + Note("footnote", 1, P(NoteMark("footnote") + Run(" Footnote one ") + Ins("Ann", "with an insertion") + Del("Bob", " and a deletion")))
            + Note("footnote", 2, P(NoteMark("footnote") + Run(" Note of deleted text ") + Del("Cleo", "gone "), Mark("del", "Ann")) + P(Run("second paragraph of note two")))
            + Note("footnote", 3, P(NoteMark("footnote") + Ins("Ann", " note of inserted text"), Mark("ins", "Bob")) + P(Run("second paragraph of note three")));
        var endnotes = "<w:endnote w:type=\"separator\" w:id=\"-1\"><w:p><w:r><w:separator/></w:r></w:p></w:endnote><w:endnote w:type=\"continuationSeparator\" w:id=\"0\"><w:p><w:r><w:continuationSeparator/></w:r></w:p></w:endnote>"
            + Note("endnote", 1, P(NoteMark("endnote") + Del("Ann", " deleted in endnote one") + Ins("Bob", " inserted in endnote one")))
            + Note("endnote", 2, P(NoteMark("endnote") + Run(" Endnote two ") + Del("Bob", "gone"), Mark("del", "Cleo")) + P(Run("second paragraph of endnote two")))
            + Note("endnote", 3, P(NoteMark("endnote") + Ins("Cleo", " endnote of inserted text")));
        return new StoryParts(body, header, footer, footnotes, endnotes);
    }
}
