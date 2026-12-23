using System.IO.Compression;
using System.Text;
using System.Xml;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Support;

/// <summary>Saves a workbook into a folder of its own and looks at what came out.</summary>
internal sealed class SavedPackage
{
    private readonly Dictionary<string, byte[]> _entries = new(StringComparer.Ordinal);

    public SavedPackage(byte[] bytes)
    {
        Bytes = bytes;
        using var zip = new ZipArchive(new MemoryStream(bytes));
        foreach (var entry in zip.Entries)
        {
            using var content = new MemoryStream();
            using var stream = entry.Open();
            stream.CopyTo(content);
            _entries.Add(entry.FullName, content.ToArray());
            Names.Add(entry.FullName);
        }
    }

    public byte[] Bytes { get; }

    public List<string> Names { get; } = [];

    public XlsxSaveReport? Report { get; private init; }

    public byte[] this[string name] => _entries[name];

    public static async Task<SavedPackage> SaveAsync(XlsxFile file, XlsxSaveOptions? options = null)
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "saved.xlsx");
        var report = await file.SaveAsync(path, options, TestContext.Current.CancellationToken);
        Assert.Equal(["saved.xlsx"], Directory.GetFileSystemEntries(folder.Path).Select(p => Path.GetFileName(p)!));
        return new SavedPackage(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken)) { Report = report };
    }

    public string Text(string name) => Encoding.UTF8.GetString(this[name]);

    /// <summary>A part through a reader that knows nothing of ours and is strict.</summary>
    public XmlDocument Load(string name)
    {
        var document = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
        document.Load(new MemoryStream(this[name]));
        return document;
    }

    /// <summary>The names of the children of the root of a part.</summary>
    public string[] Children(string name) => [.. Load(name).DocumentElement!.ChildNodes.OfType<XmlElement>().Select(e => e.LocalName)];

    /// <summary>The saved file, read to its end.</summary>
    public XlsxFile Open()
    {
        var file = XlsxFile.Open(Bytes);
        file.ReadAll(TestContext.Current.CancellationToken);
        return file;
    }

    /// <summary>The entries that are not as they were in <paramref name="before"/>, the added ones included, after a check that the order is the same.</summary>
    public string[] ChangedSince(byte[] before)
    {
        var old = new SavedPackage(before);
        Assert.Equal(old.Names.Where(Names.Contains), Names.Where(old.Names.Contains));
        return [.. Names.Where(n => !old.Names.Contains(n) || !old[n].AsSpan().SequenceEqual(this[n]))];
    }

    /// <summary>Checks that the saved file holds what the workbook in memory does.</summary>
    public void AssertHolds(Workbook expected)
    {
        using var file = Open();
        Assert.Empty(WorkbookComparer.Differences(expected, file.Workbook));
    }
}
