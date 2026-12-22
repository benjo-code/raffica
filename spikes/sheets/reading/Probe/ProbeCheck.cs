using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ReadBench.Xlsx;

namespace ReadBench.Probe;

/// <summary>
/// What each probe file has to be, checked from the package bytes (never trusted from the writer): a probe that does not have its
/// property would make the Excel answer meaningless. Every check returns the list of problems, empty when the file is as claimed.
/// The checks are non-vacuous: <see cref="ProbeFiles.NegativeControls"/> feeds each of them a file that lacks the property and
/// requires a failure.
/// </summary>
static partial class ProbeCheck
{
    public const string FullCalc = "fullcalc.xlsx", NoValue = "novalue.xlsx", Stale = "stale.xlsx", StaleNoCalcPr = "stale-nocalcpr.xlsx", StaleAsExcel = "stale-asexcel.xlsx", StaleAppXml = "stale-appxml.xlsx", StaleZeroCache = "stale-zerocache.xlsx", StaleGeneratorShape = "stale-generatorshape.xlsx", Spill = "spill.xlsx";

    public static string[] AllFiles => [FullCalc, NoValue, Stale, StaleNoCalcPr, StaleAsExcel, StaleAppXml, StaleZeroCache, StaleGeneratorShape, Spill];

    /// <summary>Checks every probe file of a folder against the original <c>formulas.xlsx</c> (for the spill file). Prints one line per file.</summary>
    public static int Run(string dir, string? sourceForSpill)
    {
        int failed = 0;
        foreach (var name in AllFiles)
        {
            var path = Path.Combine(dir, name);
            List<string> problems = !File.Exists(path)
                ? ["the file is missing"]
                : name switch
                {
                    FullCalc => CheckFullCalc(path),
                    NoValue => CheckNoValue(path),
                    Stale => CheckStale(path, calcPrWanted: true, fileVersionWanted: false),
                    StaleNoCalcPr => CheckStale(path, calcPrWanted: false, fileVersionWanted: false),
                    StaleAsExcel => CheckStale(path, calcPrWanted: true, fileVersionWanted: true),
                    StaleAppXml => CheckStale(path, calcPrWanted: true, fileVersionWanted: false, appXmlWanted: true),
                    StaleZeroCache => CheckStale(path, calcPrWanted: true, fileVersionWanted: false, zeroCache: true),
                    StaleGeneratorShape => CheckStale(path, calcPrWanted: true, fileVersionWanted: false, appXmlWanted: true, zeroCache: true),
                    Spill => sourceForSpill is null ? ["no source formulas.xlsx given (--data)"] : CheckSpill(path, sourceForSpill),
                    _ => ["unknown probe"],
                };
            Console.WriteLine(problems.Count == 0 ? $"PASS {name}" : $"FAIL {name}: {string.Join("; ", problems)}");
            if (problems.Count > 0) failed++;
        }
        return failed == 0 ? 0 : 1;
    }

    // ---- the small probes ----------------------------------------------------------------------------------------------

    /// <summary>fullCalcOnLoad="1" in the workbook, and every formula cell holds a cached value that is not the formula's result.</summary>
    public static List<string> CheckFullCalc(string path)
    {
        var problems = new List<string>();
        var (wb, cells) = ReadSmall(path, problems);
        if (problems.Count > 0) return problems;
        if (CalcPr(wb) is not { } calc || !calc.Contains("fullCalcOnLoad=\"1\"", StringComparison.Ordinal)) problems.Add("workbook.xml has no calcPr fullCalcOnLoad=\"1\"");
        CachedMustDisagree(cells, problems);
        return problems;
    }

    /// <summary>Formulas, and not one of them has a &lt;v&gt;.</summary>
    public static List<string> CheckNoValue(string path)
    {
        var problems = new List<string>();
        var (wb, cells) = ReadSmall(path, problems);
        if (problems.Count > 0) return problems;
        var formulas = cells.Where(c => c.Formula is not null).ToList();
        if (formulas.Count != ProbeFiles.Formulas.Length) problems.Add($"{formulas.Count} formula cells, {ProbeFiles.Formulas.Length} wanted");
        foreach (var c in formulas.Where(c => c.Cached is not null)) problems.Add($"{c.Ref} has a cached value");
        if (CalcPr(wb) is { } calc && calc.Contains("fullCalcOnLoad", StringComparison.Ordinal)) problems.Add("a fullCalcOnLoad flag is set");
        return problems;
    }

