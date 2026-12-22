using System.Globalization;
using System.IO.Compression;
using System.Xml;
using Engine.Common;

namespace GridSpike;

/// <summary>
/// What the grid needs of an XLSX sheet beyond the cells (spike 2's reader skips it): column widths, custom row heights, the frozen
/// pane, merged cells and the conditional formatting with the colours of its <c>dxf</c> entries, plus per cell format the number
/// format and whether its font is bold. One <see cref="XmlReader"/> pass over the sheet part and one over the styles part.
/// </summary>
public sealed class XlsxExtras
{
    public double[] ColumnWidths { get; private set; } = [];
    public Dictionary<int, double> RowHeights { get; } = new();
    public int FrozenRows { get; private set; }
    public int FrozenCols { get; private set; }
    public List<Merge> Merges { get; } = [];
    public ColourRules Rules { get; private set; } = ColourRules.None;
    public bool[] BoldXf { get; private set; } = [];
    public int[] NumFmtIds { get; private set; } = [];

    public static XlsxExtras Read(string path, string sheetPart)
    {
        var x = new XlsxExtras();
        using var zip = ZipFile.OpenRead(path);
        var dxfs = new List<(uint Fill, uint Ink)>();
        if (zip.GetEntry("xl/styles.xml") is { } styles) using (var s = styles.Open()) x.ReadStyles(s, dxfs);
        var entry = zip.GetEntry(sheetPart.TrimStart('/')) ?? throw new InvalidDataException("no sheet part " + sheetPart);
        using (var s = entry.Open()) x.ReadSheet(s, dxfs);
        return x;
    }

