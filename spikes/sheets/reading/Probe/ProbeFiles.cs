using System.IO.Compression;
using System.Text;
using Engine.Common;
using ReadBench.Xlsx;

namespace ReadBench.Probe;

/// <summary>
/// The Excel probe files of spike 4 (<c>sheets-read probe --out &lt;dir&gt;</c>). Four questions, nine files:
/// <list type="bullet">
/// <item><c>fullcalc.xlsx</c>: <c>fullCalcOnLoad="1"</c> and stale cached values: does Excel recalculate on open?</item>
/// <item><c>novalue.xlsx</c>: formulas with no <c>&lt;v&gt;</c> (and the current calcId): does Excel calculate them?</item>
/// <item><c>stale.xlsx</c>: a cached value that disagrees with its formula, the current calcId, no flag: does Excel trust the cache?</item>
/// <item><c>stale-nocalcpr.xlsx</c>: the same without a calcPr (what the generator and a naive writer produce).</item>
/// <item><c>stale-asexcel.xlsx</c>: the same with the <c>fileVersion appName="xl"</c> element, as if Excel had saved it: does Excel then trust the cache?</item>
/// <item><c>stale-appxml.xlsx</c>: <c>stale.xlsx</c> plus a <c>docProps/app.xml</c> with the generator's Application value (one variable).</item>
/// <item><c>stale-zerocache.xlsx</c>: <c>stale.xlsx</c> with the generator's placeholder cache shape, <c>&lt;v&gt;0&lt;/v&gt;</c> with no type (one variable).</item>
/// <item><c>stale-generatorshape.xlsx</c>: both of them.</item>
/// <item><c>spill.xlsx</c>: the dynamic-array cells of <c>formulas.xlsx</c> after a <see cref="SheetWriter"/> round trip (one cell of the Calc sheet changed).</item>
/// </list>
/// The small files are written from scratch (a one-sheet package with the minimum a writer must make); the spill file is made
/// by <c>SheetWriter.Save</c>. After writing, every file is checked by <see cref="ProbeCheck"/> and every check by a mutated file.
/// </summary>
static class ProbeFiles
{
    public sealed record Formula(string Ref, string Text, string Expected, string Stale);

    public const string AppXmlApplication = "sheets-testdata";   // the Application value of the generator's docProps/app.xml
    public const string CalcId = "191029";   // what the Excel of the owner's PC writes (excel/formulas.xlsx)
    public const string CalcSheetPart = "xl/worksheets/sheet3.xml";
    public const int SpillAnchors = 6;
    public const string SpillEditMarker = "<c r=\"N2\" t=\"inlineStr\">";

    // A1:A3 are 1, 2, 3. The cached value of a formula in a stale file is Stale, a result Excel would never calculate.
    public static readonly Formula[] Formulas =
    [
        new("B1", "SUM(A1:A3)", "6", "999"),
        new("B2", "A3*A3", "9", "999"),
        new("B3", "IF(A1>0,\"yes\",\"no\")", "yes", "stale"),
    ];

    enum Cache { None, Stale, Expected, Zero }

