using System.Globalization;
using System.Xml;
using DocumentFormat.OpenXml.Packaging;

namespace Engine.Common;

/// <summary>
/// Reads a workbook's cells, formulas and cached values through the Open XML SDK's package layer and an XmlReader per part
/// (not timed for the engines). Shared formulas are expanded to each cell's own text; the cells of a spill range other than
/// its anchor are results, not inputs, and come back apart from the input.
/// </summary>
public static class WorkbookLoader
{
    const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static WorkbookInput Read(string xlsxPath) => ReadFull(xlsxPath).Input;

    public static LoadedWorkbook ReadFull(string xlsxPath)
    {
        using var doc = SpreadsheetDocument.Open(xlsxPath, false);
        var wbPart = doc.WorkbookPart ?? throw new InvalidDataException("no workbook part");
        var sheets = new List<(string Name, string Rid)>();
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var localNames = new List<(int Sheet, string Name, string Text)>();
        using (var s = wbPart.GetStream())
        using (var r = XmlReader.Create(s, Settings))
        {
            bool more = r.Read();
            while (more)
            {
                if (r.NodeType == XmlNodeType.Element && r.NamespaceURI == Main && r.LocalName == "definedName")
                {
                    var name = r.GetAttribute("name")!;
                    var local = r.GetAttribute("localSheetId");
                    var text = r.ReadElementContentAsString();   // leaves the reader on the next node
                    if (local is null) names[name] = text;
                    else localNames.Add((int.Parse(local, CultureInfo.InvariantCulture), name, text));
                    more = !r.EOF;
                    continue;
                }
                if (r.NodeType == XmlNodeType.Element && r.NamespaceURI == Main && r.LocalName == "sheet")
                    sheets.Add((r.GetAttribute("name")!, r.GetAttribute("id", RelNs)!));
                more = r.Read();
            }
        }
        foreach (var (sheet, name, text) in localNames)
            if (sheet < sheets.Count) names[sheets[sheet].Name + "!" + name] = text;

        var sst = ReadSharedStrings(wbPart.SharedStringTablePart);
        var result = new List<SheetInput>();
        var spills = new List<SpillInfo>();
        var spilled = new List<(int, CellInput)>();
        for (int i = 0; i < sheets.Count; i++)
        {
            var part = (WorksheetPart)wbPart.GetPartById(sheets[i].Rid);
            var cells = new ChunkedList<CellInput>();
            using (var s = part.GetStream()) ReadSheet(s, i, sst, cells, spills, spilled);
            result.Add(new SheetInput(sheets[i].Name, cells));
        }
        return new LoadedWorkbook(new WorkbookInput(result, names), spills, spilled);
    }

    static readonly XmlReaderSettings Settings = new() { DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = false, IgnoreComments = true };

