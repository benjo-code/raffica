using System.Buffers;
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Writing;

namespace Raffica.Sheets.Xlsx;

/// <summary>
/// The package a workbook without a file starts from, made in memory. A save then does for it what it does for every other one: it writes what the model says and has
/// the result compared with this package and with the workbook.
/// </summary>
internal static class NewWorkbook
{
    /// <summary>The usual height of a row, 20 pixels.</summary>
    private const string SheetFormat = "<sheetFormatPr defaultRowHeight=\"15\"/>";

    private const string WorkbookType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
    private const string WorksheetType = "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";
    private const string ThemeType = "application/vnd.openxmlformats-officedocument.theme+xml";
    private const string Declaration = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";
    private const string PageMargins = "<pageMargins left=\"0.7\" right=\"0.7\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/>";
    private const int MaxNameLength = 31;

    // What Excel numbers the two papers.
    private const int LetterPaper = 1;
    private const int A4Paper = 9;

    // The font of every program that has Excel's older default, and the one Raffica draws with a font of the same widths on every system.
    private const string Styles = Declaration + $"""
        <styleSheet xmlns="{Names.Main}"><fonts count="1"><font><sz val="11"/><color theme="1"/><name val="Calibri"/><family val="2"/><scheme val="minor"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles><dxfs count="0"/><tableStyles count="0" defaultTableStyle="TableStyleMedium2" defaultPivotStyle="PivotStyleLight16"/></styleSheet>
        """;

    // The colours and fonts of Office 2013 to 2022, which belong to Calibri. The schema wants three of each kind of line, fill and effect.
    private const string Theme = Declaration + $"""
        <a:theme xmlns:a="{Names.Drawing}" name="Office"><a:themeElements><a:clrScheme name="Office"><a:dk1><a:sysClr val="windowText" lastClr="000000"/></a:dk1><a:lt1><a:sysClr val="window" lastClr="FFFFFF"/></a:lt1><a:dk2><a:srgbClr val="44546A"/></a:dk2><a:lt2><a:srgbClr val="E7E6E6"/></a:lt2><a:accent1><a:srgbClr val="4472C4"/></a:accent1><a:accent2><a:srgbClr val="ED7D31"/></a:accent2><a:accent3><a:srgbClr val="A5A5A5"/></a:accent3><a:accent4><a:srgbClr val="FFC000"/></a:accent4><a:accent5><a:srgbClr val="5B9BD5"/></a:accent5><a:accent6><a:srgbClr val="70AD47"/></a:accent6><a:hlink><a:srgbClr val="0563C1"/></a:hlink><a:folHlink><a:srgbClr val="954F72"/></a:folHlink></a:clrScheme><a:fontScheme name="Office"><a:majorFont><a:latin typeface="Calibri Light"/><a:ea typeface=""/><a:cs typeface=""/></a:majorFont><a:minorFont><a:latin typeface="Calibri"/><a:ea typeface=""/><a:cs typeface=""/></a:minorFont></a:fontScheme><a:fmtScheme name="Office"><a:fillStyleLst>{Fill}{Fill}{Fill}</a:fillStyleLst><a:lnStyleLst><a:ln w="6350">{Fill}</a:ln><a:ln w="12700">{Fill}</a:ln><a:ln w="19050">{Fill}</a:ln></a:lnStyleLst><a:effectStyleLst>{Effect}{Effect}{Effect}</a:effectStyleLst><a:bgFillStyleLst>{Fill}{Fill}{Fill}</a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>
        """;

    private const string Fill = "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>";
    private const string Effect = "<a:effectStyle><a:effectLst/></a:effectStyle>";

    private static readonly SearchValues<char> s_notInName = SearchValues.Create(@":\/?*[]");

