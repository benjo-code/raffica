using System.IO.Compression;
using System.Text;

namespace SheetsTestData;

/// <summary>Writes the workbook parts as XML text the way Excel lays them out (explicit parts, shared strings, no theme, no calc chain), with fixed timestamps.</summary>
static class Xlsx
{
    const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string Head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";
    static readonly DateTimeOffset s_stamp = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    static readonly string[] s_letters = Enumerable.Range(0, 64).Select(i => Cell.Letters(i + 1)).ToArray();
    static readonly double[] s_widths = [12, 30, 9, 9, 12, 24, 12, 24, 14, 12, 10, 14, 10, 12, 12, 40];

    public static string Esc(string t)
    {
        if (t.AsSpan().IndexOfAny("&<>") < 0) return t;
        return t.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }

    sealed class Package(string path, CompressionLevel level) : IDisposable
    {
        readonly FileStream _fs = File.Create(path);
        ZipArchive? _zip;
        ZipArchive Zip => _zip ??= new ZipArchive(_fs, ZipArchiveMode.Create, true);

        public StreamWriter Open(string name)
        {
            var e = Zip.CreateEntry(name, level);
            e.LastWriteTime = s_stamp;
            return new StreamWriter(e.Open(), Enc.Utf8, 1 << 16);
        }

        public void Part(string name, string content) { using var w = Open(name); w.Write(content); }
        public void Dispose() { _zip?.Dispose(); _fs.Dispose(); }
    }

    sealed class Sst
    {
        readonly Dictionary<string, int> _map = new(StringComparer.Ordinal);
        readonly List<string> _list = [];
        int _refs;

        public int Add(string s)
        {
            _refs++;
            if (!_map.TryGetValue(s, out var i)) { i = _list.Count; _map[s] = i; _list.Add(s); }
            return i;
        }

        public void Write(StreamWriter w)
        {
            w.Write(Head);
            w.Write($"<sst xmlns=\"{Main}\" count=\"{_refs}\" uniqueCount=\"{_list.Count}\">");
            foreach (var s in _list)
            {
                bool preserve = s.Length > 0 && (char.IsWhiteSpace(s[0]) || char.IsWhiteSpace(s[^1]) || s.Contains('\n'));
                w.Write(preserve ? "<si><t xml:space=\"preserve\">" : "<si><t>");
                w.Write(Esc(s));
                w.Write("</t></si>");
            }
            w.Write("</sst>");
        }
    }

    // ---- shared parts ----------------------------------------------------------------------------------------------

    const string Styles =
        Head + "<styleSheet xmlns=\"" + Main + "\">" +
        "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font></fonts>" +
        "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>" +
        "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
        "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
        "<cellXfs count=\"4\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
        "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
        "<xf numFmtId=\"22\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
        "<xf numFmtId=\"14\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/></cellXfs>" +
        "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
        "<dxfs count=\"3\">" +
        "<dxf><font><color rgb=\"FF9C0006\"/></font><fill><patternFill><bgColor rgb=\"FFFFC7CE\"/></patternFill></fill></dxf>" +
        "<dxf><font><color rgb=\"FF9C5700\"/></font><fill><patternFill><bgColor rgb=\"FFFFEB9C\"/></patternFill></fill></dxf>" +
        "<dxf><font><color rgb=\"FF595959\"/></font><fill><patternFill><bgColor rgb=\"FFD9D9D9\"/></patternFill></fill></dxf>" +
        "</dxfs></styleSheet>";

    const string Metadata =
        Head + "<metadata xmlns=\"" + Main + "\" xmlns:xda=\"http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray\">" +
        "<metadataTypes count=\"1\"><metadataType name=\"XLDAPR\" minSupportedVersion=\"120000\" copy=\"1\" pasteAll=\"1\" pasteValues=\"1\" merge=\"1\" splitFirst=\"1\" rowColShift=\"1\" clearFormats=\"1\" clearComments=\"1\" assign=\"1\" coerce=\"1\" cellMeta=\"1\"/></metadataTypes>" +
        "<futureMetadata name=\"XLDAPR\" count=\"1\"><bk><extLst><ext uri=\"{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}\"><xda:dynamicArrayProperties fDynamic=\"1\" fCollapsed=\"0\"/></ext></extLst></bk></futureMetadata>" +
        "<cellMetadata count=\"1\"><bk><rc t=\"1\" v=\"0\"/></bk></cellMetadata></metadata>";