    public static int Write(string dir, string data)
    {
        Directory.CreateDirectory(dir);
        Small(Path.Combine(dir, ProbeCheck.FullCalc), calcPr: "<calcPr calcId=\"" + CalcId + "\" fullCalcOnLoad=\"1\"/>", Cache.Stale);
        Small(Path.Combine(dir, ProbeCheck.NoValue), calcPr: "<calcPr calcId=\"" + CalcId + "\"/>", Cache.None);
        Small(Path.Combine(dir, ProbeCheck.Stale), calcPr: "<calcPr calcId=\"" + CalcId + "\"/>", Cache.Stale);
        Small(Path.Combine(dir, ProbeCheck.StaleNoCalcPr), calcPr: "", Cache.Stale);
        Small(Path.Combine(dir, ProbeCheck.StaleAsExcel), calcPr: "<calcPr calcId=\"" + CalcId + "\"/>", Cache.Stale, fileVersion: "<fileVersion appName=\"xl\" lastEdited=\"7\" lowestEdited=\"7\" rupBuild=\"30625\"/>");
        Small(Path.Combine(dir, ProbeCheck.StaleAppXml), calcPr: "<calcPr calcId=\"" + CalcId + "\"/>", Cache.Stale, appXml: true);
        Small(Path.Combine(dir, ProbeCheck.StaleZeroCache), calcPr: "<calcPr calcId=\"" + CalcId + "\"/>", Cache.Zero);
        Small(Path.Combine(dir, ProbeCheck.StaleGeneratorShape), calcPr: "<calcPr calcId=\"" + CalcId + "\"/>", Cache.Zero, appXml: true);
        string source = Path.Combine(data, "formulas.xlsx");
        if (!File.Exists(source)) { Console.Error.WriteLine("no " + source + " (run the generator, or give --data)"); return 2; }
        Spill(source, Path.Combine(dir, ProbeCheck.Spill));
        foreach (var f in ProbeCheck.AllFiles) Console.WriteLine($"wrote {f} ({new FileInfo(Path.Combine(dir, f)).Length:N0} bytes)");

        Console.WriteLine("checks of the files:");
        if (ProbeCheck.Run(dir, source) != 0) return 1;
        Console.WriteLine("negative controls (a file without the property must fail its check):");
        return NegativeControls(dir, source) ? 0 : 1;
    }

    // ---- the small workbooks -------------------------------------------------------------------------------------------

    static void Small(string path, string calcPr, Cache cache, string fileVersion = "", bool appXml = false)
    {
        var sheet = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
        string[] numbers = ["1", "2", "3"];
        for (int r = 1; r <= 3; r++)
        {
            sheet.Append("<row r=\"").Append(r).Append("\"><c r=\"A").Append(r).Append("\"><v>").Append(numbers[r - 1]).Append("</v></c>");
            var f = Formulas[r - 1];
            string text = f.Text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
            string? value = cache switch { Cache.Stale => f.Stale, Cache.Expected => f.Expected, Cache.Zero => "0", _ => null };
            bool isText = cache != Cache.Zero && !double.TryParse(f.Expected, System.Globalization.CultureInfo.InvariantCulture, out _);
            sheet.Append("<c r=\"").Append(f.Ref).Append('"').Append(isText && value is not null ? " t=\"str\"" : "").Append("><f>").Append(text).Append("</f>");
            if (value is not null) sheet.Append("<v>").Append(value).Append("</v>");
            sheet.Append("</c></row>");
        }
        sheet.Append("</sheetData></worksheet>");

        var parts = new (string Name, string Text)[]
        {
            ("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" + (appXml ? "<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>" : "") + "</Types>"),
            ("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" + (appXml ? "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties\" Target=\"docProps/app.xml\"/>" : "") + "</Relationships>"),
            ("xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" + fileVersion + "<sheets><sheet name=\"Probe\" sheetId=\"1\" r:id=\"rId1\"/></sheets>" + calcPr + "</workbook>"),
            ("xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>"),
            ("xl/worksheets/sheet1.xml", sheet.ToString()),
            ("xl/styles.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/></cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>"),
        };
        if (appXml) parts = [.. parts, ("docProps/app.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>" + AppXmlApplication + "</Application></Properties>")];
        if (File.Exists(path)) File.Delete(path);
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (var (name, text) in parts)
        {
            var e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var w = e.Open();
            w.Write(new UTF8Encoding(false).GetBytes(text));
        }
    }

    // ---- the spill file ------------------------------------------------------------------------------------------------

    /// <summary>formulas.xlsx with one text cell of the Calc sheet (N2, an input of a COUNTIFS) replaced, through the round trip's writer.</summary>
    static void Spill(string source, string target)
    {
        string part;
        using (var index = PackageIndex.Open(source, PackageIndex.Settings(new System.Xml.NameTable())))
        {
            var calc = index.Sheets.Single(s => s.Name == "Calc");
            part = calc.Part.OriginalString;
        }
        if (part.TrimStart('/') != CalcSheetPart) throw new InvalidDataException("the Calc sheet is not " + CalcSheetPart + " but " + part);
        SheetWriter.Save(source, target, part, [new CellEdit(1, 13, CellValue.Str("allow"))]);   // N2 (row 1, column 13, zero-based)
    }

