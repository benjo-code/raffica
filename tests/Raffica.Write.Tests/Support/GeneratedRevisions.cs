using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Raffica.Write.Tests.Support;

/// <summary>
/// The corpus file <c>generated-revisions</c> (milestone 4.6a): a made-up document of 40 body paragraphs, a table and a footnote with every kind of tracked change Write reads, by three
/// made-up authors. The bytes depend on nothing but this code: the text comes from a <see cref="Random"/> seeded with an FNV-1a hash (never <c>GetHashCode</c>), the dates are fixed, the zip
/// entries are stored (not compressed) with a fixed time stamp. The shapes are the ones Word writes itself (<c>TestData/Word46a</c>, <c>Docs/write-word-check.md</c>, "Tracked changes (milestone 4.6a)"): no
/// revision on the paragraph mark of the last body paragraph and no deleted mark right before the table.
/// </summary>
internal static class GeneratedRevisions
{
    public const string Seed = "generated-revisions";

    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static readonly string[] Words =
    [
        "river", "lantern", "orchard", "copper", "harbour", "meadow", "violet", "granite", "compass", "ember", "willow", "ribbon",
        "thunder", "pebble", "saddle", "market", "silver", "winter", "garden", "anchor", "marble", "feather", "candle", "bridge",
    ];

    private static readonly (string Name, string Date)[] Authors =
    [
        ("Ada Reviewer", "2026-03-02T09:00:00Z"),
        ("Ben Editor", "2026-03-03T10:30:00Z"),
        ("Cleo Author", "2026-03-04T15:45:00Z"),
    ];

    /// <summary>The same bytes on every call.</summary>
    public static byte[] Build()
    {
        var content = new Content();
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", ContentTypes);
            Add(zip, "_rels/.rels", RootRelationships);
            Add(zip, "word/document.xml", content.Document());
            Add(zip, "word/_rels/document.xml.rels", DocumentRelationships);
            Add(zip, "word/styles.xml", Styles);
            Add(zip, "word/settings.xml", Settings);
            Add(zip, "word/footnotes.xml", content.Footnotes());
        }

