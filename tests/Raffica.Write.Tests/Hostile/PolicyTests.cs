using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Xml.Linq;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Hostile;

/// <summary>
/// The policy of milestone 4.8, pinned: a document never makes Write fetch, run or start anything. External relationships are kept and never followed, an alternative-format chunk and a sub-document are kept and
/// never resolved, a field that reaches outside keeps its stored result, a macro part, an OLE object and an ActiveX control stay bytes. How strong each assertion is is said at the test. The matching source guard is
/// <c>ProjectGuardTests.NoWriteProjectCreatesNetworkOrProcessTypes</c>, and the launch seam of the page view (<c>LinkLauncher</c>) is checked in the app tests (<c>PolicyLaunchTests</c>).
/// </summary>
public sealed class PolicyTests
{
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private const string RelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string TypesNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string Ms = "http://schemas.microsoft.com/office/2006/relationships/";

    public static TheoryData<string, bool> ExternalKinds() => new()
    {
        { "hyperlink", false },
        { "image", false },
        { "attachedTemplate", false },
        { "subDocument", false },
        { "oleObject", false },
        { "frame", false },
        { "hyperlink", true },
        { "image", true },
        { "attachedTemplate", true },
        { "subDocument", true },
        { "oleObject", true },
        { "frame", true },
    };

    public static TheoryData<string> OutsideFields() => new()
    {
        "INCLUDETEXT", "INCLUDEPICTURE", "LINK", "DDE", "DDEAUTO", "MACROBUTTON", "AUTOTEXT", "DATABASE", "IMPORT",
    };

    // Adds relationships to the main part's relationships part (made when absent) and content types, and entries, to a package.
    private static void Patch(string path, IEnumerable<XElement> relationships, IEnumerable<XElement>? contentTypes = null, params (string Name, byte[] Data)[] entries)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        const string RelsName = "word/_rels/document.xml.rels";
        XDocument rels;
        var existing = archive.GetEntry(RelsName);
        if (existing is null)
        {
            rels = new XDocument(new XElement(XName.Get("Relationships", RelNs)));
        }
        else
        {
            using (var input = existing.Open())
            {
                rels = XDocument.Load(input);
            }

            existing.Delete();
        }

        rels.Root!.Add(relationships);
        using (var output = archive.CreateEntry(RelsName).Open())
        {
            rels.Save(output);
        }

        if (contentTypes is not null)
        {
            var typesEntry = archive.GetEntry("[Content_Types].xml")!;
            XDocument types;
            using (var input = typesEntry.Open())
            {
                types = XDocument.Load(input);
            }

            typesEntry.Delete();
            types.Root!.Add(contentTypes);
            using var output = archive.CreateEntry("[Content_Types].xml").Open();
            types.Save(output);
        }

