using System.IO.Packaging;
using System.Xml;

namespace ReadBench.Xlsx;

/// <summary>
/// The parts of a workbook through <c>System.IO.Packaging</c>: the workbook part (from the package's officeDocument
/// relationship), its sheets in workbook order with the active one, the shared strings and the styles part. Used by the
/// hand-written reader and by the raw pass, so both open the file the same way.
/// </summary>
sealed class PackageIndex : IDisposable
{
    const string OfficeDocument = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    const string SharedStringsRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings";
    const string StylesRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles";
    const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public Package Package { get; }
    public PackagePart Workbook { get; }
    public List<(string Name, Uri Part)> Sheets { get; } = [];
    public int ActiveTab { get; private set; }
    public Uri? SharedStrings { get; }
    public Uri? Styles { get; }

    PackageIndex(Package package, XmlReaderSettings settings)
    {
        Package = package;
        var root = new Uri("/", UriKind.Relative);
        var rel = package.GetRelationshipsByType(OfficeDocument).FirstOrDefault() ?? throw new InvalidDataException("no workbook relationship");
        Workbook = package.GetPart(PackUriHelper.ResolvePartUri(root, rel.TargetUri));
        foreach (var r in Workbook.GetRelationships())
        {
            if (r.TargetMode != TargetMode.Internal) continue;
            if (r.RelationshipType == SharedStringsRel) SharedStrings = PackUriHelper.ResolvePartUri(Workbook.Uri, r.TargetUri);
            else if (r.RelationshipType == StylesRel) Styles = PackUriHelper.ResolvePartUri(Workbook.Uri, r.TargetUri);
        }
        using var s = Workbook.GetStream(FileMode.Open, FileAccess.Read);
        using var x = XmlReader.Create(s, settings);
        while (x.Read())
        {
            if (x.NodeType != XmlNodeType.Element) continue;
            if (x.LocalName == "sheet")
            {
                var name = x.GetAttribute("name") ?? "";
                var id = x.GetAttribute("id", RelNs);
                if (id is null) continue;
                var target = Workbook.GetRelationship(id).TargetUri;
                Sheets.Add((name, PackUriHelper.ResolvePartUri(Workbook.Uri, target)));
            }
            else if (x.LocalName == "workbookView" && x.GetAttribute("activeTab") is { } tab && int.TryParse(tab, out int t) && ActiveTab == 0)
                ActiveTab = t;
        }
        if (ActiveTab >= Sheets.Count) ActiveTab = 0;
    }

    public static PackageIndex Open(string path, XmlReaderSettings settings)
    {
        var package = Package.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try { return new PackageIndex(package, settings); }
        catch { package.Close(); throw; }
    }

    public Stream Open(Uri part) => Package.GetPart(part).GetStream(FileMode.Open, FileAccess.Read);

    public void Dispose() => Package.Close();

    public static XmlReaderSettings Settings(XmlNameTable names) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        IgnoreWhitespace = false,
        NameTable = names,
        CloseInput = true,
    };
}