        return stream.ToArray();
    }

    /// <summary>The FNV-1a hash of <paramref name="text"/> over its UTF-16 code units.</summary>
    internal static uint Fnv1a(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text)
        {
            hash = unchecked((hash ^ c) * 16777619u);
        }

        return hash;
    }

    private static void Add(ZipArchive zip, string name, string xml)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
        entry.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var output = entry.Open();
        output.Write(new UTF8Encoding(false).GetBytes(xml));
    }

    private const string Header = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";

    private const string ContentTypes = Header
        + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
        + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
        + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
        + "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>"
        + "<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/>"
        + "<Override PartName=\"/word/settings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml\"/>"
        + "<Override PartName=\"/word/footnotes.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml\"/>"
        + "</Types>";

    private const string RootRelationships = Header
        + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>"
        + "</Relationships>";

    private const string DocumentRelationships = Header
        + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>"
        + "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings\" Target=\"settings.xml\"/>"
        + "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/footnotes\" Target=\"footnotes.xml\"/>"
        + "<Relationship Id=\"rId4\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink\" Target=\"https://example.org/revisions\" TargetMode=\"External\"/>"
        + "</Relationships>";

    private const string Settings = Header
        + "<w:settings xmlns:w=\"" + W + "\"><w:footnotePr><w:footnote w:id=\"-1\"/><w:footnote w:id=\"0\"/></w:footnotePr></w:settings>";

    private const string Styles = Header
        + "<w:styles xmlns:w=\"" + W + "\">"
        + "<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Carlito\" w:hAnsi=\"Carlito\" w:cs=\"Carlito\"/><w:sz w:val=\"22\"/><w:szCs w:val=\"22\"/></w:rPr></w:rPrDefault>"
        + "<w:pPrDefault><w:pPr><w:spacing w:after=\"120\" w:line=\"264\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>"
        + "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:qFormat/></w:style>"
        + "<w:style w:type=\"character\" w:default=\"1\" w:styleId=\"DefaultParagraphFont\"><w:name w:val=\"Default Paragraph Font\"/><w:uiPriority w:val=\"1\"/><w:semiHidden/></w:style>"
        + "<w:style w:type=\"character\" w:styleId=\"Hyperlink\"><w:name w:val=\"Hyperlink\"/><w:basedOn w:val=\"DefaultParagraphFont\"/><w:rPr><w:color w:val=\"0563C1\"/><w:u w:val=\"single\"/></w:rPr></w:style>"
        + "<w:style w:type=\"character\" w:styleId=\"FootnoteReference\"><w:name w:val=\"footnote reference\"/><w:basedOn w:val=\"DefaultParagraphFont\"/><w:rPr><w:vertAlign w:val=\"superscript\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"FootnoteText\"><w:name w:val=\"footnote text\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"0\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr><w:rPr><w:sz w:val=\"20\"/></w:rPr></w:style>"
        + "</w:styles>";

    /// <summary>Builds the body text and the footnote part; one counter gives every revision a unique id.</summary>
    private sealed class Content
    {
        private readonly Random _random = new(unchecked((int)Fnv1a(Seed)));
        private int _id;

        private int Next() => _id++;

        private string Sentence(int words)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < words; i++)
            {
                builder.Append(i == 0 ? string.Empty : " ").Append(Words[_random.Next(Words.Length)]);
            }

            return builder.ToString();
        }

        private static string Attributes(int author) =>
            string.Create(CultureInfo.InvariantCulture, $" w:author=\"{Authors[author].Name}\" w:date=\"{Authors[author].Date}\"");

        private string Mark(string kind, int author) => string.Create(CultureInfo.InvariantCulture, $"<w:{kind} w:id=\"{Next()}\"{Attributes(author)}/>");

        private static string Run(string text, string properties = "") =>
            "<w:r>" + (properties.Length == 0 ? string.Empty : "<w:rPr>" + properties + "</w:rPr>") + "<w:t xml:space=\"preserve\">" + text + "</w:t></w:r>";

        private static string DeletedRun(string text) => "<w:r><w:delText xml:space=\"preserve\">" + text + "</w:delText></w:r>";

        private string Inserted(string text, int author) =>
            string.Create(CultureInfo.InvariantCulture, $"<w:ins w:id=\"{Next()}\"{Attributes(author)}>") + Run(text) + "</w:ins>";

        private string Deleted(string text, int author) =>
            string.Create(CultureInfo.InvariantCulture, $"<w:del w:id=\"{Next()}\"{Attributes(author)}>") + DeletedRun(text) + "</w:del>";

        private static string Paragraph(string content, string properties = "") =>
            "<w:p>" + (properties.Length == 0 ? string.Empty : "<w:pPr>" + properties + "</w:pPr>") + content + "</w:p>";

        private string Plain() => Paragraph(Run(Sentence(12) + "."));

        private string MoveFrom(string name, string text, int author)
        {
            var range = Next();
            return string.Create(CultureInfo.InvariantCulture, $"<w:moveFromRangeStart w:id=\"{range}\"{Attributes(author)} w:name=\"{name}\"/>")
                + string.Create(CultureInfo.InvariantCulture, $"<w:moveFrom w:id=\"{Next()}\"{Attributes(author)}>") + DeletedRunAsMove(text) + "</w:moveFrom>"
                + string.Create(CultureInfo.InvariantCulture, $"<w:moveFromRangeEnd w:id=\"{range}\"/>");
        }

        private string MoveTo(string name, string text, int author)
        {
            var range = Next();
            return string.Create(CultureInfo.InvariantCulture, $"<w:moveToRangeStart w:id=\"{range}\"{Attributes(author)} w:name=\"{name}\"/>")
                + string.Create(CultureInfo.InvariantCulture, $"<w:moveTo w:id=\"{Next()}\"{Attributes(author)}>") + Run(text) + "</w:moveTo>"
                + string.Create(CultureInfo.InvariantCulture, $"<w:moveToRangeEnd w:id=\"{range}\"/>");
        }

        // Word keeps the moved text in w:t inside w:moveFrom (it is not a w:del).
        private static string DeletedRunAsMove(string text) => Run(text);

        public string Document()
        {
            var body = new StringBuilder();
            var movedWords = Sentence(3);
            var unpairedWords = Sentence(3);
            for (var n = 1; n <= 40; n++)
            {
                body.Append(n switch
                {
                    3 => Paragraph(Run(Sentence(5) + " ") + Inserted(Sentence(3), 0) + Run(" " + Sentence(5) + ".")),
                    5 => Paragraph(Run(Sentence(5) + " ") + Deleted(Sentence(3), 1) + Run(" " + Sentence(5) + ".")),
                    7 => Paragraph(Run(Sentence(4) + " ") + Deleted(Sentence(2), 2) + Inserted(Sentence(2), 2) + Run(" " + Sentence(4) + ".")),
                    9 => Paragraph(MoveFrom("move1", movedWords, 0) + Run(" " + Sentence(8) + ".")),
                    14 => Paragraph(Run(Sentence(8) + "."), Rpr(Mark("ins", 1))),
                    16 => Paragraph(Run(Sentence(8) + "."), Rpr(Mark("del", 2))),
                    18 => Paragraph(Run(Sentence(4) + " ") + MoveTo("move1", movedWords, 0) + Run(" " + Sentence(4) + ".")),
                    20 => Paragraph(Run(Sentence(4) + " ") + Run(Sentence(3), "<w:b/>" + RunChange(1, string.Empty)) + Run(" " + Sentence(4) + ".")),
                    22 => Paragraph(Run(Sentence(12) + "."), "<w:jc w:val=\"right\"/>" + string.Create(CultureInfo.InvariantCulture, $"<w:pPrChange w:id=\"{Next()}\"{Attributes(2)}><w:pPr><w:jc w:val=\"left\"/></w:pPr></w:pPrChange>")),
                    24 => Paragraph(MoveFrom("move2", unpairedWords, 1) + Run(" " + Sentence(8) + ".")),
                    26 => Paragraph(Run(Sentence(3) + " ") + "<w:hyperlink r:id=\"rId4\" w:history=\"1\">" + Run(Sentence(2) + " ", "<w:rStyle w:val=\"Hyperlink\"/>")
                        + Inserted(Sentence(1), 0).Replace("<w:r>", "<w:r><w:rPr><w:rStyle w:val=\"Hyperlink\"/></w:rPr>", StringComparison.Ordinal)
                        + Deleted(Sentence(1), 1).Replace("<w:r>", "<w:r><w:rPr><w:rStyle w:val=\"Hyperlink\"/></w:rPr>", StringComparison.Ordinal)
                        + "</w:hyperlink>" + Run(" " + Sentence(3) + ".")),
                    28 => Paragraph(Run(Sentence(6)) + "<w:r><w:rPr><w:rStyle w:val=\"FootnoteReference\"/></w:rPr><w:footnoteReference w:id=\"1\"/></w:r>" + Run(" " + Sentence(4) + ".")),
                    30 => Plain() + Table(),
                    _ => Plain(),
                });
            }

            return Header + "<w:document xmlns:w=\"" + W + "\" xmlns:r=\"" + R + "\"><w:body>" + body
                + "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1417\" w:right=\"1417\" w:bottom=\"1134\" w:left=\"1417\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr>"
                + "</w:body></w:document>";
        }

        private static string Rpr(string inner) => "<w:rPr>" + inner + "</w:rPr>";

        private string RunChange(int author, string oldProperties) =>
            string.Create(CultureInfo.InvariantCulture, $"<w:rPrChange w:id=\"{Next()}\"{Attributes(author)}><w:rPr>") + oldProperties + "</w:rPr></w:rPrChange>";

        private static string Cell(string paragraph) => "<w:tc><w:tcPr><w:tcW w:w=\"4536\" w:type=\"dxa\"/></w:tcPr>" + paragraph + "</w:tc>";

        private string Table()
        {
            var rows = new StringBuilder();

            // Row 1: plain row with an insertion and a deletion in its cells.
            rows.Append("<w:tr>")
                .Append(Cell(Paragraph(Run(Sentence(2) + " ") + Inserted(Sentence(2), 1))))
                .Append(Cell(Paragraph(Run(Sentence(2) + " ") + Deleted(Sentence(2), 2))))
                .Append("</w:tr>");

            // Row 2: an inserted row (the row mark and the mark of every cell paragraph).
            rows.Append("<w:tr><w:trPr>").Append(Mark("ins", 0)).Append("</w:trPr>")
                .Append(Cell(Paragraph(Inserted(Sentence(2), 0), Rpr(Mark("ins", 0)))))
                .Append(Cell(Paragraph(Inserted(Sentence(2), 0), Rpr(Mark("ins", 0)))))
                .Append("</w:tr>");

            // Row 3: a deleted row.
            rows.Append("<w:tr><w:trPr>").Append(Mark("del", 1)).Append("</w:trPr>")
                .Append(Cell(Paragraph(Deleted(Sentence(2), 1), Rpr(Mark("del", 1)))))
                .Append(Cell(Paragraph(Deleted(Sentence(2), 1), Rpr(Mark("del", 1)))))
                .Append("</w:tr>");

            // Row 4: plain.
            rows.Append("<w:tr>")
                .Append(Cell(Paragraph(Run(Sentence(2)))))
                .Append(Cell(Paragraph(Run(Sentence(2)))))
                .Append("</w:tr>");

            return "<w:tbl><w:tblPr><w:tblW w:w=\"0\" w:type=\"auto\"/><w:tblLayout w:type=\"fixed\"/>"
                + string.Create(CultureInfo.InvariantCulture, $"<w:tblPrChange w:id=\"{Next()}\"{Attributes(2)}><w:tblPr><w:tblW w:w=\"0\" w:type=\"nil\"/><w:tblLayout w:type=\"fixed\"/></w:tblPr></w:tblPrChange>")
                + "</w:tblPr><w:tblGrid><w:gridCol w:w=\"4536\"/><w:gridCol w:w=\"4536\"/></w:tblGrid>" + rows + "</w:tbl>";
        }

        public string Footnotes() =>
            Header + "<w:footnotes xmlns:w=\"" + W + "\">"
            + "<w:footnote w:type=\"separator\" w:id=\"-1\"><w:p><w:r><w:separator/></w:r></w:p></w:footnote>"
            + "<w:footnote w:type=\"continuationSeparator\" w:id=\"0\"><w:p><w:r><w:continuationSeparator/></w:r></w:p></w:footnote>"
            + "<w:footnote w:id=\"1\"><w:p><w:pPr><w:pStyle w:val=\"FootnoteText\"/></w:pPr><w:r><w:rPr><w:rStyle w:val=\"FootnoteReference\"/></w:rPr><w:footnoteRef/></w:r>"
            + Run(" " + Sentence(4) + " ") + Inserted(Sentence(2), 1) + Run(".") + "</w:p></w:footnote></w:footnotes>";
    }
}