        foreach (var (name, data) in entries)
        {
            archive.GetEntry(name)?.Delete();
            using var stream = archive.CreateEntry(name).Open();
            stream.Write(data);
        }
    }

    private static XElement Relationship(string id, string type, string target, bool external) =>
        new(XName.Get("Relationship", RelNs), new XAttribute("Id", id), new XAttribute("Type", type), new XAttribute("Target", target), external ? new XAttribute("TargetMode", "External") : null!);

    private static XElement Default(string extension, string type) => new(XName.Get("Default", TypesNs), new XAttribute("Extension", extension), new XAttribute("ContentType", type));

    private static XElement Override(string part, string type) => new(XName.Get("Override", TypesNs), new XAttribute("PartName", part), new XAttribute("ContentType", type));

    private static string[] Rels(string file) => [.. XDocument.Load(new MemoryStream(PartComparer.ReadPart(file, "word/_rels/document.xml.rels")))
        .Root!.Elements().Select(e => string.Join('|', e.Attributes().OrderBy(a => a.Name.ToString(), StringComparer.Ordinal).Select(a => a.Name + "=" + a.Value))).Order(StringComparer.Ordinal)];

    private static void AssertPartsKept(string original, string saved, params string[] mayChange)
    {
        var diff = PartComparer.Diff(original, saved);
        Assert.Empty(diff.Added);
        Assert.Empty(diff.Removed);
        Assert.All(diff.Changed, name => Assert.Contains(name, mayChange));
    }

    // A temporary file with an old last-access time, and the means to see whether anything touched it. On Windows (and on file systems mounted noatime or relatime) the last-access time is not reliably updated:
    // this is a weak signal and the strong one for the network is the listener, see the test.
    private static (string Path, DateTime Stamp) Bait(TempFolder folder)
    {
        var path = folder.File("bait.txt");
        File.WriteAllText(path, "bait");
        var stamp = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        File.SetLastAccessTimeUtc(path, stamp);
        return (path, stamp);
    }

    /// <summary>
    /// A relationship with <c>TargetMode="External"</c> of every kind that can pull something in is kept as it is and followed by nothing: open, edit and save. Strength: a TCP listener on the loopback (a connect would show
    /// as a pending connection, strong for a network fetch); for the file URI the last-access time of a temp file is unchanged (weak: it is only reliable where the file system keeps access times).
    /// </summary>
    [Theory]
    [MemberData(nameof(ExternalKinds))]
    public async Task ExternalRelationshipsOfEveryKindAreNeverFollowed(string kind, bool fileTarget)
    {
        using var folder = new TempFolder();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var (bait, stamp) = Bait(folder);
        var address = fileTarget ? new Uri(bait).AbsoluteUri : $"http://127.0.0.1:{port}/policy";

        var path = folder.File("external.docx");
        DocxBuilder.Simple(path);
        Patch(path, [Relationship("rIdPolicy", Rel + kind, address, external: true)]);
        var saved = folder.File("saved.docx");

        using (var file = DocxFile.Open(path))
        {
            var editor = new TextEditor(file.Model, (_, _) => ProjectionHost.Plain);
            var paragraph = (Paragraph)file.Model.Body.Blocks[0];
            var at = new TextPosition(StoryRef.Body, paragraph, 0);
            Assert.NotNull(editor.InsertText(new TextRange(at, at), "x"));
            await file.SaveAsync(saved, TestContext.Current.CancellationToken);
        }

        Assert.Equal(Rels(path), Rels(saved));
        Assert.Contains(Rels(saved), r => r.Contains("TargetMode=External", StringComparison.Ordinal) && r.Contains(address, StringComparison.Ordinal));
        AssertPartsKept(path, saved, "/word/document.xml", "/word/styles.xml");
        Assert.False(listener.Pending());
        Assert.Equal(stamp, File.GetLastAccessTimeUtc(bait));
        Assert.Equal("bait", File.ReadAllText(bait));
    }

    /// <summary>
    /// An <c>altChunk</c> (an embedded HTML part) and a <c>subDoc</c> (an external sub-document) stay where they are: the chunk part byte for byte, the body element and the external relationship in the saved file; nothing
    /// is imported. Strength: byte equality of the chunk part, the listener and last-access check as above.
    /// </summary>
    [Fact]
    public async Task AltChunkAndSubDocumentAreKeptAndNeverResolved()
    {
        using var folder = new TempFolder();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var (bait, stamp) = Bait(folder);
        var chunk = "<html><body><p>policy chunk</p></body></html>"u8.ToArray();

        var path = folder.File("chunks.docx");
        DocxBuilder.WithBody(
            path,
            "<w:p><w:r><w:t>Before</w:t></w:r></w:p><w:altChunk r:id=\"rIdChunk\"/>"
            + "<w:p><w:r><w:subDoc r:id=\"rIdSub\"/></w:r></w:p><w:p><w:r><w:t>After</w:t></w:r></w:p>");
        Patch(
            path,
            [Relationship("rIdChunk", Rel + "aFChunk", "afchunk1.html", external: false), Relationship("rIdSub", Rel + "subDocument", $"http://127.0.0.1:{port}/sub.docx", external: true)],
            [Default("html", "text/html")],
            ("word/afchunk1.html", chunk));
        var saved = folder.File("saved.docx");

        using (var file = DocxFile.Open(path))
        {
            Assert.Equal(3, file.Model.Body.Blocks.Count(b => b is Paragraph));
            var editor = new TextEditor(file.Model, (_, _) => ProjectionHost.Plain);
            var at = new TextPosition(StoryRef.Body, (Paragraph)file.Model.Body.Blocks[0], 0);
            Assert.NotNull(editor.InsertText(new TextRange(at, at), "x"));
            await file.SaveAsync(saved, TestContext.Current.CancellationToken);
        }

        Assert.Equal(chunk, PartComparer.ReadPart(saved, "word/afchunk1.html"));
        Assert.Equal(Rels(path), Rels(saved));
        AssertPartsKept(path, saved, "/word/document.xml", "/word/styles.xml");
        var main = XDocument.Load(new MemoryStream(PartComparer.ReadPart(saved, "word/document.xml")));
        XNamespace w = XmlSnippets.W;
        Assert.Single(main.Descendants(w + "altChunk"));
        Assert.Single(main.Descendants(w + "subDoc"));
        Assert.False(listener.Pending());
        Assert.Equal(stamp, File.GetLastAccessTimeUtc(bait));
    }

    /// <summary>
    /// A field that reaches outside the document is not evaluated: the refresh leaves the stored result alone, whatever the argument names. Strength: the result text is unchanged and the document bytes are equal (the engine
    /// never touches an unsupported field), a control SEQ field in the same document does change (so the refresh really ran), and the temp file the argument names keeps its last-access time and content (weak on the time).
    /// </summary>
    [Theory]
    [MemberData(nameof(OutsideFields))]
    public void FieldsThatReachOutsideAreNeverEvaluated(string name)
    {
        using var folder = new TempFolder();
        var (bait, stamp) = Bait(folder);
        var target = bait.Replace('\\', '/');
        var document = Document(
            Field($"{name} \"{target}\" \\* MERGEFORMAT", "CACHED-RESULT") + Field($"{name} {target}", "CACHED-TWO"),
            Field("SEQ Figure", "99"));
        var before = ModelSnapshot.Of(document).ToString(SaveOptions.DisableFormatting);
        var editor = new TextEditor(document, (_, _) => ProjectionHost.Plain);

        var result = editor.RefreshFields(new FakeFieldHost(document), RefreshScope.OrderBased);

        Assert.Equal("CACHED-RESULT", ReferenceFields.Stored((Paragraph)document.Body.Blocks[0], 0));
        Assert.Equal("CACHED-TWO", ReferenceFields.Stored((Paragraph)document.Body.Blocks[0], 1));
        Assert.Equal("1", ReferenceFields.Stored((Paragraph)document.Body.Blocks[1], 0));
        Assert.Equal(1, result.Written);
        Assert.Equal(2, result.NotUpdated);

        // The unsupported fields' paragraph is byte-equal to what it was; only the sequence number changed.
        var after = ModelSnapshot.Of(document).ToString(SaveOptions.DisableFormatting);
        Assert.NotEqual(before, after);
        Assert.Equal(before.Replace(">99<", ">1<", StringComparison.Ordinal), after);
        Assert.Equal(stamp, File.GetLastAccessTimeUtc(bait));
        Assert.Equal("bait", File.ReadAllText(bait));
    }

    private static string Field(string instruction, string result) =>
        "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r>"
        + $"<w:r><w:instrText xml:space=\"preserve\"> {instruction} </w:instrText></w:r>"
        + "<w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>"
        + $"<w:r><w:t xml:space=\"preserve\">{result}</w:t></w:r>"
        + "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>";

    private static WordDocument Document(string outsideFields, string seq)
    {
        var styles = "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style><w:style w:type=\"paragraph\" w:styleId=\"Caption\"><w:name w:val=\"caption\"/></w:style>";
        return LayoutModel.Document(
            $"<w:p>{outsideFields}</w:p><w:p><w:pPr><w:pStyle w:val=\"Caption\"/></w:pPr><w:r><w:t>Figure </w:t></w:r>{seq}</w:p><w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/></w:sectPr>",
            LayoutModel.StylesPart(styles));
    }

    /// <summary>
    /// A macro-enabled file keeps its macro part, the data part the project points at and the relationships of the project, byte for byte, through an edit and a save, and nothing is run. Strength: byte equality of the three
    /// parts; "runs nothing" is the source guard (no process or network type in a Write library) because a model-only library has no way to start a macro.
    /// </summary>
    [Fact]
    public async Task AMacroFileOpensWithItsMacroPartIntactAndRunsNothing()
    {
        using var folder = new TempFolder();
        var path = folder.File("macro.docm");
        DocxBuilder.Macro(path);
        var data = "<wne:vbaSuppData xmlns:wne=\"http://schemas.microsoft.com/office/word/2006/wordml\"/>"u8.ToArray();
        var projectRels = new XDocument(new XElement(
            XName.Get("Relationships", RelNs),
            Relationship("rId1", Ms + "wordVbaData", "vbaData.xml", external: false))).ToString(SaveOptions.DisableFormatting);
        Patch(
            path,
            [],
            [Override("/word/vbaData.xml", "application/vnd.ms-word.vbaData+xml")],
            ("word/vbaData.xml", data),
            ("word/_rels/vbaProject.bin.rels", System.Text.Encoding.UTF8.GetBytes(projectRels)));
        var saved = folder.File("saved.docm");

        using (var file = DocxFile.Open(path))
        {
            Assert.Equal(DocxKind.Docm, file.Kind);
            var editor = new TextEditor(file.Model, (_, _) => ProjectionHost.Plain);
            var at = new TextPosition(StoryRef.Body, (Paragraph)file.Model.Body.Blocks[0], 0);
            Assert.NotNull(editor.InsertText(new TextRange(at, at), "x"));
            await file.SaveAsync(saved, TestContext.Current.CancellationToken);
        }

        Assert.Equal(DocxBuilder.MacroBytes, PartComparer.ReadPart(saved, "word/vbaProject.bin"));
        Assert.Equal(data, PartComparer.ReadPart(saved, "word/vbaData.xml"));
        Assert.Equal(PartComparer.ReadPart(path, "word/_rels/vbaProject.bin.rels"), PartComparer.ReadPart(saved, "word/_rels/vbaProject.bin.rels"));
        AssertPartsKept(path, saved, "/word/document.xml", "/word/styles.xml");
        using var reopened = DocxFile.Open(saved);
        Assert.Equal(DocxKind.Docm, reopened.Kind);
    }

    /// <summary>
    /// An OLE object and an ActiveX control stay bytes: open, edit, save, and the embedded binary, the control part and its data are equal. Strength: byte equality; nothing is started because no Write library may reference a
    /// process type (source guard), and the page view's launch seam is asserted never to be called for such a file in <c>PolicyLaunchTests</c>.
    /// </summary>
    [Fact]
    public async Task OleAndActiveXPartsAreKeptAsBytesAndNeverStarted()
    {
        using var folder = new TempFolder();
        var path = folder.File("objects.docx");
        DocxBuilder.WithBody(
            path,
            "<w:p><w:r><w:t>Objects</w:t></w:r></w:p>"
            + "<w:p><w:r><w:object><o:OLEObject xmlns:o=\"urn:schemas-microsoft-com:office:office\" Type=\"Embed\" ProgID=\"Package\" r:id=\"rIdOle\"/></w:object></w:r></w:p>"
            + "<w:p><w:r><w:object><w:control r:id=\"rIdAx\" w:name=\"CommandButton1\"/></w:object></w:r></w:p>");
        var ole = new byte[256];
        new Random(4242).NextBytes(ole);
        var control = "<ax:ocx xmlns:ax=\"http://schemas.microsoft.com/office/2006/activeX\" ax:classid=\"{D7053240-CE69-11CD-A777-00DD01143C57}\" ax:persistence=\"persistPropertyBag\"/>"u8.ToArray();
        Patch(
            path,
            [Relationship("rIdOle", Rel + "oleObject", "embeddings/oleObject1.bin", external: false), Relationship("rIdAx", Rel + "control", "activeX/activeX1.xml", external: false)],
            [Default("bin", "application/vnd.openxmlformats-officedocument.oleObject"), Override("/word/activeX/activeX1.xml", "application/vnd.ms-office.activeX+xml")],
            ("word/embeddings/oleObject1.bin", ole),
            ("word/activeX/activeX1.xml", control));
        var saved = folder.File("saved.docx");

        using (var file = DocxFile.Open(path))
        {
            var editor = new TextEditor(file.Model, (_, _) => ProjectionHost.Plain);
            var at = new TextPosition(StoryRef.Body, (Paragraph)file.Model.Body.Blocks[0], 0);
            Assert.NotNull(editor.InsertText(new TextRange(at, at), "x"));
            await file.SaveAsync(saved, TestContext.Current.CancellationToken);
        }

        Assert.Equal(ole, PartComparer.ReadPart(saved, "word/embeddings/oleObject1.bin"));
        Assert.Equal(control, PartComparer.ReadPart(saved, "word/activeX/activeX1.xml"));
        Assert.Equal(Rels(path), Rels(saved));
        AssertPartsKept(path, saved, "/word/document.xml", "/word/styles.xml");
        var main = XDocument.Load(new MemoryStream(PartComparer.ReadPart(saved, "word/document.xml")));
        XNamespace w = XmlSnippets.W;
        Assert.Equal(2, main.Descendants(w + "object").Count());
    }
}