    static void WritePackage(Package pkg, string[] sheetNames, bool metadata, string? filterRange)
    {
        var ct = new StringBuilder(Head + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
        for (int i = 1; i <= sheetNames.Length; i++)
            ct.Append($"<Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
        ct.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
            "<Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml\"/>");
        if (metadata) ct.Append("<Override PartName=\"/xl/metadata.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml\"/>");
        ct.Append("<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>" +
            "<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/></Types>");
        pkg.Part("[Content_Types].xml", ct.ToString());
        pkg.Part("_rels/.rels", Head + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            $"<Relationship Id=\"rId1\" Type=\"{Rel}/officeDocument\" Target=\"xl/workbook.xml\"/>" +
            "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>" +
            $"<Relationship Id=\"rId3\" Type=\"{Rel}/extended-properties\" Target=\"docProps/app.xml\"/></Relationships>");
        pkg.Part("docProps/core.xml", Head + "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">" +
            "<dc:creator>sheets-testdata</dc:creator><dcterms:created xsi:type=\"dcterms:W3CDTF\">2026-01-01T00:00:00Z</dcterms:created><dcterms:modified xsi:type=\"dcterms:W3CDTF\">2026-01-01T00:00:00Z</dcterms:modified></cp:coreProperties>");
        pkg.Part("docProps/app.xml", Head + "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>sheets-testdata</Application></Properties>");

        var wb = new StringBuilder(Head + $"<workbook xmlns=\"{Main}\" xmlns:r=\"{Rel}\"><bookViews><workbookView xWindow=\"0\" yWindow=\"0\" windowWidth=\"28800\" windowHeight=\"12000\"/></bookViews><sheets>");
        for (int i = 0; i < sheetNames.Length; i++) wb.Append($"<sheet name=\"{sheetNames[i]}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
        wb.Append("</sheets>");
        if (filterRange is not null) wb.Append($"<definedNames><definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"0\" hidden=\"1\">Rules!{filterRange}</definedName></definedNames>");
        wb.Append("</workbook>");
        pkg.Part("xl/workbook.xml", wb.ToString());

        var rels = new StringBuilder(Head + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        int n = sheetNames.Length;
        for (int i = 1; i <= n; i++) rels.Append($"<Relationship Id=\"rId{i}\" Type=\"{Rel}/worksheet\" Target=\"worksheets/sheet{i}.xml\"/>");
        rels.Append($"<Relationship Id=\"rId{n + 1}\" Type=\"{Rel}/styles\" Target=\"styles.xml\"/><Relationship Id=\"rId{n + 2}\" Type=\"{Rel}/sharedStrings\" Target=\"sharedStrings.xml\"/>");
        if (metadata) rels.Append($"<Relationship Id=\"rId{n + 3}\" Type=\"{Rel}/sheetMetadata\" Target=\"metadata.xml\"/>");
        rels.Append("</Relationships>");
        pkg.Part("xl/_rels/workbook.xml.rels", rels.ToString());
        pkg.Part("xl/styles.xml", Styles);
        if (metadata) pkg.Part("xl/metadata.xml", Metadata);
    }

    // ---- cells -----------------------------------------------------------------------------------------------------

    static void Open(StreamWriter w, string dimension, bool selected, bool frozen)
    {
        w.Write(Head);
        w.Write($"<worksheet xmlns=\"{Main}\" xmlns:r=\"{Rel}\"><dimension ref=\"{dimension}\"/><sheetViews><sheetView {(selected ? "tabSelected=\"1\" " : "")}workbookViewId=\"0\">");
        if (frozen) w.Write("<pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/><selection pane=\"bottomLeft\" activeCell=\"A2\" sqref=\"A2\"/>");
        w.Write("</sheetView></sheetViews><sheetFormatPr defaultRowHeight=\"15\"/>");
    }

    const string Tail = "<pageMargins left=\"0.7\" right=\"0.7\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/></worksheet>";

    static void Num(TextWriter w, string r, string v, int style = 0) { w.Write("<c r=\""); w.Write(r); w.Write(style > 0 ? $"\" s=\"{style}\"><v>" : "\"><v>"); w.Write(v); w.Write("</v></c>"); }
    static void Str(TextWriter w, string r, int idx, int style = 0) { w.Write("<c r=\""); w.Write(r); w.Write(style > 0 ? $"\" s=\"{style}\" t=\"s\"><v>" : "\" t=\"s\"><v>"); w.Write(idx); w.Write("</v></c>"); }

    /// <summary>A formula with the placeholder cached value 0 (the file has the shape of an Excel save; real values come from a recalc).</summary>
    static void Fx(TextWriter w, string r, string formula, int style = 0, string? attrs = null, string? cm = null)
    {
        w.Write("<c r=\""); w.Write(r); w.Write('"');
        if (style > 0) w.Write($" s=\"{style}\"");
        if (cm is not null) w.Write($" cm=\"{cm}\"");
        w.Write("><f"); if (attrs is not null) w.Write(attrs); w.Write('>'); w.Write(Esc(formula)); w.Write("</f><v>0</v></c>");
    }

    /// <summary>Number or text: a plain integer or decimal in the id, port and hit count columns is a number, everything else stays text.</summary>
    static bool IsNumber(int col, string t)
    {
        if (col is not (0 or 9 or 12) || t.Length == 0 || t.Length > 15) return false;
        if (t.Length > 1 && t[0] == '0' && t[1] != '.') return false;
        int dots = 0;
        foreach (var ch in t) { if (ch == '.') dots++; else if (!char.IsAsciiDigit(ch)) return false; }
        return dots == 0 || (dots == 1 && col == 12 && t[^1] != '0' && t[0] != '.' && t[^1] != '.');
    }

    static void HeaderRow(StreamWriter w, Sst sst, int cols)
    {
        w.Write("<row r=\"1\">");
        for (int c = 0; c < cols; c++) Str(w, s_letters[c] + "1", sst.Add(Firewall.Header[c]), 1);
    }

    static void RulesCols(StreamWriter w, bool formulaColumn)
    {
        w.Write("<cols>");
        for (int c = 0; c < 16; c++) w.Write($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{s_widths[c].ToString(System.Globalization.CultureInfo.InvariantCulture)}\" customWidth=\"1\"/>");
        if (formulaColumn) w.Write("<col min=\"17\" max=\"17\" width=\"12\" customWidth=\"1\"/>");
        w.Write("</cols><sheetData>");
    }

    /// <summary>The rules sheet: frozen header row, autofilter, three conditional-formatting rules, column widths.</summary>
    static void RulesSheet(StreamWriter w, Sst sst, IReadOnlyList<string[]> rows, bool selected)
    {
        int last = rows.Count + 1;
        Open(w, $"A1:P{last}", selected, true);
        RulesCols(w, false);
        HeaderRow(w, sst, 16);
        w.Write("</row>");
        for (int i = 0; i < rows.Count; i++) DataRow(w, sst, rows[i], i + 2, null);
        w.Write("</sheetData>");
        w.Write($"<autoFilter ref=\"A1:P{last}\"/>");
        w.Write($"<conditionalFormatting sqref=\"D2:D{last}\"><cfRule type=\"cellIs\" dxfId=\"0\" priority=\"1\" operator=\"equal\"><formula>\"deny\"</formula></cfRule></conditionalFormatting>");
        w.Write($"<conditionalFormatting sqref=\"F2:F{last} H2:H{last}\"><cfRule type=\"cellIs\" dxfId=\"1\" priority=\"2\" operator=\"equal\"><formula>\"any\"</formula></cfRule></conditionalFormatting>");
        w.Write($"<conditionalFormatting sqref=\"M2:M{last}\"><cfRule type=\"cellIs\" dxfId=\"2\" priority=\"3\" operator=\"equal\"><formula>0</formula></cfRule></conditionalFormatting>");
        w.Write(Tail);
    }

    static void DataRow(StreamWriter w, Sst sst, string[] c, int xlRow, Action<StreamWriter, int>? extra)
    {
        w.Write("<row r=\""); w.Write(xlRow); w.Write("\">");
        for (int col = 0; col < 16; col++)
        {
            var t = c[col];
            if (t.Length == 0) continue;
            var r = s_letters[col] + xlRow;
            if (IsNumber(col, t)) Num(w, r, t); else Str(w, r, sst.Add(t));
        }
        extra?.Invoke(w, xlRow);
        w.Write("</row>");
    }

    // ---- the three workbooks ---------------------------------------------------------------------------------------

    public static void WriteRules(string path, IReadOnlyList<string[]> rows)
    {
        using var pkg = new Package(path, CompressionLevel.Optimal);
        WritePackage(pkg, ["Rules"], false, $"$A$1:$P${rows.Count + 1}");
        var sst = new Sst();
        using (var w = pkg.Open("xl/worksheets/sheet1.xml")) RulesSheet(w, sst, rows, true);
        using (var w = pkg.Open("xl/sharedStrings.xml")) sst.Write(w);
    }

    public static void WriteBig(string path, Func<int, string[]> row, int count)
    {
        using var pkg = new Package(path, CompressionLevel.Fastest);
        WritePackage(pkg, ["Rules"], false, null);
        var sst = new Sst();
        int last = count + 1;
        using (var w = pkg.Open("xl/worksheets/sheet1.xml"))
        {
            Open(w, $"A1:Q{last}", true, true);
            RulesCols(w, true);
            HeaderRow(w, sst, 16);
            Str(w, "Q1", sst.Add("denied hits"), 1);
            w.Write("</row>");
            for (int i = 0; i < count; i++)
                DataRow(w, sst, row(i), i + 2, (ww, r) =>
                {
                    // One shared formula: the master carries the text and the range, every other cell only the group index.
                    if (r == 2) Fx(ww, "Q2", "IF(AND(D2=\"deny\",M2>0),M2,0)", attrs: $" t=\"shared\" ref=\"Q2:Q{last}\" si=\"0\"");
                    else { ww.Write("<c r=\"Q"); ww.Write(r); ww.Write("\"><f t=\"shared\" si=\"0\"/><v>0</v></c>"); }
                });
            w.Write("</sheetData>");
            w.Write(Tail);
        }
        using (var w = pkg.Open("xl/sharedStrings.xml")) sst.Write(w);
    }

    public sealed record Spill(int Col, int Rows, int Cols, string Formula);

    /// <summary>What the Calc sheet's spilling formulas will produce, from the data: the sizes of the spill ranges.</summary>
    public static List<Spill> Spills(IReadOnlyList<string[]> rows) =>
    [
        new(22, rows.Count(r => r[3] == "deny"), 4, "_xlfn._xlws.FILTER(Rules!$A$2:$D$50001,Rules!$D$2:$D$50001=\"deny\")"),
        new(27, rows.Select(r => r[8]).Distinct().Count(), 1, "_xlfn.UNIQUE(Rules!$I$2:$I$50001)"),
        new(29, rows.Select(r => r[4]).Distinct().Count(), 1, "_xlfn._xlws.SORT(_xlfn.UNIQUE(Rules!$E$2:$E$50001))"),
        new(31, 100, 1, "_xlfn.SORTBY(Rules!$A$2:$A$101,Rules!$M$2:$M$101,-1)"),
        new(33, 10, 3, "_xlfn.SEQUENCE(10,3,1,1)"),
        new(37, 10, 1, "_xlfn.LET(_xlpm.h,Rules!$M$2:$M$11,_xlpm.w,_xlpm.h*2,_xlpm.w)"),
    ];

    public static void WriteFormulas(string path, IReadOnlyList<string[]> rows)
    {
        using var pkg = new Package(path, CompressionLevel.Optimal);
        WritePackage(pkg, ["Rules", "Lookup", "Calc"], true, $"$A$1:$P${rows.Count + 1}");
        var sst = new Sst();
        using (var w = pkg.Open("xl/worksheets/sheet1.xml")) RulesSheet(w, sst, rows, true);
        using (var w = pkg.Open("xl/worksheets/sheet2.xml")) LookupSheet(w, sst);
        using (var w = pkg.Open("xl/worksheets/sheet3.xml")) CalcSheet(w, sst, rows.Count, Spills(rows));
        using (var w = pkg.Open("xl/sharedStrings.xml")) sst.Write(w);
    }

    static void LookupSheet(StreamWriter w, Sst sst)
    {
        int n = Ports.Table.Length;
        Open(w, $"A1:E{n + 1}", false, true);
        w.Write("<cols><col min=\"1\" max=\"1\" width=\"10\" customWidth=\"1\"/><col min=\"2\" max=\"2\" width=\"16\" customWidth=\"1\"/><col min=\"4\" max=\"4\" width=\"18\" customWidth=\"1\"/><col min=\"5\" max=\"5\" width=\"12\" customWidth=\"1\"/></cols><sheetData>");
        // E2 (default service) is read by every per-rule lookup, E4 (minimum hits) by ten formulas, E6 starts the chain.
        string[] settings = ["Default service", "", "Minimum hits", "", "Chain start"];
        for (int r = 1; r <= n + 1; r++)
        {
            w.Write("<row r=\""); w.Write(r); w.Write("\">");
            if (r == 1) { Str(w, "A1", sst.Add("Port"), 1); Str(w, "B1", sst.Add("Service"), 1); Str(w, "D1", sst.Add("Setting"), 1); Str(w, "E1", sst.Add("Value"), 1); }
            else
            {
                var (port, svc) = Ports.Table[r - 2];
                Num(w, "A" + r, port.ToString()); Str(w, "B" + r, sst.Add(svc));
                if (r - 2 < settings.Length && settings[r - 2].Length > 0) Str(w, "D" + r, sst.Add(settings[r - 2]));
                if (r == 2) Str(w, "E2", sst.Add("unknown"));
                if (r == 4) Num(w, "E4", "100");
                if (r == 6) Num(w, "E6", "1");
            }
            w.Write("</row>");
        }
        w.Write("</sheetData>");
        w.Write(Tail);
    }

    static void CalcSheet(StreamWriter w, Sst sst, int ruleCount, List<Spill> spills)
    {
        int last = ruleCount + 1;
        Open(w, $"A1:AM{last}", false, true);
        w.Write("<sheetData>");
        string[] heads = ["xlookup", "vlookup", "index-match", "network", "prefix", "dashed", "length", "verdict", "running sum", "xmatch", "chain", "volatile"];
        for (int r = 1; r <= last; r++)
        {
            w.Write("<row r=\""); w.Write(r); w.Write("\">");
            if (r == 1)
            {
                for (int c = 0; c < heads.Length; c++) Str(w, s_letters[c] + "1", sst.Add(heads[c]), 1);
                Str(w, "N1", sst.Add("zone"), 1); Str(w, "O1", sst.Add("rules with hits"), 1);
                Str(w, "Q1", sst.Add("from"), 1); Str(w, "R1", sst.Add("to"), 1); Str(w, "S1", sst.Add("rules"), 1); Str(w, "T1", sst.Add("hits"), 1);
            }
            else
            {
                // per rule, columns A to J
                Fx(w, "A" + r, $"_xlfn.XLOOKUP(Rules!J{r},Lookup!$A$2:$A$1001,Lookup!$B$2:$B$1001,Lookup!$E$2)");
                Fx(w, "B" + r, $"IFERROR(VLOOKUP(Rules!J{r},Lookup!$A$2:$B$1001,2,FALSE),\"n/a\")");
                Fx(w, "C" + r, $"IFERROR(INDEX(Lookup!$B$2:$B$1001,MATCH(Rules!J{r},Lookup!$A$2:$A$1001,0)),\"n/a\")");
                Fx(w, "D" + r, $"IFERROR(LEFT(Rules!F{r},FIND(\"/\",Rules!F{r})-1),TRIM(Rules!F{r}))");
                Fx(w, "E" + r, $"IFERROR(MID(Rules!F{r},FIND(\"/\",Rules!F{r})+1,3),\"\")");
                Fx(w, "F" + r, $"SUBSTITUTE(Rules!F{r},\".\",\"-\")");
                Fx(w, "G" + r, $"LEN(TRIM(Rules!H{r}))");
                Fx(w, "H" + r, $"IF(AND(Rules!D{r}=\"deny\",Rules!M{r}>0),\"hit-deny\",IF(OR(Rules!D{r}=\"allow\",Rules!D{r}=\"drop\"),\"ok\",\"other\"))");
                Fx(w, "I" + r, $"SUM(Rules!$M$2:M{r})");
                Fx(w, "J" + r, $"IFERROR(_xlfn.XMATCH(Rules!J{r},Lookup!$A$2:$A$1001),0)");
                // K: a chain of 10,000 cells, each depending on the one before
                if (r == 2) Fx(w, "K2", "Lookup!$E$6");
                else if (r <= 10_001) Fx(w, "K" + r, $"K{r - 1}+1");
                // L: the volatile cells and what depends on them
                switch (r)
                {
                    case 2: Fx(w, "L2", "NOW()", 2); break;
                    case 3: Fx(w, "L3", "TODAY()", 3); break;
                    case 4: Fx(w, "L4", "OFFSET(Rules!$M$1,1,0)"); break;
                    case 5: Fx(w, "L5", "INDIRECT(\"Rules!M2\")"); break;
                    case 6: Fx(w, "L6", "L2-L3"); break;
                    case 7: Fx(w, "L7", "YEAR(L3)"); break;
                    case 8: Fx(w, "L8", "OFFSET(Rules!$M$1,MOD(HOUR(L2),9)+1,0)"); break;
                    case 9: Fx(w, "L9", "L4+L5"); break;
                }
                // N and O: ten formulas that read the minimum hits setting
                if (r <= 11)
                {
                    Str(w, "N" + r, sst.Add(Firewall.Zones[r - 2]));
                    Fx(w, "O" + r, $"COUNTIFS(Rules!$E$2:$E$50001,N{r},Rules!$M$2:$M$50001,\">=\"&Lookup!$E$4)");
                }
                // Q to T: one row per zone pair
                if (r <= 101)
                {
                    Str(w, "Q" + r, sst.Add(Firewall.Zones[(r - 2) / 10]));
                    Str(w, "R" + r, sst.Add(Firewall.Zones[(r - 2) % 10]));
                    Fx(w, "S" + r, $"COUNTIFS(Rules!$E$2:$E$50001,Q{r},Rules!$G$2:$G$50001,R{r})");
                    Fx(w, "T" + r, $"SUMIFS(Rules!$M$2:$M$50001,Rules!$E$2:$E$50001,Q{r},Rules!$G$2:$G$50001,R{r})");
                }
            }
            // the spilling formulas: the anchor carries the formula, the spilled cells a placeholder, as Excel stores them
            foreach (var s in spills)
            {
                if (r < 2 || r >= 2 + s.Rows) continue;
                for (int k = 0; k < s.Cols; k++)
                {
                    var cell = s_letters[s.Col - 1 + k] + r;
                    if (r == 2 && k == 0)
                        Fx(w, cell, s.Formula, attrs: $" t=\"array\" ref=\"{s_letters[s.Col - 1]}2:{s_letters[s.Col - 1 + s.Cols - 1]}{s.Rows + 1}\"", cm: "1");
                    else Num(w, cell, "0");
                }
            }
            if (r == 2) Fx(w, "AM2", "SUM(_xlfn.ANCHORARRAY(AG2))");
            w.Write("</row>");
        }
        w.Write("</sheetData>");
        w.Write(Tail);
    }
}