    /// <summary>
    /// A cached value that disagrees with the formula, and no fullCalcOnLoad; with or without a calcPr (the calc engine id) and with or
    /// without the <c>fileVersion appName="xl"</c> element that says Excel itself wrote the file.
    /// </summary>
    public static List<string> CheckStale(string path, bool calcPrWanted, bool fileVersionWanted, bool appXmlWanted = false, bool zeroCache = false)
    {
        var problems = new List<string>();
        var (wb, cells) = ReadSmall(path, problems);
        if (problems.Count > 0) return problems;
        var calc = CalcPr(wb);
        if (calc is not null && calc.Contains("fullCalcOnLoad", StringComparison.Ordinal)) problems.Add("a fullCalcOnLoad flag is set");
        if (calcPrWanted && (calc is null || !calc.Contains("calcId=\"" + ProbeFiles.CalcId + "\"", StringComparison.Ordinal))) problems.Add("no calcPr with the current calcId");
        if (!calcPrWanted && calc is not null) problems.Add("a calcPr is present");
        bool asExcel = wb.Contains("<fileVersion appName=\"xl\"", StringComparison.Ordinal);
        if (fileVersionWanted && !asExcel) problems.Add("no fileVersion appName=\"xl\"");
        if (!fileVersionWanted && asExcel) problems.Add("a fileVersion appName=\"xl\" is present");
        CachedMustDisagree(cells, problems, zeroCache);
        // the one-variable controls: docProps/app.xml with the generator's Application value, or not at all
        using (var z = ZipFile.OpenRead(path))
        {
            string? app = Text(z, "docProps/app.xml");
            bool hasApp = app is not null && app.Contains("<Application>" + ProbeFiles.AppXmlApplication + "</Application>", StringComparison.Ordinal);
            if (appXmlWanted && !hasApp) problems.Add("no docProps/app.xml with Application " + ProbeFiles.AppXmlApplication);
            if (appXmlWanted && !(Text(z, "_rels/.rels") ?? "").Contains("extended-properties", StringComparison.Ordinal)) problems.Add("_rels/.rels does not point at docProps/app.xml");
            if (!appXmlWanted && z.GetEntry("docProps/app.xml") is not null) problems.Add("a docProps/app.xml is present");
        }
        return problems;
    }

    static void CachedMustDisagree(List<Cell> cells, List<string> problems, bool zeroCache = false)
    {
        var formulas = cells.Where(c => c.Formula is not null).ToList();
        if (formulas.Count != ProbeFiles.Formulas.Length) problems.Add($"{formulas.Count} formula cells, {ProbeFiles.Formulas.Length} wanted");
        foreach (var f in ProbeFiles.Formulas)
        {
            var c = formulas.FirstOrDefault(x => x.Ref == f.Ref);
            if (c is null) { problems.Add($"{f.Ref} is not a formula cell"); continue; }
            if (c.Formula != f.Text) problems.Add($"{f.Ref} has another formula");
            if (c.Cached is null) problems.Add($"{f.Ref} has no cached value");
            else if (c.Cached == f.Expected) problems.Add($"{f.Ref} caches the formula's own result");
            else if (c.Cached != (zeroCache ? "0" : f.Stale)) problems.Add($"{f.Ref} caches an unexpected value");
            else if (zeroCache && c.CachedType is not null) problems.Add($"{f.Ref} has a typed cached value, the generator's placeholder is a plain number");
        }
    }

    // ---- the spill probe -----------------------------------------------------------------------------------------------