    static XmlReaderSettings Settings => new() { IgnoreWhitespace = true, IgnoreComments = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    void ReadStyles(Stream s, List<(uint Fill, uint Ink)> dxfs)
    {
        var fontBold = new List<bool>();
        var bold = new List<bool>();
        var fmt = new List<int>();
        using var r = XmlReader.Create(s, Settings);
        string section = "";
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element) continue;
            switch (r.LocalName)
            {
                case "fonts": case "cellXfs": case "dxfs": case "cellStyleXfs": section = r.LocalName; break;
                case "font" when section == "fonts":
                    {
                        bool b = false;
                        if (!r.IsEmptyElement)
                        {
                            using var sub = r.ReadSubtree();
                            while (sub.Read()) if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "b" && sub.GetAttribute("val") is not ("0" or "false")) b = true;
                        }
                        fontBold.Add(b);
                        break;
                    }
                case "xf" when section == "cellXfs":
                    {
                        int fontId = int.Parse(r.GetAttribute("fontId") ?? "0", CultureInfo.InvariantCulture);
                        bold.Add(fontId < fontBold.Count && fontBold[fontId]);
                        fmt.Add(int.Parse(r.GetAttribute("numFmtId") ?? "0", CultureInfo.InvariantCulture));
                        break;
                    }
                case "dxf" when section == "dxfs":
                    {
                        uint fill = 0, ink = 0;
                        if (!r.IsEmptyElement)
                        {
                            using var sub = r.ReadSubtree();
                            string inside = "";
                            while (sub.Read())
                            {
                                if (sub.NodeType != XmlNodeType.Element) continue;
                                if (sub.LocalName is "font" or "fill") inside = sub.LocalName;
                                else if (sub.LocalName == "color" && inside == "font") ink = Argb(sub.GetAttribute("rgb"));
                                else if (sub.LocalName is "bgColor" && inside == "fill") fill = Argb(sub.GetAttribute("rgb"));
                                else if (sub.LocalName is "fgColor" && inside == "fill" && fill == 0) fill = Argb(sub.GetAttribute("rgb"));
                            }
                        }
                        dxfs.Add((fill, ink));
                        break;
                    }
            }
        }
        BoldXf = [.. bold];
        NumFmtIds = [.. fmt];
    }

    static uint Argb(string? rgb) => rgb is { Length: 8 } ? uint.Parse(rgb, NumberStyles.HexNumber, CultureInfo.InvariantCulture)
        : rgb is { Length: 6 } ? 0xFF000000 | uint.Parse(rgb, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0;

    void ReadSheet(Stream s, List<(uint Fill, uint Ink)> dxfs)
    {
        var widths = new List<double>();
        var rules = new List<CfRule>();
        using var r = XmlReader.Create(s, Settings);
        string[]? sqref = null;
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element) continue;
            switch (r.LocalName)
            {
                case "pane" when r.GetAttribute("state") is "frozen" or "frozenSplit":
                    FrozenRows = (int)double.Parse(r.GetAttribute("ySplit") ?? "0", CultureInfo.InvariantCulture);
                    FrozenCols = (int)double.Parse(r.GetAttribute("xSplit") ?? "0", CultureInfo.InvariantCulture);
                    break;
                case "col":
                    {
                        int min = int.Parse(r.GetAttribute("min")!, CultureInfo.InvariantCulture), max = int.Parse(r.GetAttribute("max")!, CultureInfo.InvariantCulture);
                        double w = GridSheet.ExcelWidthToDip(double.Parse(r.GetAttribute("width") ?? "8.43", CultureInfo.InvariantCulture));
                        if (r.GetAttribute("hidden") is "1" or "true") w = 0.0001;
                        max = Math.Min(max, 16384);
                        while (widths.Count < max) widths.Add(0);
                        for (int c = min; c <= max; c++) widths[c - 1] = w;
                        break;
                    }
                case "row":
                    if (r.GetAttribute("customHeight") is "1" or "true" && r.GetAttribute("ht") is { } ht)
                    {
                        int row = int.Parse(r.GetAttribute("r")!, CultureInfo.InvariantCulture) - 1;
                        RowHeights[row] = double.Parse(ht, CultureInfo.InvariantCulture) * 96 / 72;
                    }
                    break;
                case "mergeCell":
                    {
                        var g = CellRange.Parse(r.GetAttribute("ref")!);
                        Merges.Add(new Merge(g.Row1, g.Col1, g.Row2, g.Col2));
                        break;
                    }
                case "conditionalFormatting":
                    sqref = (r.GetAttribute("sqref") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    break;
                case "cfRule" when sqref is not null:
                    {
                        string type = r.GetAttribute("type") ?? "";
                        int dxf = int.Parse(r.GetAttribute("dxfId") ?? "-1", CultureInfo.InvariantCulture);
                        int priority = int.Parse(r.GetAttribute("priority") ?? "0", CultureInfo.InvariantCulture);
                        string op = r.GetAttribute("operator") ?? "";
                        string? formula = null;
                        if (!r.IsEmptyElement)
                        {
                            using var sub = r.ReadSubtree();
                            while (sub.Read()) if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "formula") { formula = sub.ReadElementContentAsString(); break; }
                        }
                        var (fill, ink) = dxf >= 0 && dxf < dxfs.Count ? dxfs[dxf] : (0u, 0u);
                        var ranges = sqref.Select(CellRange.Parse).ToArray();
                        if (type == "cellIs" && op == "equal" && formula is not null && Operand(formula) is { } operand)
                            rules.Add(new CfRule(CfKind.CellIsEqual, ranges, operand, fill, ink, priority));
                        else if (type == "duplicateValues")
                            rules.Add(new CfRule(CfKind.DuplicateValues, ranges, default, fill, ink, priority));
                        // other rule kinds are not drawn by the spike (the test files have none)
                        break;
                    }
            }
        }
        ColumnWidths = [.. widths];
        Rules = new ColourRules(rules);
    }

    /// <summary>A constant operand: a quoted text or a number (a formula operand is not supported by the spike).</summary>
    static CellValue? Operand(string formula)
    {
        formula = formula.Trim();
        if (formula.Length >= 2 && formula[0] == '"' && formula[^1] == '"') return CellValue.Str(formula[1..^1].Replace("\"\"", "\""));
        if (double.TryParse(formula, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return CellValue.Num(d);
        if (formula is "TRUE" or "FALSE") return CellValue.Bool(formula == "TRUE");
        return null;
    }
}