    // ---- the round trip of an Excel-saved file -------------------------------------------------------------------------

    /// <summary>
    /// Saves <paramref name="file"/> through <see cref="SheetWriter"/> with one cell of the first sheet changed (B2 = a number) and
    /// reports which parts changed: the Sheet View and checkbox parts of a file Excel saved live in parts the writer copies byte for byte.
    /// </summary>
    public static int RoundTrip(string file, string target)
    {
        string part;
        using (var index = PackageIndex.Open(file, PackageIndex.Settings(new System.Xml.NameTable())))
            part = index.Sheets[index.ActiveTab].Part.OriginalString;
        SheetWriter.Save(file, target, part, [new CellEdit(1, 1, CellValue.Num(4242))]);
        var diff = PartCompare.Compare(file, target);
        Console.WriteLine($"round trip of {Path.GetFileName(file)} through {part}: {diff}");
        var problems = PartCompare.CheckStructure(target);
        foreach (var p in problems) Console.WriteLine("structure: " + p);
        // inside the changed sheet the Sheet View element has to be the original's bytes too
        string views(string path)
        {
            using var z = ZipFile.OpenRead(path);
            using var r = new StreamReader(z.GetEntry(part.TrimStart('/'))!.Open(), new UTF8Encoding(false));
            string t = r.ReadToEnd();
            int a = t.IndexOf("<sheetViews", StringComparison.Ordinal), b = t.IndexOf("</sheetViews>", StringComparison.Ordinal);
            return a < 0 || b < 0 ? "" : t[a..(b + "</sheetViews>".Length)];
        }
        string before = views(file), after = views(target);
        Console.WriteLine($"sheetViews element: {before.Length} chars, same after the round trip: {before == after}");
        bool ok = diff.OnlyChanged(part) && problems.Count == 0 && before == after && before.Length > 0;
        Console.WriteLine(ok ? "PASS only the edited sheet changed; every other part (named sheet views, metadata, feature property bags) and the sheetViews element are the original's bytes" : "FAIL");
        return ok ? 0 : 1;
    }

    // ---- the checks of the checks --------------------------------------------------------------------------------------

    /// <summary>Every check is shown a file that lacks the property it tests and has to fail; a check that passes there is vacuous.</summary>
    static bool NegativeControls(string dir, string source)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "probe-negatives-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            string P(string n) => Path.Combine(dir, n);
            string T(string n) => Path.Combine(tmp, n);
            var cases = new List<(string Label, Func<List<string>> Run)>();