    /// <summary>
    /// The dynamic-array cells of formulas.xlsx after a SheetWriter round trip: the six <c>cm="1"</c> spill anchors and their
    /// <c>t="array"</c> formulas are in the sheet, <c>xl/metadata.xml</c> is the original's bytes, the only part that differs from the
    /// original is the edited sheet, the edit is in it, and every relationship resolves.
    /// </summary>
    public static List<string> CheckSpill(string path, string source)
    {
        var problems = new List<string>();
        using var z = ZipFile.OpenRead(path);
        var sheetEntry = ProbeFiles.CalcSheetPart;
        var sheet = z.GetEntry(sheetEntry);
        if (sheet is null) { problems.Add("no " + sheetEntry); return problems; }
        byte[] bytes = new byte[sheet.Length];
        using (var s = sheet.Open()) s.ReadExactly(bytes);
        int cm = Count(bytes, "cm=\"1\""u8), arrays = Count(bytes, "t=\"array\""u8);
        if (cm != ProbeFiles.SpillAnchors) problems.Add($"{cm} cm=\"1\" cells, {ProbeFiles.SpillAnchors} wanted");
        if (arrays != ProbeFiles.SpillAnchors) problems.Add($"{arrays} t=\"array\" formulas, {ProbeFiles.SpillAnchors} wanted");
        if (Count(bytes, Encoding.UTF8.GetBytes(ProbeFiles.SpillEditMarker)) != 1) problems.Add("the edited cell is not in the sheet");
        var meta = z.GetEntry("xl/metadata.xml");
        if (meta is null) problems.Add("no xl/metadata.xml");
        else
        {
            using var src = ZipFile.OpenRead(source);
            var orig = src.GetEntry("xl/metadata.xml");
            if (orig is null || !Same(meta, orig)) problems.Add("xl/metadata.xml differs from the original's");
        }
        var diff = PartCompare.Compare(source, path);
        if (!diff.OnlyChanged(sheetEntry)) problems.Add("not a one-sheet round trip: " + diff);
        problems.AddRange(PartCompare.CheckStructure(path).Select(p => "structure: " + p));
        return problems;
    }

    static bool Same(ZipArchiveEntry a, ZipArchiveEntry b)
    {
        if (a.Length != b.Length) return false;
        using var sa = a.Open(); using var sb = b.Open();
        var x = new byte[a.Length]; var y = new byte[b.Length];
        sa.ReadExactly(x); sb.ReadExactly(y);
        return x.AsSpan().SequenceEqual(y);
    }

    static int Count(ReadOnlySpan<byte> d, ReadOnlySpan<byte> what)
    {
        int n = 0, from = 0;
        while (true)
        {
            int k = d[from..].IndexOf(what);
            if (k < 0) return n;
            n++; from += k + what.Length;
        }
    }

    // ---- reading a small probe -----------------------------------------------------------------------------------------

    sealed record Cell(string Ref, string? Formula, string? Cached, string? CachedType);

    static (string Workbook, List<Cell> Cells) ReadSmall(string path, List<string> problems)
    {
        using var z = ZipFile.OpenRead(path);
        string wb = Text(z, "xl/workbook.xml") ?? "";
        string? sheet = Text(z, "xl/worksheets/sheet1.xml");
        if (wb.Length == 0) problems.Add("no xl/workbook.xml");
        if (sheet is null) { problems.Add("no xl/worksheets/sheet1.xml"); return (wb, []); }
        var cells = new List<Cell>();
        foreach (Match m in CellPattern().Matches(sheet))
        {
            string inner = m.Groups["inner"].Value;
            var f = FormulaPattern().Match(inner);
            var v = ValuePattern().Match(inner);
            var type = TypePattern().Match(m.Value.Split('>')[0]);
            cells.Add(new Cell(m.Groups["r"].Value, f.Success ? System.Net.WebUtility.HtmlDecode(f.Groups[1].Value) : null, v.Success ? v.Groups[1].Value : null, type.Success ? type.Groups[1].Value : null));
        }
        return (wb, cells);
    }

    static string? Text(ZipArchive z, string name)
    {
        var e = z.GetEntry(name);
        if (e is null) return null;
        using var r = new StreamReader(e.Open(), new UTF8Encoding(false));
        return r.ReadToEnd();
    }

    static string? CalcPr(string workbook)
    {
        var m = CalcPrPattern().Match(workbook);
        return m.Success ? m.Value : null;
    }

    [GeneratedRegex("<c r=\"(?<r>[A-Z]+[0-9]+)\"[^>]*?(?:/>|>(?<inner>.*?)</c>)", RegexOptions.Singleline)] private static partial Regex CellPattern();
    [GeneratedRegex(" t=\"(\\w+)\"")] private static partial Regex TypePattern();
    [GeneratedRegex("<f[^>]*>(.*?)</f>", RegexOptions.Singleline)] private static partial Regex FormulaPattern();
    [GeneratedRegex("<v>(.*?)</v>", RegexOptions.Singleline)] private static partial Regex ValuePattern();
    [GeneratedRegex("<calcPr[^>]*/>")] private static partial Regex CalcPrPattern();
}
