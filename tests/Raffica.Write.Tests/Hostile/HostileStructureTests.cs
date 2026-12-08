using System.IO.Compression;
using System.Text;
using Raffica.Core.Saving;
using Raffica.Write.Docx;
using Raffica.Write.Model;
using Xunit;

namespace Raffica.Write.Tests.Hostile;

/// <summary>
/// A relationships part of a part the package layer never opens (here the footnotes') nested deeper than the limit is not a part the model loads, so the file opens; a save that has to compare
/// or extend such a part is refused with a <see cref="DocxSaveException"/> and the lazy look-up of the part's links answers "none". Never a raw <see cref="DocxLimitException"/> out of a save or a getter.
/// The main relationships and the content types cannot be deep: the package layer refuses a file whose entries are not empty (see the first test).
/// </summary>
public sealed class HostileStructureTests
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static readonly StoryRef s_note = new(StoryKind.Note, "1");

    private static string Deep => string.Concat(Enumerable.Repeat("<x:e xmlns:x=\"urn:x\">", 5000)) + string.Concat(Enumerable.Repeat("</x:e>", 5000));

    private static string Rels(string extra) => "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" + extra + "</Relationships>";

    private static byte[] Package(string footnoteRels)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/><Override PartName=\"/word/footnotes.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml\"/></Types>");
            Add(zip, "_rels/.rels", Rels("<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>"));
            Add(zip, "word/_rels/document.xml.rels", Rels("<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/footnotes\" Target=\"footnotes.xml\"/>"));
            Add(zip, "word/document.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:document xmlns:w=\"" + W + "\"><w:body><w:p><w:r><w:t>text</w:t></w:r></w:p></w:body></w:document>");
            Add(zip, "word/footnotes.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:footnotes xmlns:w=\"" + W + "\"><w:footnote w:id=\"1\"><w:p><w:r><w:t>note</w:t></w:r></w:p></w:footnote></w:footnotes>");
            Add(zip, "word/_rels/footnotes.xml.rels", footnoteRels);
        }

        return memory.ToArray();

        static void Add(ZipArchive zip, string name, string xml)
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(Encoding.UTF8.GetBytes(xml));
        }
    }

    private static byte[] DeepFile() => Package(Rels(Deep));

    [Fact]
    public void ADeepElementInTheMainRelationshipsIsRefusedByThePackageLayerAtOpen()
    {
        using var memory = new MemoryStream(Package(Rels(string.Empty)));
        var rewritten = new MemoryStream();
        using (var input = new ZipArchive(memory, ZipArchiveMode.Read))
        using (var output = new ZipArchive(rewritten, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in input.Entries)
            {
                using var write = output.CreateEntry(entry.FullName).Open();
                if (entry.FullName == "word/_rels/document.xml.rels")
                {
                    write.Write(Encoding.UTF8.GetBytes(Rels("<Relationship Id=\"rId3\" Type=\"urn:t\" Target=\"x\">" + Deep + "</Relationship>")));
                }
                else
                {
                    using var read = entry.Open();
                    read.CopyTo(write);
                }
            }
        }

        Assert.Throws<DocxFormatException>(() => DocxFile.Open(rewritten.ToArray()).Dispose());
    }

    [Fact]
    public async Task ASaveThatMustReadADeepStructuralPartIsRefusedWithATypedError()
    {
        var path = Path.Combine(Path.GetTempPath(), "raffica-hostile-" + Guid.NewGuid().ToString("N") + ".docx");
        try
        {
            using var file = DocxFile.Open(DeepFile());
            var id = file.Model.Links.Add(s_note, "https://example.org/a");
            var link = new Hyperlink { RelationshipId = id };
            var run = new Run();
            run.Content.Add(new TextContent("link"));
            link.Inlines.Add(run);
            var paragraph = file.Model.Footnotes!.Notes.Single(n => n.Id == 1).Content.Blocks.OfType<Paragraph>().First();
            paragraph.Inlines.Add(link);
            var ex = await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(path, TestContext.Current.CancellationToken));
            Assert.Equal(SaveFailureReason.WriteFailed, ex.Reason);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TheLinkLookupOfADeepStructuralPartAnswersNone()
    {
        using var file = DocxFile.Open(DeepFile());
        Assert.Empty(file.Model.Links.Existing!(s_note));
        Assert.Empty(file.Model.Links.ExistingIds!(s_note));
    }

    [Fact]
    public async Task ASaveOfAFileWhosePackageLayerRefusesAStructuralPartIsATypedFailure()
    {
        var path = Path.Combine(Path.GetTempPath(), "raffica-hostile-" + Guid.NewGuid().ToString("N") + ".docx");
        try
        {
            using var file = DocxFile.Open(DeepFile());
            await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(path, TestContext.Current.CancellationToken));
            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("[Content_Types].xml")]
    [InlineData("word/_rels/document.xml.rels")]
    [InlineData("word/_rels/footnotes.xml.rels")]
    public void TheGuardReadsADeepStructuralPartAsNotWellFormedNeverAsALimitException(string name)
    {
        using var zip = new ZipArchive(new MemoryStream(DeepFile()), ZipArchiveMode.Read);
        var entry = zip.GetEntry(name)!;
        if (name != "word/_rels/footnotes.xml.rels")
        {
            entry = Replace(name);
        }

        Assert.Throws<System.Xml.XmlException>(() => DocxFile.LoadStructural(entry, DocxLimits.Default));
        Assert.NotNull(DocxFile.LoadStructural(zip.GetEntry("_rels/.rels")!, DocxLimits.Default));

        ZipArchiveEntry Replace(string part)
        {
            var memory = new MemoryStream();
            using (var output = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            using (var write = output.CreateEntry(part).Open())
            {
                write.Write(Encoding.UTF8.GetBytes(Rels(Deep)));
            }

            memory.Position = 0;
            return new ZipArchive(memory, ZipArchiveMode.Read).GetEntry(part)!;
        }
    }
}
