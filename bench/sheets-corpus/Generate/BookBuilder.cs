using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace SheetsCorpus.Generate;

/// <summary>A workbook made of the XML of its parts. The order of the calls is the order of the sheets.</summary>
internal sealed class BookBuilder
{
    public const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public const string Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private const string TypePrefix = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
    private const string WorkbookPart = "xl/workbook.xml";

    private readonly StringBuilder _sheets = new();
    private int _sheetCount;

    public BookBuilder()
    {
        Package.Relate(string.Empty, Rel + "/officeDocument", WorkbookPart);
        Package.Relate(string.Empty, "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties", "docProps/core.xml");
        Package.Relate(string.Empty, Rel + "/extended-properties", "docProps/app.xml");
        Package.Part("docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml", """
            <cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><dc:creator>sheets-corpus</dc:creator><dcterms:created xsi:type="dcterms:W3CDTF">2026-01-01T00:00:00Z</dcterms:created><dcterms:modified xsi:type="dcterms:W3CDTF">2026-01-01T00:00:00Z</dcterms:modified></cp:coreProperties>
            """);
        Package.Part("docProps/app.xml", "application/vnd.openxmlformats-officedocument.extended-properties+xml", """
            <Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties"><Application>sheets-corpus</Application></Properties>
            """);
        Package.Part(WorkbookPart, TypePrefix + "sheet.main+xml", writer => writer.Write($"<workbook xmlns=\"{Main}\" xmlns:r=\"{Rel}\">{Before}<sheets>{_sheets}</sheets>{After}</workbook>"));
    }

    public PackageBuilder Package { get; } = new();

    public SharedStringList Strings { get; } = new();

    /// <summary>The inner XML of the styles part.</summary>
    public string Styles { get; set; } = StyleSheets.Plain;

    /// <summary>What stands in front of the sheets in the workbook part.</summary>
    public string Before { get; set; } = "<bookViews><workbookView xWindow=\"0\" yWindow=\"0\" windowWidth=\"24000\" windowHeight=\"12000\"/></bookViews>";

    /// <summary>What stands behind them.</summary>
    public string After { get; set; } = string.Empty;

    /// <summary>The name of the part the next sheet will have.</summary>
    public string NextSheetPart => string.Create(CultureInfo.InvariantCulture, $"xl/worksheets/sheet{_sheetCount + 1}.xml");

    /// <param name="name">The name of the sheet.</param>
    /// <param name="cells">Writes the rows.</param>
    /// <param name="before">The elements in front of the cells.</param>
    /// <param name="after">The elements behind them.</param>
    /// <param name="state">hidden or veryHidden.</param>
    /// <param name="attributes">More attributes of the root element, declarations of prefixes too.</param>
    public void Sheet(string name, Action<CellWriter> cells, string before = "", string after = "", string? state = null, string attributes = "")
    {
        AddSheet(NextSheetPart, "worksheet", name, state, writer =>
        {
            writer.Write($"<worksheet xmlns=\"{Main}\" xmlns:r=\"{Rel}\"{attributes}>{before}<sheetData>");
            var target = new CellWriter(writer, Strings);
            cells(target);
            target.End();
            writer.Write($"</sheetData>{after}</worksheet>");
        });
    }

    public void ChartSheet(string name, string part, string xml) => AddSheet(part, "chartsheet", name, null, writer => writer.Write(xml));

    /// <summary>Adds a part that belongs to the workbook, such as xl/metadata.xml.</summary>
    public void Attach(string part, string contentType, string relationship, string xml)
    {
        Package.Part(part, TypePrefix + contentType, xml);
        Package.Relate(WorkbookPart, Rel + "/" + relationship, part);
    }

    /// <summary>Adds a part that belongs to another one and gives the id of the relationship.</summary>
    public string Attach(string owner, string part, string contentType, string relationship, string xml)
    {
        Package.Part(part, contentType, xml);
        return Package.Relate(owner, Rel + "/" + relationship, part);
    }

    public byte[] Build()
    {
        Close();
        return Package.Build();
    }

    public void Write(Stream stream, CompressionLevel level)
    {
        Close();
        Package.Write(stream, level);
    }

    private void AddSheet(string part, string kind, string name, string? state, Action<TextWriter> write)
    {
        _sheetCount++;
        Package.Part(part, TypePrefix + kind + "+xml", write);
        var id = Package.Relate(WorkbookPart, Rel + "/" + kind, part);
        var visibility = state is null ? string.Empty : $" state=\"{state}\"";
        _sheets.Append(CultureInfo.InvariantCulture, $"<sheet name=\"{SecurityElement.Escape(name)}\" sheetId=\"{_sheetCount}\"{visibility} r:id=\"{id}\"/>");
    }

    private void Close()
    {
        Attach("xl/styles.xml", "styles+xml", "styles", $"<styleSheet xmlns=\"{Main}\">{Styles}</styleSheet>");
        Package.Part("xl/sharedStrings.xml", TypePrefix + "sharedStrings+xml", Strings.Write);
        Package.Relate(WorkbookPart, Rel + "/sharedStrings", "xl/sharedStrings.xml");
    }
}

/// <summary>The shared strings, collected while the sheets are written.</summary>
internal sealed class SharedStringList
{
    private readonly Dictionary<string, int> _indexes = new(StringComparer.Ordinal);
    private readonly List<string> _items = [];
    private int _uses;

    /// <summary>The index of a plain text.</summary>
    public int Add(string text) => AddXml(CellWriter.TextXml(text));

    /// <summary>The index of an item given as the XML inside of it, for runs and phonetic text.</summary>
    public int AddXml(string xml)
    {
        _uses++;
        if (!_indexes.TryGetValue(xml, out var index))
        {
            index = _items.Count;
            _items.Add(xml);
            _indexes.Add(xml, index);
        }

        return index;
    }

    public void Write(TextWriter writer)
    {
        writer.Write(string.Create(CultureInfo.InvariantCulture, $"<sst xmlns=\"{BookBuilder.Main}\" count=\"{_uses}\" uniqueCount=\"{_items.Count}\">"));
        foreach (var item in _items)
        {
            writer.Write("<si>");
            writer.Write(item);
            writer.Write("</si>");
        }

        writer.Write("</sst>");
    }
}
