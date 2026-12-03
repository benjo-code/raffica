using System.IO.Compression;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// The corpus file <c>generated-revisions</c> of milestone 4.6a (<see cref="GeneratedRevisions"/>): its bytes are the same on every run and equal the committed file. The maker writes the file into the folder named by
/// <c>RAFFICA_WORD_CHECK_DIR</c> (and does nothing without it); the file is added to the corpus with <c>write-corpus add</c>, and <c>tools/word-revisions-pdf.ps1</c> makes Word's three PDFs of it.
/// </summary>
public sealed class WordCheckRevisionFilesTests
{
    private const string FolderVariable = "RAFFICA_WORD_CHECK_DIR";

    [Fact]
    public void TheGeneratedRevisionsFileIsByteIdenticalOnEveryRun()
    {
        var first = GeneratedRevisions.Build();
        var second = GeneratedRevisions.Build();
        Assert.Equal(first, second);

        var committed = Path.Combine(TestData.Root, "testdata", "write-corpus", "generated-revisions", "generated-revisions.docx");
        Assert.SkipUnless(File.Exists(committed), "The file is not in the corpus yet.");
        // The zip container records the build OS (version made by, attributes), so the entries are compared, not the raw bytes.
        Assert.Equal(Entries(File.ReadAllBytes(committed)), Entries(first));
    }

    [Fact]
    public void TheGeneratedRevisionsFileOpensAndCarriesEveryKindOfRevision()
    {
        using var file = DocxFile.Open(GeneratedRevisions.Build());
        Assert.NotNull(file.Model);
        var xml = System.Text.Encoding.UTF8.GetString(GeneratedRevisions.Build());
        foreach (var kind in new[] { "<w:ins ", "<w:del ", "<w:moveFrom ", "<w:moveTo ", "<w:rPrChange ", "<w:pPrChange ", "<w:tblPrChange ", "<w:hyperlink ", "<w:footnoteReference " })
        {
            Assert.Contains(kind, xml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MakeGeneratedRevisionsFile()
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable);
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(folder), "Set RAFFICA_WORD_CHECK_DIR to a folder to make the Word-check files.");

        Directory.CreateDirectory(folder!);
        File.WriteAllBytes(Path.Combine(folder!, "generated-revisions.docx"), GeneratedRevisions.Build());
    }

    private static List<(string Name, string Content)> Entries(byte[] zipBytes)
    {
        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        var entries = new List<(string, string)>();
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open(), System.Text.Encoding.UTF8);
            entries.Add((entry.FullName, reader.ReadToEnd()));
        }

        return entries;
    }
}
