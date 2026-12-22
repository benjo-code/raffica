using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace SheetsTestData;

sealed record Formula(int Sheet, int Row, int Col, string Text, string? Type, string? Ref, string? Cm);

sealed class SheetInfo
{
    public string Name = "";
    public int Rows;
    public int LastRow;
    public bool Frozen;
    public int YSplit;
    public bool AutoFilter;
    public int CfRules;
    public int SharedChildren;
    public List<Formula> Formulas = [];
}

/// <summary>A streaming look at the parts of a workbook the checks need: no cell values, only the shape and the formulas.</summary>
static class XlsxRead
{
    static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace RNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static List<SheetInfo> Read(ZipArchive zip)
    {
        var wb = Load(zip, "xl/workbook.xml");
        var rels = Load(zip, "xl/_rels/workbook.xml.rels").Root!.Elements().ToDictionary(e => (string)e.Attribute("Id")!, e => (string)e.Attribute("Target")!);
        var result = new List<SheetInfo>();
        foreach (var s in wb.Root!.Element(Ns + "sheets")!.Elements(Ns + "sheet"))
        {
            var target = rels[(string)s.Attribute(RNs + "id")!];
            var info = new SheetInfo { Name = (string)s.Attribute("name")! };
            ReadSheet(zip.GetEntry("xl/" + target) ?? throw new InvalidDataException("missing part " + target), info, result.Count);
            result.Add(info);
        }
        return result;
    }

    static XDocument Load(ZipArchive zip, string name)
    {
        var e = zip.GetEntry(name) ?? throw new InvalidDataException("missing part " + name);
        using var s = e.Open();
        return XDocument.Load(s);
    }

    static void ReadSheet(ZipArchiveEntry entry, SheetInfo info, int sheetIndex)
    {
        using var stream = entry.Open();
        using var r = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        string? cellRef = null, cm = null;
        bool ok = r.Read();
        while (ok)
        {
            if (r.NodeType == XmlNodeType.Element)
            {
                switch (r.LocalName)
                {
                    case "row":
                        info.Rows++;
                        if (int.TryParse(r.GetAttribute("r"), out var rn)) info.LastRow = rn;
                        break;
                    case "c":
                        cellRef = r.GetAttribute("r");
                        cm = r.GetAttribute("cm");
                        break;
                    case "pane":
                        info.Frozen = r.GetAttribute("state") == "frozen";
                        int.TryParse(r.GetAttribute("ySplit"), out info.YSplit);
                        break;
                    case "autoFilter": info.AutoFilter = true; break;
                    case "cfRule": info.CfRules++; break;
                    case "f":
                        {
                            var type = r.GetAttribute("t");
                            var fref = r.GetAttribute("ref");
                            var text = r.ReadElementContentAsString();
                            if (text.Length > 0)
                            {
                                var (col, row) = Cell.Parse(cellRef!);
                                info.Formulas.Add(new Formula(sheetIndex, row, col, text, type, fref, cm));
                            }
                            else info.SharedChildren++;
                            ok = !r.EOF;
                            continue;
                        }
                }
            }
            ok = r.Read();
        }
    }
}

static class Cell
{
    /// <summary>"AB12" to (column 1-based, row 1-based).</summary>
    public static (int Col, int Row) Parse(string a1)
    {
        int i = 0, col = 0;
        while (i < a1.Length && char.IsAsciiLetter(a1[i])) col = col * 26 + (char.ToUpperInvariant(a1[i++]) - 'A' + 1);
        return (col, int.Parse(a1.AsSpan(i)));
    }

    public static string Letters(int col)
    {
        var s = "";
        for (; col > 0; col = (col - 1) / 26) s = (char)('A' + (col - 1) % 26) + s;
        return s;
    }

    public static string A1(int col, int row) => Letters(col) + row;
}
