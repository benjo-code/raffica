using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Raffica.Sheets.Xlsx;

namespace SheetsCorpus;

/// <summary>
/// Whether a save without a change to the workbook left alone what it must. The packages are compared here, entry by entry, and which entries a full save writes is
/// read from the relationships of the original: what the save reports is itself checked against that and excuses nothing.
/// </summary>
internal static class EntryProof
{
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";

    /// <summary>
    /// The first thing that is wrong, with at most the name of an entry, or null. The names of the entries and their order must be the same and nothing may be reported
    /// as removed: the calculation chain is the only part a save ever leaves out, and only when a value or a formula changed. Without <paramref name="rewritesAll"/>
    /// every entry has the content it had and none is reported as written. With it exactly the workbook part, the worksheets and the styles are reported as written,
    /// and every other entry has the content it had: a table, a relationship or a content type has no reason to change when nothing in the workbook did.
    /// </summary>
    public static string? Find(string source, string saved, XlsxSaveReport report, bool rewritesAll)
    {
        ArgumentNullException.ThrowIfNull(report);
        using var before = ZipFile.OpenRead(source);
        using var after = ZipFile.OpenRead(saved);
        for (var i = 0; i < Math.Max(before.Entries.Count, after.Entries.Count); i++)
        {
            var (old, now) = (i < before.Entries.Count ? before.Entries[i].FullName : null, i < after.Entries.Count ? after.Entries[i].FullName : null);
            if (old != now)
            {
                return old is null ? $"the entry {now} is new" : $"the entry {old} is not in its place";
            }
        }

        if (report.Removed is [var removed, ..])
        {
            return $"the entry {removed} is reported as removed";
        }

        var written = rewritesAll ? WrittenByAFullSave(before) : [];
        if (report.Rewritten.FirstOrDefault(name => !written.Contains(name)) is { } unexpected)
        {
            return $"the entry {unexpected} is reported as written";
        }

        if (written.Except(report.Rewritten, StringComparer.Ordinal).Order(StringComparer.Ordinal).FirstOrDefault() is { } missing)
        {
            return $"the entry {missing} is not reported as written";
        }

        for (var i = 0; i < before.Entries.Count; i++)
        {
            var entry = before.Entries[i];
            if (!written.Contains(entry.FullName) && !Bytes(entry).AsSpan().SequenceEqual(Bytes(after.Entries[i])))
            {
                return $"the entry {entry.FullName} is changed";
            }
        }

        return null;
    }

    /// <summary>The workbook part and what it leads to as a worksheet or as the styles.</summary>
    private static HashSet<string> WrittenByAFullSave(ZipArchive package)
    {
        var workbook = Targets(package, string.Empty, "officeDocument").First();
        return [workbook, .. Targets(package, workbook, "worksheet"), .. Targets(package, workbook, "styles")];
    }

    private static IEnumerable<string> Targets(ZipArchive package, string part, string type)
    {
        var slash = part.LastIndexOf('/') + 1;
        var name = $"{part[..slash]}_rels/{part[slash..]}.rels";
        if (Entry(package, name) is not { } entry)
        {
            return [];
        }

        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var from = new Uri("http://package/" + part);
        return
        [
            .. XDocument.Load(reader).Root!.Elements()
                .Where(r => (string?)r.Attribute("Type") == Relationships + type)
                .Select(r => Entry(package, Uri.UnescapeDataString(new Uri(from, (string?)r.Attribute("Target")).AbsolutePath[1..]))?.FullName)
                .OfType<string>(),
        ];
    }

    // The names of parts do not differ by their case.
    private static ZipArchiveEntry? Entry(ZipArchive package, string name) => package.Entries.FirstOrDefault(e => e.FullName.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static byte[] Bytes(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var content = new MemoryStream();
        stream.CopyTo(content);
        return content.ToArray();
    }
}
