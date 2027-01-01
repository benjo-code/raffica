namespace Raffica.Sheets.Xlsx;

/// <summary>The namespaces and relationship types of a workbook package.</summary>
internal static class Names
{
    public const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public const string StrictMain = "http://purl.oclc.org/ooxml/spreadsheetml/main";
    public const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>The namespace of the alternatives for older programs (mc:AlternateContent, mc:Ignorable).</summary>
    public const string MarkupCompatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    /// <summary>The namespace of namespace declarations.</summary>
    public const string Xmlns = "http://www.w3.org/2000/xmlns/";

    /// <summary>What the prefix xml stands for.</summary>
    public const string Xml = "http://www.w3.org/XML/1998/namespace";

    /// <summary>The namespace of a relationship part, which differs from that of the ids pointing into it.</summary>
    public const string PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";

    public const string ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";

    public const string OfficeDocumentType = Relationships + "/officeDocument";
    public const string StrictOfficeDocumentType = "http://purl.oclc.org/ooxml/officeDocument/relationships/officeDocument";
    public const string WorksheetType = Relationships + "/worksheet";
    public const string ChartsheetType = Relationships + "/chartsheet";
    public const string DialogsheetType = Relationships + "/dialogsheet";
    public const string SharedStringsType = Relationships + "/sharedStrings";
    public const string StylesType = Relationships + "/styles";
    public const string ThemeType = Relationships + "/theme";

    /// <summary>What a package has for its properties that programs count and list themselves (docProps/app.xml).</summary>
    public const string AppPropertiesType = Relationships + "/extended-properties";

    public const string AppProperties = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
    public const string VariantTypes = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";

    /// <summary>The namespace of the theme part.</summary>
    public const string Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public const string HyperlinkType = Relationships + "/hyperlink";
    public const string TableType = Relationships + "/table";
    public const string CalcChainType = Relationships + "/calcChain";

    public const string WorkbookContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
    public const string MacroWorkbookContentType = "application/vnd.ms-excel.sheet.macroEnabled.main+xml";
    public const string TemplateContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml";
    public const string MacroTemplateContentType = "application/vnd.ms-excel.template.macroEnabled.main+xml";
    public const string AddInContentType = "application/vnd.ms-excel.addin.macroEnabled.main+xml";
    public const string WorksheetContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";
    public const string StylesContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml";
    public const string RelationshipsContentType = "application/vnd.openxmlformats-package.relationships+xml";
    public const string CalcChainContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.calcChain+xml";
}