    // The date Office gives every entry.
    private static readonly DateTimeOffset s_noDate = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The package of a workbook with one empty sheet and the styles, theme and page of a blank one.</summary>
    public static byte[] Blank(string sheetName, bool letter)
    {
        CheckNames([sheetName]);
        var paper = (letter ? LetterPaper : A4Paper).ToString(CultureInfo.InvariantCulture);
        var sheet = Worksheet($"<sheetViews><sheetView tabSelected=\"1\" workbookViewId=\"0\"/></sheetViews>{SheetFormat}", $"{PageMargins}<pageSetup paperSize=\"{paper}\" orientation=\"portrait\"/>");
        return Package([(sheetName, SheetVisibility.Visible)], sheet, activeSheet: 0, date1904: false, Workbook.NewCompatibilityVersion, hasLook: true);
    }

    /// <summary>The package for a workbook that was made without one. Its sheets are empty here and it has no styles: the first save writes both.</summary>
    public static byte[] For(Workbook workbook)
    {
        if (workbook.Unknown.Elements.Count > 0 || workbook.Unknown.RootAttributes.Count > 0)
        {
            throw new ArgumentException("The workbook belongs to a file already.", nameof(workbook));
        }

        if (!workbook.Sheets.Any(s => s.Visibility == SheetVisibility.Visible) || workbook.Sheets.Any(s => s.Kind != SheetKind.Cells))
        {
            throw new ArgumentException("A workbook needs a visible sheet, and only sheets of cells can be written.", nameof(workbook));
        }

        CheckNames([.. workbook.Sheets.Select(s => s.Name)]);
        return Package(
            [.. workbook.Sheets.Select(s => (s.Name, s.Visibility))],
            Worksheet(SheetFormat, PageMargins),
            workbook.ActiveSheet,
            workbook.Date1904,
            workbook.CompatibilityVersion,
            hasLook: false);
    }

    /// <summary>Gives a sheet of a workbook made without a package what its part has here besides the cells.</summary>
    public static void FillSheet(Worksheet sheet, string partName, XlsxLimits limits)
    {
        PartWriter.FillRoot(sheet.Unknown);
        foreach (var (name, xml) in new[] { ("sheetFormatPr", SheetFormat), ("pageMargins", PageMargins) })
        {
            if (!sheet.Unknown.Elements.Any(e => e.LocalName == name))
            {
                sheet.Unknown.Elements.Fill(new UnknownElement(name, Fragment.Normalize(xml, partName, limits)));
            }
        }
    }

    /// <summary>
    /// Whether a file is there that holds something and is no package. A new workbook never takes its place: it can be the only copy of the text file the workbook was
    /// read from, whatever its name is. An empty file is nothing to lose, and some file dialogs make one.
    /// </summary>
    public static bool IsOtherFile(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        Span<byte> start = stackalloc byte[4];
        int length;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            length = file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }

