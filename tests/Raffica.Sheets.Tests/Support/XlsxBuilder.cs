using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace Raffica.Sheets.Tests.Support;

/// <summary>Builds an XLSX package from part strings. The bytes are written entry by entry, so hostile names and parts are possible.</summary>
internal sealed class XlsxBuilder
{
    public const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public const string WorkbookType = ContentTypePrefix + "sheet.main+xml";
    public const string MacroType = "application/vnd.ms-excel.sheet.macroEnabled.main+xml";
    public const string TemplateType = ContentTypePrefix + "template.main+xml";
    public const string MacroTemplateType = "application/vnd.ms-excel.template.macroEnabled.main+xml";
    public const string AddInType = "application/vnd.ms-excel.addin.macroEnabled.main+xml";

    private const string ContentTypePrefix = "application/vnd.openxmlformats-officedocument.spreadsheetml.";

    private readonly List<(string Name, string? State, string Xml)> _sheets = [];
    private readonly Dictionary<string, (byte[] Content, string? ContentType)> _parts = new(StringComparer.Ordinal);
    private readonly List<(string From, string Type, string Target, bool External)> _relationships = [];
    private readonly List<(string Name, byte[] Content)> _raw = [];
    private string? _styles;
    private string[]? _strings;
    private string _workbookType = WorkbookType;
    private string _workbookBefore = string.Empty;
    private string _workbookAfter = string.Empty;

    /// <summary>Adds a sheet; its parts are xl/worksheets/sheet1.xml and so on.</summary>
    public XlsxBuilder Sheet(string sheetDataXml = "", string before = "", string after = "", string? name = null, string? state = null)
    {
        var xml = $"<worksheet xmlns=\"{Main}\" xmlns:r=\"{Rel}\">{before}<sheetData>{sheetDataXml}</sheetData>{after}</worksheet>";
        _sheets.Add((name ?? "Sheet" + (_sheets.Count + 1).ToString(CultureInfo.InvariantCulture), state, xml));
        return this;
    }

    public XlsxBuilder Styles(string xml)
    {
        _styles = xml;
        return this;
    }

    /// <summary>A styles part with this many cell formats.</summary>
    public XlsxBuilder Formats(int count) =>
        Styles($"<styleSheet xmlns=\"{Main}\"><cellXfs>{string.Concat(Enumerable.Repeat("<xf/>", count))}</cellXfs></styleSheet>");

    public XlsxBuilder SharedStrings(params string[] items)
    {
        _strings = items;
        return this;
    }

    /// <summary>XML of the workbook part around its sheets element (workbookPr and bookViews before, definedNames and calcPr after).</summary>
    public XlsxBuilder Workbook(string before = "", string after = "")
    {
        _workbookBefore = before;
        _workbookAfter = after;
        return this;
    }

    /// <summary>The content type of the workbook part, which says what kind of workbook the file is.</summary>
    public XlsxBuilder Type(string contentType)
    {
        _workbookType = contentType;
        return this;
    }

    /// <summary>Adds or replaces a part. With <paramref name="relFrom"/> (a part name, or "" for the package) it gets a relationship of <paramref name="relType"/>.</summary>
    public XlsxBuilder Part(string name, string content, string? contentType = null, string? relFrom = null, string? relType = null) =>
        Part(name, Encoding.UTF8.GetBytes(content), contentType, relFrom, relType);

    public XlsxBuilder Part(string name, byte[] content, string? contentType = null, string? relFrom = null, string? relType = null)
    {
        _parts[name] = (content, contentType);
        if (relFrom is not null)
        {
            Relationship(relFrom, relType ?? "urn:raffica:test", "/" + name);
        }

        return this;
    }

    public XlsxBuilder Relationship(string from, string type, string target, bool external = false)
    {
        _relationships.Add((from, type, target, external));
        return this;
    }

    /// <summary>A zip entry written as it is, after all others: a second entry of a name, or a name no part may have.</summary>
    public XlsxBuilder Entry(string name, byte[] content)
    {
        _raw.Add((name, content));
        return this;
    }

