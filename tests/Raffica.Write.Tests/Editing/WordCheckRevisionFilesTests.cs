using System.IO.Compression;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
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

    /// <summary>
    /// Writes what every operation leaves (accept and reject: all, the first revision that resolves, one author's; undone; undone and redone) over the generated file and two more generated bodies (table rows that go in every
    /// position, marks and moves) into the folder named by <c>RAFFICA_WORD_CHECK_DIR</c>, with <c>&lt;name&gt;.texts</c> (the non-empty paragraph texts in document order, as Write reads them). Then
    /// <c>pwsh tools/word-open-check.ps1 &lt;files&gt;</c> (exit 0: Word opens every file without repair) and, for the originals, <c>pwsh tools/word-revisions.ps1 &lt;docx&gt;</c>: the texts after Word's accept all and reject all equal the
    /// <c>accept-all.texts</c> and <c>reject-all.texts</c> of Write (<c>Docs/write-word-check.md</c>, "Tracked changes (milestone 4.6a)").
    /// </summary>
    [Fact]
    public async Task MakeRevisionResultFiles()
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable);
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(folder), "Set RAFFICA_WORD_CHECK_DIR to a folder to make the Word-check files.");
        var token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(folder!);
        var sources = new Dictionary<string, Action<string>>
        {
            ["generated-revisions"] = path => File.WriteAllBytes(path, GeneratedRevisions.Build()),
            ["revisions-tables"] = path => DocxBuilder.WithBody(path, RevisionDocuments.Tables(forWord: true)),
            ["revisions-inline"] = path => DocxBuilder.WithBody(path, RevisionDocuments.Inline()),
        };
        foreach (var (name, make) in sources)
        {
            var original = Path.Combine(folder!, name + ".docx");
            make(original);
            string[] authors;
            using (var probe = DocxFile.Open(original))
            {
                authors = [.. RevisionScanner.Scan(probe.Model).Authors];
            }

            foreach (var action in new[] { RevisionAction.Accept, RevisionAction.Reject })
            {
                var word = action.ToString().ToLowerInvariant();
                await Result($"{name}-{word}-all", action, _ => new RevisionSelector.All(), undo: 0, redo: false);
                await Result($"{name}-{word}-all-undone", action, _ => new RevisionSelector.All(), undo: 1, redo: false);
                await Result($"{name}-{word}-all-redone", action, _ => new RevisionSelector.All(), undo: 1, redo: true);
                await Result($"{name}-{word}-first", action, scan => new RevisionSelector.One(scan.Items[0]), undo: 0, redo: false);
                await Result($"{name}-{word}-middle", action, scan => new RevisionSelector.One(scan.Items[scan.Count / 2]), undo: 0, redo: false);
                await Result($"{name}-{word}-last", action, scan => new RevisionSelector.One(scan.Items[^1]), undo: 0, redo: false);
                for (var i = 0; i < authors.Length; i++)
                {
                    var author = authors[i];
                    await Result($"{name}-{word}-author{i}", action, _ => new RevisionSelector.ByAuthor(author), undo: 0, redo: false);
                }

                async Task Result(string file, RevisionAction what, Func<RevisionScan, RevisionSelector> pick, int undo, bool redo)
                {
                    using var docx = DocxFile.Open(original);
                    var editor = new TextEditor(docx.Model, (_, _) => ProjectionHost.Plain);
                    var scan = RevisionScanner.Scan(docx.Model);
                    EditResult? result = null;
                    if (pick(scan) is RevisionSelector.One)
                    {
                        // The first of the items, counting on from there, that resolves (a move half that cannot, a mark with nothing behind it, is refused).
                        var start = scan.Items.ToList().FindIndex(i => ReferenceEquals(i, ((RevisionSelector.One)pick(scan)).Item));
                        for (var k = 0; k < scan.Count && result is null; k++)
                        {
                            result = editor.ResolveRevisions(what, new RevisionSelector.One(scan.Items[(start + k) % scan.Count]));
                        }
                    }
                    else
                    {
                        result = editor.ResolveRevisions(what, pick(scan));
                    }

                    Assert.NotNull(result);
                    for (var u = 0; u < undo; u++)
                    {
                        Assert.NotNull(editor.History.Undo());
                    }

                    if (redo)
                    {
                        Assert.NotNull(editor.History.Redo());
                    }

                    await docx.SaveAsync(Path.Combine(folder!, file + ".docx"), token);
                    File.WriteAllLines(Path.Combine(folder!, file + ".texts"), Paragraphs(docx.Model.Body.Blocks).Where(t => t.Length > 0));
                }
            }
        }
    }

    private static IEnumerable<string> Paragraphs(IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph paragraph:
                    yield return Raffica.Write.Tests.Layout.TestEdit.TextOf(paragraph);
                    break;
                case Table table:
                    foreach (var text in table.Rows.OfType<TableRow>().SelectMany(r => r.Items.OfType<TableCell>()).SelectMany(c => Paragraphs(c.Blocks)))
                    {
                        yield return text;
                    }

                    break;
                case ContentControlBlock control:
                    foreach (var text in Paragraphs(control.Content))
                    {
                        yield return text;
                    }

                    break;
            }
        }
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