            Mutate(P(ProbeCheck.FullCalc), T("a.xlsx"), "xl/workbook.xml", s => s.Replace(" fullCalcOnLoad=\"1\"", ""));
            cases.Add(("fullcalc without the flag", () => ProbeCheck.CheckFullCalc(T("a.xlsx"))));
            Mutate(P(ProbeCheck.FullCalc), T("b.xlsx"), "xl/worksheets/sheet1.xml", s => s.Replace("<v>999</v>", "<v>6</v>").Replace("<v>stale</v>", "<v>yes</v>"));
            cases.Add(("fullcalc with the formula results cached", () => ProbeCheck.CheckFullCalc(T("b.xlsx"))));
            Mutate(P(ProbeCheck.NoValue), T("c.xlsx"), "xl/worksheets/sheet1.xml", s => s.Replace("</f></c></row><row r=\"2\">", "</f><v>6</v></c></row><row r=\"2\">"));
            cases.Add(("novalue with one cached value", () => ProbeCheck.CheckNoValue(T("c.xlsx"))));
            Mutate(P(ProbeCheck.Stale), T("d.xlsx"), "xl/workbook.xml", s => s.Replace("<calcPr calcId=\"" + ProbeFiles.CalcId + "\"/>", "<calcPr calcId=\"" + ProbeFiles.CalcId + "\" fullCalcOnLoad=\"1\"/>"));
            cases.Add(("stale with the flag", () => ProbeCheck.CheckStale(T("d.xlsx"), calcPrWanted: true, fileVersionWanted: false)));
            Mutate(P(ProbeCheck.Stale), T("e.xlsx"), "xl/worksheets/sheet1.xml", s => s.Replace("<v>999</v>", "<v>6</v>"));
            cases.Add(("stale with a correct cached value", () => ProbeCheck.CheckStale(T("e.xlsx"), calcPrWanted: true, fileVersionWanted: false)));
            Mutate(P(ProbeCheck.StaleNoCalcPr), T("f.xlsx"), "xl/workbook.xml", s => s.Replace("</sheets>", "</sheets><calcPr calcId=\"" + ProbeFiles.CalcId + "\"/>"));
            cases.Add(("stale-nocalcpr with a calcPr", () => ProbeCheck.CheckStale(T("f.xlsx"), calcPrWanted: false, fileVersionWanted: false)));
            Mutate(P(ProbeCheck.StaleAsExcel), T("g.xlsx"), "xl/workbook.xml", s => s.Replace("<fileVersion appName=\"xl\" lastEdited=\"7\" lowestEdited=\"7\" rupBuild=\"30625\"/>", ""));
            cases.Add(("stale-asexcel without the fileVersion", () => ProbeCheck.CheckStale(T("g.xlsx"), calcPrWanted: true, fileVersionWanted: true)));
            Mutate(P(ProbeCheck.StaleAppXml), T("h.xlsx"), "_rels/.rels", s => s.Replace("</Relationships>", "</Relationships>").Replace("extended-properties", "extended-propertiez"));
            cases.Add(("stale-appxml with a broken app.xml relationship", () => ProbeCheck.CheckStale(T("h.xlsx"), calcPrWanted: true, fileVersionWanted: false, appXmlWanted: true)));
            Mutate(P(ProbeCheck.StaleZeroCache), T("i.xlsx"), "xl/worksheets/sheet1.xml", s => s.Replace("<v>0</v>", "<v>999</v>"));
            cases.Add(("stale-zerocache with a 999 cache", () => ProbeCheck.CheckStale(T("i.xlsx"), calcPrWanted: true, fileVersionWanted: false, zeroCache: true)));
            cases.Add(("stale-appxml checked as the file without app.xml", () => ProbeCheck.CheckStale(P(ProbeCheck.StaleAppXml), calcPrWanted: true, fileVersionWanted: false)));
            cases.Add(("stale checked as the file with app.xml", () => ProbeCheck.CheckStale(P(ProbeCheck.Stale), calcPrWanted: true, fileVersionWanted: false, appXmlWanted: true)));
            cases.Add(("spill: the unedited original", () => ProbeCheck.CheckSpill(source, source)));
            cases.Add(("spill: a small workbook", () => ProbeCheck.CheckSpill(P(ProbeCheck.Stale), source)));

            bool ok = true;
            foreach (var (label, run) in cases)
            {
                var problems = run();
                bool detected = problems.Count > 0;
                Console.WriteLine($"  {(detected ? "detected" : "NOT DETECTED")}: {label}" + (detected ? $" ({problems[0]})" : ""));
                ok &= detected;
            }
            return ok;
        }
        finally { Directory.Delete(tmp, true); }
    }

    static void Mutate(string from, string to, string entry, Func<string, string> change)
    {
        using var src = ZipFile.OpenRead(from);
        using var fs = new FileStream(to, FileMode.Create, FileAccess.Write);
        using var dst = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (var e in src.Entries)
        {
            var n = dst.CreateEntry(e.FullName, CompressionLevel.Fastest);
            using var w = n.Open();
            using var r = e.Open();
            if (e.FullName != entry) { r.CopyTo(w); continue; }
            string text = new StreamReader(r, new UTF8Encoding(false)).ReadToEnd();
            string changed = change(text);
            if (changed == text) throw new InvalidOperationException("the mutation of " + entry + " changed nothing");
            w.Write(new UTF8Encoding(false).GetBytes(changed));
        }
    }
}