    public byte[] Build()
    {
        var parts = new Dictionary<string, (byte[] Content, string? ContentType)>(StringComparer.Ordinal);
        var relationships = new List<(string From, string Type, string Target, bool External)>();
        if (_sheets.Count == 0)
        {
            Sheet();
        }

        var sheets = new StringBuilder();
        for (var i = 0; i < _sheets.Count; i++)
        {
            var number = (i + 1).ToString(CultureInfo.InvariantCulture);
            var (name, state, xml) = _sheets[i];
            parts[$"xl/worksheets/sheet{number}.xml"] = (Encoding.UTF8.GetBytes(xml), ContentTypePrefix + "worksheet+xml");
            relationships.Add(("xl/workbook.xml", Rel + "/worksheet", $"worksheets/sheet{number}.xml", false));
            var shown = state is null ? string.Empty : $" state=\"{state}\"";
            sheets.Append(CultureInfo.InvariantCulture, $"<sheet name=\"{SecurityElement.Escape(name)}\" sheetId=\"{number}\"{shown} r:id=\"rId{number}\"/>");
        }

        var workbook = $"<workbook xmlns=\"{Main}\" xmlns:r=\"{Rel}\">{_workbookBefore}<sheets>{sheets}</sheets>{_workbookAfter}</workbook>";
        parts["xl/workbook.xml"] = (Encoding.UTF8.GetBytes(workbook), _workbookType);
        relationships.Add((string.Empty, Rel + "/officeDocument", "xl/workbook.xml", false));

        if (_styles is not null)
        {
            parts["xl/styles.xml"] = (Encoding.UTF8.GetBytes(_styles), ContentTypePrefix + "styles+xml");
            relationships.Add(("xl/workbook.xml", Rel + "/styles", "styles.xml", false));
        }

        if (_strings is not null)
        {
            var items = string.Concat(_strings.Select(s => $"<si><t xml:space=\"preserve\">{SecurityElement.Escape(s)}</t></si>"));
            parts["xl/sharedStrings.xml"] = (Encoding.UTF8.GetBytes($"<sst xmlns=\"{Main}\">{items}</sst>"), ContentTypePrefix + "sharedStrings+xml");
            relationships.Add(("xl/workbook.xml", Rel + "/sharedStrings", "sharedStrings.xml", false));
        }

        foreach (var (name, part) in _parts)
        {
            parts[name] = (part.Content, part.ContentType ?? (parts.TryGetValue(name, out var old) ? old.ContentType : null));
        }

        relationships.AddRange(_relationships);

        var types = new StringBuilder("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">")
            .Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>")
            .Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
        foreach (var (name, part) in parts.Where(p => p.Value.ContentType is not null))
        {
            types.Append(CultureInfo.InvariantCulture, $"<Override PartName=\"/{name}\" ContentType=\"{part.ContentType}\"/>");
        }

        types.Append("</Types>");

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "[Content_Types].xml", Encoding.UTF8.GetBytes(types.ToString()));
            foreach (var source in relationships.GroupBy(r => r.From, StringComparer.Ordinal))
            {
                var xml = new StringBuilder("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
                var id = 0;
                foreach (var (_, type, target, external) in source)
                {
                    var mode = external ? " TargetMode=\"External\"" : string.Empty;
                    xml.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rId{++id}\" Type=\"{type}\" Target=\"{SecurityElement.Escape(target)}\"{mode}/>");
                }

                xml.Append("</Relationships>");
                var slash = source.Key.LastIndexOf('/');
                var path = source.Key.Length == 0 ? "_rels/.rels" : $"{source.Key[..(slash + 1)]}_rels/{source.Key[(slash + 1)..]}.rels";
                Write(zip, path, Encoding.UTF8.GetBytes(xml.ToString()));
            }

            foreach (var (name, part) in parts)
            {
                Write(zip, name, part.Content);
            }

            foreach (var (name, content) in _raw)
            {
                Write(zip, name, content);
            }
        }

        return stream.ToArray();
    }

    private static void Write(ZipArchive zip, string name, byte[] content)
    {
        using var entry = zip.CreateEntry(name, CompressionLevel.SmallestSize).Open();
        entry.Write(content);
    }
}