        // A zip begins with its first entry, or with its end when it has none. "PK" alone can be the name of a column.
        return length > 0 && !start[..length].SequenceEqual("PK\x03\x04"u8) && !start[..length].SequenceEqual("PK\x05\x06"u8);
    }

    // What Excel asks of the name of a sheet. No message holds one.
    private static void CheckNames(IReadOnlyList<string> names)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            if (name is not { Length: > 0 and <= MaxNameLength } || name.AsSpan().ContainsAny(s_notInName) || name.Any(char.IsControl) || name[0] == '\'' || name[^1] == '\'')
            {
                throw new ArgumentException("Excel does not take the name of a sheet.");
            }

            if (!known.Add(name))
            {
                throw new ArgumentException("Two sheets have the same name.");
            }
        }
    }

    private static string Worksheet(string before, string after) =>
        $"{Declaration}<worksheet xmlns=\"{Names.Main}\"><dimension ref=\"A1\"/>{before}<sheetData/>{after}</worksheet>";

    private static byte[] Package(IReadOnlyList<(string Name, SheetVisibility Visibility)> sheets, string worksheet, int activeSheet, bool date1904, int version, bool hasLook)
    {
        var types = new StringBuilder(Declaration)
            .Append(CultureInfo.InvariantCulture, $"<Types xmlns=\"{Names.ContentTypes}\">")
            .Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>")
            .Append(Override("workbook.xml", WorkbookType));
        var relationships = new StringBuilder(Declaration).Append(CultureInfo.InvariantCulture, $"<Relationships xmlns=\"{Names.PackageRelationships}\">");
        var list = new StringBuilder();
        for (var i = 0; i < sheets.Count; i++)
        {
            var (id, file) = (i + 1, SheetFile(i));
            var state = sheets[i].Visibility switch
            {
                SheetVisibility.Hidden => " state=\"hidden\"",
                SheetVisibility.VeryHidden => " state=\"veryHidden\"",
                _ => string.Empty,
            };
            list.Append(CultureInfo.InvariantCulture, $"<sheet name=\"{SecurityElement.Escape(XmlText.Escape(sheets[i].Name))}\" sheetId=\"{id}\"{state} r:id=\"rId{id}\"/>");
            relationships.Append(Relationship(id, Names.WorksheetType, file));
            types.Append(Override(file, WorksheetType));
        }

        if (hasLook)
        {
            relationships.Append(Relationship(sheets.Count + 1, Names.ThemeType, "theme/theme1.xml")).Append(Relationship(sheets.Count + 2, Names.StylesType, "styles.xml"));
            types.Append(Override("theme/theme1.xml", ThemeType)).Append(Override("styles.xml", Names.StylesContentType));
        }

        var first = activeSheet > 0 ? $" activeTab=\"{activeSheet.ToString(CultureInfo.InvariantCulture)}\"" : string.Empty;
        var extensions = version > 0
            ? "<extLst><ext uri=\"{D14903EA-33C4-47F7-8F05-3474C54BE107}\" xmlns:xlwcv=\"http://schemas.microsoft.com/office/spreadsheetml/2024/workbookCompatibilityVersion\">"
                + $"<xlwcv:version setVersion=\"{version.ToString(CultureInfo.InvariantCulture)}\"/></ext></extLst>"
            : string.Empty;
        var workbook = $"{Declaration}<workbook xmlns=\"{Names.Main}\" xmlns:r=\"{Names.Relationships}\"><workbookPr{(date1904 ? " date1904=\"1\"" : string.Empty)}/>"
            + $"<bookViews><workbookView{first}/></bookViews><sheets>{list}</sheets>{extensions}</workbook>";

        using var package = new MemoryStream();
        using (var zip = new ZipArchive(package, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add("[Content_Types].xml", types.Append("</Types>").ToString());
            Add("_rels/.rels", $"{Declaration}<Relationships xmlns=\"{Names.PackageRelationships}\">{Relationship(1, Names.OfficeDocumentType, "xl/workbook.xml")}</Relationships>");
            Add("xl/workbook.xml", workbook);
            Add("xl/_rels/workbook.xml.rels", relationships.Append("</Relationships>").ToString());
            for (var i = 0; i < sheets.Count; i++)
            {
                Add("xl/" + SheetFile(i), worksheet);
            }

            if (hasLook)
            {
                Add("xl/theme/theme1.xml", Theme);
                Add("xl/styles.xml", Styles);
            }

            void Add(string name, string content)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = s_noDate;
                using var stream = entry.Open();
                stream.Write(Encoding.UTF8.GetBytes(content));
            }
        }

        return package.ToArray();
    }

    private static string SheetFile(int index) => $"worksheets/sheet{(index + 1).ToString(CultureInfo.InvariantCulture)}.xml";

    private static string Override(string file, string type) => $"<Override PartName=\"/xl/{file}\" ContentType=\"{type}\"/>";

    private static string Relationship(int id, string type, string target) => $"<Relationship Id=\"rId{id.ToString(CultureInfo.InvariantCulture)}\" Type=\"{type}\" Target=\"{target}\"/>";
}