    static string[] ReadSharedStrings(SharedStringTablePart? part)
    {
        if (part is null) return [];
        var list = new List<string>();
        using var s = part.GetStream();
        using var r = XmlReader.Create(s, Settings);
        var sb = new System.Text.StringBuilder();
        int depthRph = -1;
        bool more = r.Read();
        while (more)
        {
            if (r.NodeType == XmlNodeType.Element && r.LocalName == "t" && depthRph < 0 && !r.IsEmptyElement)
            {
                sb.Append(r.ReadElementContentAsString());   // leaves the reader on the next node
                more = !r.EOF;
                continue;
            }
            if (r.NodeType == XmlNodeType.Element && r.LocalName == "si") { sb.Clear(); if (r.IsEmptyElement) list.Add(""); }
            else if (r.NodeType == XmlNodeType.Element && r.LocalName == "rPh" && !r.IsEmptyElement) depthRph = r.Depth;
            else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "rPh" && r.Depth == depthRph) depthRph = -1;
            else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "si") list.Add(sb.ToString());
            more = r.Read();
        }
        return list.ToArray();
    }

    static void ReadSheet(Stream s, int sheet, string[] sst, ChunkedList<CellInput> cells, List<SpillInfo> spills, List<(int, CellInput)> spilled)
    {
        using var r = XmlReader.Create(s, Settings);
        var shared = new Dictionary<string, (int Row, int Col, string Text)>(StringComparer.Ordinal);
        int firstSpill = spills.Count;
        int row = -1, col = -1;
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element) continue;
            if (r.LocalName == "row")
            {
                var rr = r.GetAttribute("r");
                row = rr is null ? row + 1 : int.Parse(rr, CultureInfo.InvariantCulture) - 1;
                col = -1;
                continue;
            }
            if (r.LocalName != "c") continue;
            var refText = r.GetAttribute("r");
            if (refText is not null && A1.TryParse(refText, out int pr, out int pc)) { row = pr; col = pc; }
            else col++;
            var type = r.GetAttribute("t");
            if (r.IsEmptyElement) continue;

            string? vText = null, formula = null, inline = null;
            int depth = r.Depth;
            bool advance = true;
            while (true)
            {
                if (advance && !r.Read()) break;
                advance = true;
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) break;
                if (r.NodeType != XmlNodeType.Element) continue;
                switch (r.LocalName)
                {
                    case "v":
                        if (r.IsEmptyElement) vText = "";
                        else { vText = r.ReadElementContentAsString(); advance = false; }
                        break;
                    case "f":
                        {
                            var ft = r.GetAttribute("t");
                            var fref = r.GetAttribute("ref");
                            var si = r.GetAttribute("si");
                            string text = "";
                            if (!r.IsEmptyElement) { text = r.ReadElementContentAsString(); advance = false; }
                            if (ft == "shared" && si is not null)
                            {
                                if (text.Length > 0) { shared[si] = (row, col, text); formula = text; }
                                else if (shared.TryGetValue(si, out var m)) formula = FormulaShift.Shift(m.Text, row - m.Row, col - m.Col);
                            }
                            else
                            {
                                formula = text;
                                if (ft == "array" && fref is not null && TryRange(fref, out int r1, out int c1, out int r2, out int c2) && (r2 > r1 || c2 > c1))
                                    spills.Add(new SpillInfo(sheet, r1, c1, r2 - r1 + 1, c2 - c1 + 1));
                            }
                            break;
                        }
                    case "is":
                        {
                            if (r.IsEmptyElement) { inline = ""; break; }
                            var sb = new System.Text.StringBuilder();
                            int d2 = r.Depth;
                            bool adv2 = true;
                            while (true)
                            {
                                if (adv2 && !r.Read()) break;
                                adv2 = true;
                                if (r.NodeType == XmlNodeType.EndElement && r.Depth == d2) break;
                                if (r.NodeType == XmlNodeType.Element && r.LocalName == "t" && !r.IsEmptyElement) { sb.Append(r.ReadElementContentAsString()); adv2 = false; }
                            }
                            inline = sb.ToString();
                            break;
                        }
                }
            }

            var value = Value(type, vText, inline, sst);
            if (formula is not null && formula.Length == 0) formula = null;
            var cell = new CellInput(row, col, value, formula);
            if (formula is null && InSpill(spills, firstSpill, sheet, row, col)) { spilled.Add((sheet, cell)); continue; }
            if (formula is null && value.IsEmpty) continue;
            cells.Add(cell);
        }
    }

    static bool InSpill(List<SpillInfo> spills, int from, int sheet, int row, int col)
    {
        for (int i = from; i < spills.Count; i++)
        {
            var sp = spills[i];
            if (sp.Contains(sheet, row, col) && !(row == sp.Row && col == sp.Col)) return true;
        }
        return false;
    }

    static CellValue Value(string? type, string? v, string? inline, string[] sst)
    {
        switch (type)
        {
            case "s":
                return v is not null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) && idx >= 0 && idx < sst.Length
                    ? CellValue.Str(sst[idx]) : CellValue.Empty;
            case "str": return v is null ? CellValue.Empty : CellValue.Str(v);
            case "inlineStr": return inline is null ? CellValue.Empty : CellValue.Str(inline);
            case "b": return v is null ? CellValue.Empty : CellValue.Bool(v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
            case "e": return v is null ? CellValue.Empty : CellValue.Err(ErrorText.Parse(v));
            default:
                if (string.IsNullOrEmpty(v)) return CellValue.Empty;
                return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? CellValue.Num(d) : CellValue.Str(v);
        }
    }

    /// <summary>"V2:Y18969" or "A1" to zero-based corners.</summary>
    public static bool TryRange(string text, out int r1, out int c1, out int r2, out int c2)
    {
        r2 = c2 = -1;
        int colon = text.IndexOf(':');
        if (colon < 0)
        {
            bool ok = A1.TryParse(text, out r1, out c1);
            r2 = r1; c2 = c1;
            return ok;
        }
        return A1.TryParse(text.AsSpan(0, colon), out r1, out c1) & A1.TryParse(text.AsSpan(colon + 1), out r2, out c2);
    }
}
