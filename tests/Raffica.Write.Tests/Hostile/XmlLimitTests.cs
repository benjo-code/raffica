using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Raffica.Write.Docx;
using Raffica.Write.Layout;
using Xunit;
using static Raffica.Write.Tests.Layout.PageTestKit;

namespace Raffica.Write.Tests.Hostile;

/// <summary>
/// The XML limits of <see cref="DocxLimits"/>: one reader (depth, characters, no DTD) serves every part, so a deeply nested file is refused with a
/// <see cref="DocxLimitException"/> before any recursive walker of the model sees it, and a file at the limit still works on a small stack.
/// The tests whose failure would be a stack overflow (nothing can catch it) are in <see cref="StackOverflowNestingTests"/>, so a crashed run names its class.
/// </summary>
public sealed class XmlLimitTests
{
    private const string Namespaces =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" " +
        "xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:x=\"urn:raffica:test\"";

    internal static byte[] Package(string bodyXml, params (string Name, string Xml)[] extra)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/><Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/><Override PartName=\"/word/numbering.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml\"/><Override PartName=\"/word/footnotes.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml\"/></Types>");
            Add(zip, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
            Add(zip, "word/_rels/document.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/><Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering\" Target=\"numbering.xml\"/><Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/footnotes\" Target=\"footnotes.xml\"/></Relationships>");
            Add(zip, "word/document.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document " + Namespaces + "><w:body>" + bodyXml + "</w:body></w:document>");
            var parts = extra.ToDictionary(e => e.Name, e => e.Xml);
            Add(zip, "word/styles.xml", parts.GetValueOrDefault("word/styles.xml") ?? "<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:styles " + Namespaces + "/>");
            Add(zip, "word/numbering.xml", parts.GetValueOrDefault("word/numbering.xml") ?? "<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:numbering " + Namespaces + "/>");
            Add(zip, "word/footnotes.xml", parts.GetValueOrDefault("word/footnotes.xml") ?? "<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:footnotes " + Namespaces + "/>");
        }

        return memory.ToArray();

        static void Add(ZipArchive zip, string name, string xml)
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(Encoding.UTF8.GetBytes(xml));
        }
    }

    internal static string Nested(string open, string close, int depth, string core)
    {
        var builder = new StringBuilder(depth * (open.Length + close.Length) + core.Length);
        for (var i = 0; i < depth; i++)
        {
            builder.Append(open);
        }

        builder.Append(core);
        for (var i = 0; i < depth; i++)
        {
            builder.Append(close);
        }

        return builder.ToString();
    }

    internal const string Leaf = "<w:p><w:r><w:t>leaf</w:t></w:r></w:p>";

    internal static string Tables(int depth) => Nested("<w:tbl><w:tr><w:tc>", "</w:tc></w:tr></w:tbl><w:p/>", depth, Leaf);

    internal static string Controls(int depth) => Nested("<w:sdt><w:sdtContent>", "</w:sdtContent></w:sdt>", depth, Leaf);

    internal static DocxLimitException Refused(byte[] package, DocxLimitKind kind)
    {
        var ex = Assert.Throws<DocxLimitException>(() => DocxFile.Open(package).Dispose());
        Assert.Equal(kind, ex.Kind);
        return ex;
    }

    [Fact]
    public void ADoctypeInTheMainPartIsRefused()
    {
        var package = Package(Leaf);
        var withDtd = Rewrite(package, "word/document.xml", "<?xml version=\"1.0\"?><!DOCTYPE w:document [<!ENTITY e \"x\">]><w:document " + Namespaces + "><w:body>&e;" + Leaf + "</w:body></w:document>");
        Assert.Throws<DocxFormatException>(() => DocxFile.Open(withDtd).Dispose());
        Assert.Throws<DocxFormatException>(() => DocxFile.OpenPrefix(withDtd, 4).Dispose());
    }

    [Theory]
    [InlineData("word/styles.xml", "styles")]
    [InlineData("word/numbering.xml", "numbering")]
    [InlineData("word/footnotes.xml", "footnotes")]
    public void ADoctypeInStylesNumberingAndFootnotesIsRefused(string part, string root)
    {
        var xml = "<?xml version=\"1.0\"?><!DOCTYPE w:" + root + " [<!ENTITY e \"x\">]><w:" + root + " " + Namespaces + "/>";
        var package = Package(Leaf, (part, xml));
        Assert.Throws<DocxFormatException>(() => DocxFile.Open(package).Dispose());
    }

    [Fact]
    public void AnOversizedPartByCharactersIsRefused()
    {
        var limits = DocxLimits.Default with { MaxPartCharacters = 4000 };
        var big = Package(string.Concat(Enumerable.Repeat("<w:p><w:r><w:t>0123456789</w:t></w:r></w:p>", 500)));
        var ex = Assert.Throws<DocxLimitException>(() => DocxFile.Open(big, limits: limits).Dispose());
        Assert.Equal(DocxLimitKind.Characters, ex.Kind);
        var prefix = Assert.Throws<DocxLimitException>(() => DocxFile.OpenPrefix(big, 4, limits).Dispose());
        Assert.Equal(DocxLimitKind.Characters, prefix.Kind);

        // A small part under the same limit opens.
        using var small = DocxFile.Open(Package(Leaf), limits: limits);
        Assert.Single(small.Model.Body.Blocks);
    }

    [Fact]
    public void ADeepPartOtherThanTheMainPartIsRefused()
    {
        var footnotes = "<?xml version=\"1.0\"?><w:footnotes " + Namespaces + ">" + Nested("<x:e>", "</x:e>", 5000, string.Empty) + "</w:footnotes>";
        var styles = "<?xml version=\"1.0\"?><w:styles " + Namespaces + ">" + Nested("<x:e>", "</x:e>", 5000, string.Empty) + "</w:styles>";
        Refused(Package(Leaf, ("word/footnotes.xml", footnotes)), DocxLimitKind.Depth);
        Refused(Package(Leaf, ("word/styles.xml", styles)), DocxLimitKind.Depth);
    }

    [Fact]
    public void TheDepthLimitIsTheLimitsOwn()
    {
        var package = Package(Controls(20));
        using (var ok = DocxFile.Open(package, limits: DocxLimits.Default with { MaxXmlDepth = 100 }))
        {
            Assert.NotEmpty(ok.Model.Body.Blocks);
        }

        var ex = Assert.Throws<DocxLimitException>(() => DocxFile.Open(package, limits: DocxLimits.Default with { MaxXmlDepth = 30 }).Dispose());
        Assert.Equal(DocxLimitKind.Depth, ex.Kind);
    }

    [Fact]
    public void AnOpenAtTheDepthLimitFitsInAQuarterMegabyteStack()
    {
        // The deepest element of a nested content control file is at depth 255 (the limit is 256), the deepest legal nesting of tables (80 levels) is at depth 245.
        foreach (var body in new[] { Controls(125), Tables(80) })
        {
            var package = Package(body);
            Exception? failure = null;
            var thread = new Thread(
                () =>
                {
                    try
                    {
                        using var file = DocxFile.Open(package);
                        Assert.NotEmpty(file.Model.Body.Blocks);
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                },
                256 * 1024);
            thread.Start();
            thread.Join();
            Assert.Null(failure);
        }
    }

    [Fact]
    public async Task ADeepButLegalModelClonesWritesAndLaysOutWithoutOverflow()
    {
        var text = "<w:p><w:r><w:pict><v:shape><v:textbox><w:txbxContent>" + Nested("<w:hyperlink>", "</w:hyperlink>", 100, "<w:r><w:t>in a box</w:t></w:r>") + "</w:txbxContent></v:textbox></v:shape></w:pict></w:r></w:p>";
        foreach (var body in new[] { Controls(125) + text, Tables(80) + text })
        {
            using var file = DocxFile.Open(Package(body));
            foreach (var block in file.Model.Body.Blocks)
            {
                Assert.NotNull(block.Clone());
            }

            var path = Path.Combine(Path.GetTempPath(), "raffica-xml-limit-" + Guid.NewGuid().ToString("N") + ".docx");
            try
            {
                await file.SaveAsync(path, TestContext.Current.CancellationToken);
                using var again = DocxFile.Open(path);
                Assert.Equal(file.Model.Body.Blocks.Count, again.Model.Body.Blocks.Count);
            }
            finally
            {
                File.Delete(path);
            }

            var layout = DocumentLayout.Create(file.Model, ShippedFonts, new LayoutOptions());
            layout.LayOutFirstPage();
            Assert.True(layout.LaidOutPages >= 1);
        }
    }

    [Fact]
    public void AnOpenAtTheDepthLimitIsAllowedAndOneLevelDeeperIsRefused()
    {
        // The root has depth 0, w:body 1; n nested raw elements reach depth n + 1, and Depth <= MaxXmlDepth is allowed.
        var limits = DocxLimits.Default with { MaxXmlDepth = 20 };
        using (var file = DocxFile.Open(Package(Nested("<x:e>", "</x:e>", 19, string.Empty) + Leaf), limits: limits))
        {
            Assert.NotEmpty(file.Model.Body.Blocks);
        }

        var ex = Assert.Throws<DocxLimitException>(() => DocxFile.Open(Package(Nested("<x:e>", "</x:e>", 20, string.Empty) + Leaf), limits: limits).Dispose());
        Assert.Equal(DocxLimitKind.Depth, ex.Kind);
    }

    [Fact]
    public void NoModelReaderUsesTheUnlimitedSettings()
    {
        // A model read goes through XmlKit.CreateReader (limits), never through a reader or tree loader of its own. One line at a time, like NoSourceFileChoosesPathCaseByWindowsCheck.
        var banned = new Regex(@"XmlReader\.Create\(|new XmlReaderSettings|ReaderSettings\(\)|XmlTextReader|XmlDocument|\b(XDocument|XElement)\.Parse\(|\b(XDocument|XElement)\.Load\((?!\w*[rR]eader\))");
        var allowed = new (string File, string LineContains)[]
        {
            ("XmlKit.cs", string.Empty),
            ("PackageImageSource.cs", "MaxCharactersInDocument = MaxPartLength"),
        };
        var offenders = new List<string>();
        foreach (var dir in Directory.EnumerateDirectories(Path.Combine(Raffica.TestSupport.TestData.Root, "src"), "Raffica.Write*"))
        {
            foreach (var path in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories).Where(p => !p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            {
                var name = Path.GetFileName(path);
                var lines = File.ReadAllLines(path);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (banned.IsMatch(lines[i]) && !allowed.Any(a => a.File == name && lines[i].Contains(a.LineContains, StringComparison.Ordinal)))
                    {
                        offenders.Add(name + ":" + (i + 1));
                    }
                }
            }
        }

        Assert.Empty(offenders);
    }

    private static byte[] Rewrite(byte[] package, string name, string xml)
    {
        using var input = new MemoryStream(package);
        using var output = new MemoryStream();
        using (var source = new ZipArchive(input, ZipArchiveMode.Read))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var write = target.CreateEntry(entry.FullName).Open();
                if (entry.FullName == name)
                {
                    write.Write(Encoding.UTF8.GetBytes(xml));
                }
                else
                {
                    using var read = entry.Open();
                    read.CopyTo(write);
                }
            }
        }

        return output.ToArray();
    }
}
