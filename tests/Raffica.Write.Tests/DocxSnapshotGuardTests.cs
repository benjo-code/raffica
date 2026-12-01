using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests;

/// <summary>
/// The guard of a recovery copy (<see cref="DocxFile.SaveSnapshotAsync"/>) is lighter than the one of a user save (chunked byte comparison, the main part read back as well-formed XML, no model),
/// so these tests prove that it still refuses what it must, and that a copy holds the same parts as a save of the same model.
/// </summary>
public sealed class DocxSnapshotGuardTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static Dictionary<string, byte[]> Entries(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries.Where(e => !e.FullName.EndsWith('/')))
        {
            using var stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            entries[entry.FullName] = memory.ToArray();
        }

        return entries;
    }

    [Fact]
    public async Task ACopyWhoseMainPartDiffersByOneByteFromWhatWasWrittenIsRefused()
    {
        using var folder = new TempFolder();
        var path = folder.CopyThesis();
        var target = folder.File("copy.docx");
        var names = folder.Names();
        using var file = DocxFile.Open(path);

        // The package that was just written is altered behind the writer's back: the same XML with one more space, a different byte count.
        file.AfterPackageWritten = temporary =>
        {
            var main = Entries(temporary)["word/document.xml"];
            DocxBuilder.EditInPlace(temporary, "word/document.xml", [.. main, (byte)' ']);
        };
        var error = await Assert.ThrowsAsync<DocxSaveException>(() => file.SaveSnapshotAsync(target, Cancel));

        Assert.Equal(DocxSaveReason.ModelNotReadable, error.Reason);
        Assert.Equal("/word/document.xml", error.PartName);
        Assert.False(File.Exists(target));
        Assert.Equal(names, folder.Names());
    }

    [Fact]
    public async Task ACopyWhoseMainPartDiffersInOneByteOfTheSameLengthIsRefused()
    {
        using var folder = new TempFolder();
        var path = folder.CopyThesis();
        var target = folder.File("copy.docx");
        using var file = DocxFile.Open(path);

        file.AfterPackageWritten = temporary =>
        {
            var main = Entries(temporary)["word/document.xml"];
            main[main.Length / 2] ^= 1;
            DocxBuilder.EditInPlace(temporary, "word/document.xml", main);
        };
        var error = await Assert.ThrowsAsync<DocxSaveException>(() => file.SaveSnapshotAsync(target, Cancel));

        Assert.Equal(DocxSaveReason.ModelNotReadable, error.Reason);
        Assert.Equal("/word/document.xml", error.PartName);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task ACopyWhoseSmallerModelPartWasAlteredIsRefusedToo()
    {
        using var folder = new TempFolder();
        var path = folder.CopyThesis();
        var target = folder.File("copy.docx");
        using var file = DocxFile.Open(path);

        file.AfterPackageWritten = temporary => DocxBuilder.EditInPlace(temporary, "word/footer1.xml", null);
        var error = await Assert.ThrowsAsync<DocxSaveException>(() => file.SaveSnapshotAsync(target, Cancel));

        Assert.Equal(DocxSaveReason.ModelNotReadable, error.Reason);
        Assert.False(File.Exists(target));
    }

    [Theory]
    [InlineData("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p></w:body></w:document>")]
    [InlineData("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">")]
    [InlineData("not xml at all")]
    [InlineData("")]
    [InlineData("<w:styles xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"/>")]
    [InlineData("<document xmlns=\"urn:other\"/>")]
    [InlineData("<?xml version=\"1.0\"?><!DOCTYPE w:document [<!ENTITY x \"y\">]><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"/>")]
    public void TheLightReadBackRefusesAMainPartThatIsNotAWellFormedDocument(string xml)
    {
        var error = Assert.Throws<DocxSaveException>(() => DocxFile.ReadBackWellFormed("/word/document.xml", Encoding.UTF8.GetBytes(xml)));

        Assert.Equal(DocxSaveReason.ModelNotReadable, error.Reason);
        Assert.Equal("/word/document.xml", error.PartName);
    }

    [Fact]
    public void TheLightReadBackAcceptsAWellFormedDocument()
    {
        var xml = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p/></w:body></w:document>";

        DocxFile.ReadBackWellFormed("/word/document.xml", Encoding.UTF8.GetBytes(xml));
    }

    // The guard of the new link relationships: the package is broken behind the writer's back, for a user save and for a recovery copy.
    private const string MainRelationships = "word/_rels/document.xml.rels";

    private static async Task RefusesLinks(bool snapshot, Action<DocxFile> prepare, string where = "body", string target = "https://example.org/new")
    {
        using var folder = new TempFolder();
        var source = LinkFiles.Create(folder.File("source.docx"));
        var saved = folder.File("saved.docx");
        var names = folder.Names();
        using var file = DocxFile.Open(source);
        var (story, paragraph) = LinkFiles.Place(file.Model, where);
        paragraph.Inlines.Add(LinkFiles.Link(file.Model.Links.Add(story, target), "new"));
        prepare(file);

        var error = await Assert.ThrowsAsync<DocxSaveException>(() => snapshot ? file.SaveSnapshotAsync(saved, Cancel) : file.SaveAsync(saved, Cancel));

        Assert.Equal(DocxSaveReason.PartsChanged, error.Reason);
        Assert.DoesNotContain("example.org", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(saved));
        Assert.Equal(names, folder.Names());
    }

    private static void Rewrite(string package, string entry, Func<string, string> change)
    {
        var before = Encoding.UTF8.GetString(Entries(package)[entry]);
        var after = change(before);
        Assert.NotEqual(before, after);
        DocxBuilder.EditInPlace(package, entry, Encoding.UTF8.GetBytes(after));
    }

    // Changes the one relationship element that holds the new link, wherever it is.
    private static Action<string> ChangeTheNewRelationship(Func<string, string> change) => package =>
    {
        var entry = Entries(package).Single(e => e.Key.EndsWith(".rels", StringComparison.Ordinal) && Encoding.UTF8.GetString(e.Value).Contains("example.org/new", StringComparison.Ordinal)).Key;
        Rewrite(package, entry, text => Regex.Replace(text, "<Relationship [^>]*example\\.org/new[^>]*>", m => change(m.Value)));
    };

    [Theory]
    [InlineData(false, "body", MainRelationships)]
    [InlineData(true, "body", MainRelationships)]
    [InlineData(false, "header", "word/_rels/header1.xml.rels")]
    [InlineData(false, "footnotes without rels", "word/_rels/footnotes.xml.rels")]
    [InlineData(true, "footnotes without rels", "word/_rels/footnotes.xml.rels")]
    [InlineData(false, "created footer", null)]
    [InlineData(true, "created footer", null)]
    public Task AnExtraExternalRelationshipIsRefused(bool snapshot, string where, string? entry) => RefusesLinks(
        snapshot,
        file => file.AfterPackageWritten = package => Rewrite(
            package,
            entry ?? Entries(package).Keys.Single(k => k.StartsWith("word/_rels/footer", StringComparison.Ordinal)),
            text => text.Replace(
                "</Relationships>",
                $"<Relationship Id=\"rLink99\" Type=\"{LinkFiles.HyperlinkType}\" Target=\"https://example.org/extra\" TargetMode=\"External\" /></Relationships>",
                StringComparison.Ordinal)),
        where);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AChangedExistingRelationshipIsRefused(bool snapshot) => RefusesLinks(
        snapshot,
        file => file.AfterPackageWritten = package => Rewrite(package, MainRelationships, text => text.Replace("example.org/body", "example.org/other", StringComparison.Ordinal)));

    [Theory]
    [InlineData(false, "body")]
    [InlineData(true, "body")]
    [InlineData(false, "header")]
    [InlineData(false, "footnotes without rels")]
    [InlineData(true, "created footer")]
    public Task ANewLinkWithAnotherTargetIsRefused(bool snapshot, string where) => RefusesLinks(
        snapshot,
        file => file.AfterPackageWritten = ChangeTheNewRelationship(e => e.Replace("example.org/new", "example.org/evil", StringComparison.Ordinal)),
        where);

    [Theory]
    [InlineData(false, "body")]
    [InlineData(true, "body")]
    [InlineData(false, "created footer")]
    [InlineData(false, "footnotes without rels")]
    public Task ANonHyperlinkExternalRelationshipIsRefused(bool snapshot, string where) => RefusesLinks(
        snapshot,
        file => file.AfterPackageWritten = ChangeTheNewRelationship(e => e.Replace("/relationships/hyperlink", "/relationships/image", StringComparison.Ordinal)),
        where);

    [Theory]
    [InlineData(false, "body", "missing")]
    [InlineData(true, "body", "missing")]
    [InlineData(false, "footnotes without rels", "missing")]
    [InlineData(false, "body", "twice")]
    [InlineData(true, "footnotes without rels", "twice")]
    [InlineData(false, "body", "internal")]
    [InlineData(false, "created footer", "internal")]
    public Task AMissingRepeatedOrInternalLinkRelationshipIsRefused(bool snapshot, string where, string how) => RefusesLinks(
        snapshot,
        file => file.AfterPackageWritten = ChangeTheNewRelationship(e => how switch
        {
            "missing" => string.Empty,
            "twice" => e + e,
            _ => e.Replace(" TargetMode=\"External\"", string.Empty, StringComparison.Ordinal),
        }),
        where);

    // An entry the package had already, written once more, is a change too: in the main part's relationships, in a part that gains a link and in a part the save made.
    [Theory]
    [InlineData(false, "body", MainRelationships)]
    [InlineData(true, "body", MainRelationships)]
    [InlineData(false, "header", MainRelationships)]
    [InlineData(false, "header", "word/_rels/header1.xml.rels")]
    [InlineData(true, "header", "word/_rels/header1.xml.rels")]
    [InlineData(false, "copied header", null)]
    [InlineData(true, "copied header", null)]
    public Task ARepeatedExistingRelationshipIsRefused(bool snapshot, string where, string? entry) => RefusesLinks(
        snapshot,
        file => file.AfterPackageWritten = package => Rewrite(
            package,
            entry ?? Entries(package).Single(e => e.Key != "word/_rels/header1.xml.rels" && e.Key.EndsWith(".rels", StringComparison.Ordinal) && Encoding.UTF8.GetString(e.Value).Contains("example.org/header", StringComparison.Ordinal)).Key,
            text => new Regex(@"<Relationship (?![^>]*example\.org/new)[^>]*>", RegexOptions.None, TimeSpan.FromSeconds(1)).Replace(text, m => m.Value + m.Value, 1)),
        where);

    [Theory]
    [InlineData(false, "body", "file:///c:/windows/example.org")]
    [InlineData(true, "body", "file:///c:/windows/example.org")]
    [InlineData(false, "header", "javascript:alert('example.org')")]
    [InlineData(false, "footnotes without rels", "example.org/relative")]
    [InlineData(true, "created footer", "ftp://example.org/x")]
    [InlineData(false, "body", "https://example.org/\u0001")]
    [InlineData(true, "header", "https://example.org/￿")]
    public Task ATargetTheGateRefusesIsRefused(bool snapshot, string where, string target) => RefusesLinks(snapshot, _ => { }, where, target);

    [Fact]
    public async Task ACopyHoldsTheSamePartsAsASaveOfTheSameModelBeforeAndAfterEdits()
    {
        using var folder = new TempFolder();
        var path = folder.CopyThesis();
        using var file = DocxFile.Open(path);
        var editor = new TextEditor(file.Model, (_, _) => ProjectionHost.Plain);
        var paragraphs = file.Model.Body.Blocks.OfType<Paragraph>().Where(p => p.Inlines.OfType<Run>().Any(r => r.Content.OfType<TextContent>().Any())).Take(3).ToList();

        for (var round = 0; round < 4; round++)
        {
            if (round > 0)
            {
                var paragraph = paragraphs[round % paragraphs.Count];
                var at = new TextPosition(StoryRef.Body, paragraph, 2);
                editor.InsertText(new TextRange(at, at), round % 2 == 0 ? "typed " : "\n");
            }

            var copy = folder.File($"copy{round}.docx");
            var save = folder.File($"save{round}.docx");
            await file.SaveSnapshotAsync(copy, Cancel);
            await file.SaveAsync(save, Cancel);

            var copied = Entries(copy);
            var saved = Entries(save);
            Assert.Equal(saved.Keys.Order(StringComparer.Ordinal), copied.Keys.Order(StringComparer.Ordinal));
            foreach (var (name, bytes) in saved)
            {
                Assert.True(bytes.AsSpan().SequenceEqual(copied[name]), $"round {round}: part {name} differs between the copy and a save");
            }
        }
    }
}
