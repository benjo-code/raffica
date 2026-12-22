using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;

namespace SheetsTestData;

/// <summary>`verify`: the first broken rule as "Rule: detail", or null. Rules run in the order of the task brief.</summary>
static class Verifier
{
    static readonly string[] s_functions =
    [
        "XLOOKUP", "XMATCH", "VLOOKUP", "INDEX", "MATCH", "LEFT", "FIND", "MID", "SUBSTITUTE", "TRIM", "LEN", "IF", "IFERROR", "AND", "OR",
        "COUNTIFS", "SUMIFS", "SUM", "NOW", "TODAY", "OFFSET", "INDIRECT", "FILTER", "UNIQUE", "SORT", "SORTBY", "SEQUENCE", "LET",
    ];

    static readonly Regex s_call = new(@"[A-Z][A-Z0-9.]*(?=\()");
    static readonly Regex s_string = new("\"(?:[^\"]|\"\")*\"");

    public static string? Verify(string dir)
    {
        foreach (var f in Names.Hashed.Append(Names.Manifest))
            if (!File.Exists(Path.Combine(dir, f))) return "MissingFile: " + f;
        string P(string f) => Path.Combine(dir, f);

        JsonDocument manifest;
        try { manifest = JsonDocument.Parse(File.ReadAllBytes(P(Names.Manifest))); }
        catch (JsonException e) { return "ManifestUnreadable: " + e.Message; }
        var root = manifest.RootElement;
        if (!root.TryGetProperty("files", out var files)) return "ManifestUnreadable: no files";

        foreach (var f in Names.Hashed)
        {
            if (!files.TryGetProperty(f, out var h)) return "ManifestUnreadable: no hash for " + f;
            using var fs = File.OpenRead(P(f));
            var actual = Convert.ToHexStringLower(SHA256.HashData(fs));
            if (actual != h.GetString()) return $"HashMismatch: {f} is {actual}, the manifest says {h.GetString()}";
        }

        return AwkwardValuesPresent(root, P(Names.Tsv))
            ?? VariantsAgree(P)
            ?? WorkbookShape(P)
            ?? Cone(root, P)
            ?? EditCells(root, P);
    }

    // ---- AwkwardValuesPresent ------------------------------------------------------------------------------------

    static string? AwkwardValuesPresent(JsonElement root, string tsv)
    {
        var rows = Csv.ParseTsv(File.ReadAllText(tsv, Enc.Utf8));
        if (rows.Count != Names.Rows50k + 1) return $"AwkwardValuesPresent: the 50k export has {rows.Count - 1} rules, expected {Names.Rows50k}";
        var (counts, pos) = Awkward.Scan(rows);
        if (!root.TryGetProperty("awkward", out var listed)) return "AwkwardValuesPresent: manifest.awkward is missing";
        foreach (var kind in Kinds.All)
        {
            if (counts[kind] < Awkward.Minimum) return $"AwkwardValuesPresent: only {counts[kind]} cells of kind {kind} (at least {Awkward.Minimum})";
            if (!listed.TryGetProperty(kind, out var l)) return $"AwkwardValuesPresent: manifest.awkward has no {kind}";
            var got = l.EnumerateArray().Select(e => e.GetString()).ToList();
            if (!got.SequenceEqual(pos[kind])) return $"AwkwardValuesPresent: manifest.awkward.{kind} is not the first {pos[kind].Count} cells of that kind";
        }
        return null;
    }

    // ---- VariantsAgree -------------------------------------------------------------------------------------------

    static string? VariantsAgree(Func<string, string> p)
    {
        var oracle = Csv.ParseTsv(File.ReadAllText(p(Names.Tsv), Enc.Utf8));
        foreach (var row in oracle) if (row.Length != 17) return "VariantsAgree: a row of the values file has " + row.Length + " cells";

        var variants = new (string File, char Sep, bool Comma, bool Bom, Func<string, string> Map, Func<byte[], string> Decode)[]
        {
            (Names.Csv50k, ',', false, false, t => t, b => new UTF8Encoding(false, true).GetString(b)),
            (Names.Csv50kDe1252, ';', true, false, Enc.Map1252, b => Enc.Win1252.GetString(b)),
            (Names.Csv50kDeBom, ';', true, true, t => t, b => new UTF8Encoding(false, true).GetString(b, 3, b.Length - 3)),
        };
        foreach (var v in variants)
        {
            var bytes = File.ReadAllBytes(p(v.File));
            bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            if (hasBom != v.Bom) return $"VariantsAgree: {v.File} {(hasBom ? "has" : "lacks")} a byte order mark";
            string text;
            try { text = v.Decode(bytes); }
            catch (Exception e) when (e is DecoderFallbackException or ArgumentException) { return $"VariantsAgree: {v.File} does not decode: {e.Message}"; }
            var rows = Csv.Parse(text, v.Sep);
            if (rows.Count != oracle.Count) return $"VariantsAgree: {v.File} has {rows.Count} records, the values file {oracle.Count}";
            for (int r = 0; r < rows.Count; r++)
            {
                if (rows[r].Length != 17) return $"VariantsAgree: {v.File} record {r} has {rows[r].Length} fields";
                for (int c = 0; c < 17; c++)
                {
                    var expected = oracle[r][c];
                    if (v.Comma && c == 12) expected = Csv.DecimalComma(expected);
                    expected = v.Map(expected);
                    if (rows[r][c] != expected) return $"VariantsAgree: {v.File} differs from the values file at {r}:{c}";
                }
            }
        }

        // The 1M export starts with the 50k export, byte for byte, and has 1,000,000 rules.
        using (var big = File.OpenRead(p(Names.Csv1m)))
        {
            var prefix = File.ReadAllBytes(p(Names.Csv50k));
            var head = new byte[prefix.Length];
            big.ReadExactly(head);
            if (!head.AsSpan().SequenceEqual(prefix)) return "VariantsAgree: " + Names.Csv1m + " does not start with " + Names.Csv50k;
            big.Position = 0;
            long records = 0; bool quoted = false;
            var buf = new byte[1 << 20];
            int n;
            while ((n = big.Read(buf)) > 0)
                for (int i = 0; i < n; i++)
                {
                    if (buf[i] == (byte)'"') quoted = !quoted;
                    else if (buf[i] == (byte)'\n' && !quoted) records++;
                }
            if (records != Names.Rows1m + 1) return $"VariantsAgree: {Names.Csv1m} has {records} records, expected {Names.Rows1m + 1}";
        }
        return null;
    }

    // ---- WorkbookShape -------------------------------------------------------------------------------------------

    static string? WorkbookShape(Func<string, string> p)
    {
        foreach (var f in new[] { Names.Rules, Names.Formulas, Names.Formulas1m })
        {
            try { using var d = SpreadsheetDocument.Open(p(f), false); if (d.WorkbookPart is null) return $"WorkbookShape: {f} has no workbook part"; }
            catch (Exception e) { return $"WorkbookShape: {f} does not open: {e.Message}"; }
        }

        using (var zip = ZipFile.OpenRead(p(Names.Rules)))
        {
            var sheets = XlsxRead.Read(zip);
            if (sheets.Count != 1) return "WorkbookShape: rules.xlsx has " + sheets.Count + " sheets";
            var e = RulesSheetProblem(sheets[0]);
            if (e is not null) return "WorkbookShape: rules.xlsx " + e;
        }

        using (var zip = ZipFile.OpenRead(p(Names.Formulas)))
        {
            var sheets = XlsxRead.Read(zip);
            if (!sheets.Select(s => s.Name).SequenceEqual(["Rules", "Lookup", "Calc"])) return "WorkbookShape: formulas.xlsx sheets are " + string.Join(",", sheets.Select(s => s.Name));
            var e = RulesSheetProblem(sheets[0]);
            if (e is not null) return "WorkbookShape: formulas.xlsx Rules sheet " + e;
            var all = sheets.SelectMany(s => s.Formulas).ToList();
            var used = all.SelectMany(f => s_call.Matches(s_string.Replace(f.Text, "\"\"")).Select(m => m.Value)).ToHashSet();
            foreach (var fn in s_functions) if (!used.Contains(fn)) return "WorkbookShape: formulas.xlsx never uses " + fn;

            var calc = sheets[2].Formulas;
            var sums = calc.Select(f => Regex.Match(f.Text, @"^SUM\(Rules!\$M\$2:M(\d+)\)$")).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
            if (sums.Count != Names.Rows50k || !Enumerable.Range(2, Names.Rows50k).All(sums.Contains)) return "WorkbookShape: formulas.xlsx has no running sum =SUM(Rules!$M$2:M<n>) down 50,000 rows";
            var chain = calc.Where(f => f.Col == 11).ToDictionary(f => f.Row, f => f.Text);
            if (chain.Count != 10_000 || !Enumerable.Range(3, 9_999).All(r => chain.TryGetValue(r, out var t) && t == $"K{r - 1}+1") || !chain.ContainsKey(2))
                return "WorkbookShape: formulas.xlsx has no chain of 10,000 cells in Calc!K2:K10001";
            var spills = calc.Where(f => f.Type == "array" && f.Cm == "1").ToList();
            if (spills.Count < 6) return "WorkbookShape: formulas.xlsx has " + spills.Count + " dynamic-array cells (cm=1), expected at least 6";
            var meta = zip.GetEntry("xl/metadata.xml");
            if (meta is null) return "WorkbookShape: formulas.xlsx has no xl/metadata.xml";
            using (var ms = new StreamReader(meta.Open())) if (!ms.ReadToEnd().Contains("XLDAPR")) return "WorkbookShape: xl/metadata.xml has no XLDAPR type";
        }

        using (var zip = ZipFile.OpenRead(p(Names.Formulas1m)))
        {
            var sheets = XlsxRead.Read(zip);
            if (sheets.Count != 1) return "WorkbookShape: formulas-1m.xlsx has " + sheets.Count + " sheets";
            var s = sheets[0];
            if (s.LastRow != Names.Rows1m + 1 || s.Rows != Names.Rows1m + 1) return $"WorkbookShape: formulas-1m.xlsx has {s.Rows} rows (last {s.LastRow}), expected {Names.Rows1m + 1}";
            var shared = s.Formulas.Where(f => f.Type == "shared").ToList();
            if (shared.Count != 1 || s.Formulas.Count != 1) return $"WorkbookShape: formulas-1m.xlsx has {s.Formulas.Count} formulas with text, expected one shared formula";
            if (s.SharedChildren != Names.Rows1m - 1) return $"WorkbookShape: formulas-1m.xlsx shared formula covers {s.SharedChildren + 1} cells, expected {Names.Rows1m}";
        }
        return null;
    }

    static string? RulesSheetProblem(SheetInfo s)
    {
        if (!s.Frozen || s.YSplit != 1) return "has no frozen first row";
        if (!s.AutoFilter) return "has no autofilter";
        if (s.CfRules != 3) return "has " + s.CfRules + " conditional-formatting rules, expected 3";
        if (s.Rows != Names.Rows50k + 1) return "has " + s.Rows + " rows, expected " + (Names.Rows50k + 1);
        return null;
    }

    // ---- ManifestListsVolatileCone and EditCellsHaveTheirDependents ------------------------------------------------

    static (List<SheetInfo> Sheets, Deps Deps)? s_loaded;

    static (List<SheetInfo> Sheets, Deps Deps) Load(Func<string, string> p)
    {
        if (s_loaded is { } l) return l;
        using var zip = ZipFile.OpenRead(p(Names.Formulas));
        var sheets = XlsxRead.Read(zip);
        return (s_loaded = (sheets, new Deps(sheets))).Value;
    }

    static string? Cone(JsonElement root, Func<string, string> p)
    {
        var (sheets, deps) = Load(p);
        var seeds = deps.Formulas.Where(Deps.IsVolatile).Select(f => Deps.Key(f.Sheet, f.Col, f.Row)).ToList();
        var cone = deps.Dependents(seeds);
        foreach (var s in seeds) cone.Add(s); // a volatile cell differs from Excel's saved value by nature, so it is part of the cone
        var expected = cone.Select(k => Deps.Name(sheets, k)).Order(StringComparer.Ordinal).ToList();
        if (!root.TryGetProperty("volatileCone", out var el)) return "ManifestListsVolatileCone: manifest.volatileCone is missing";
        var listed = el.EnumerateArray().Select(e => e.GetString()!).Order(StringComparer.Ordinal).ToList();
        if (expected.Count == 0) return "ManifestListsVolatileCone: the workbook has no volatile cell";
        var missing = expected.Except(listed).FirstOrDefault();
        if (missing is not null) return "ManifestListsVolatileCone: " + missing + " depends on a volatile cell and is not in the manifest";
        var extra = listed.Except(expected).FirstOrDefault();
        if (extra is not null) return "ManifestListsVolatileCone: " + extra + " is in the manifest and depends on no volatile cell";
        return null;
    }

    static string? EditCells(JsonElement root, Func<string, string> p)
    {
        var (sheets, deps) = Load(p);
        foreach (var (name, exact, atLeast) in new[] { ("editFew", 10, 10), ("editMany", -1, 50_000) })
        {
            if (!root.TryGetProperty(name, out var e)) return $"EditCellsHaveTheirDependents: manifest.{name} is missing";
            int idx = sheets.FindIndex(s => s.Name == e.GetProperty("sheet").GetString());
            if (idx < 0) return $"EditCellsHaveTheirDependents: manifest.{name} names an unknown sheet";
            var (col, row) = Cell.Parse(e.GetProperty("cell").GetString()!);
            int count = deps.Dependents([Deps.Key(idx, col, row)]).Count;
            if (exact >= 0 && count != exact) return $"EditCellsHaveTheirDependents: {name} has {count} dependent formulas, expected exactly {exact}";
            if (count < atLeast) return $"EditCellsHaveTheirDependents: {name} has {count} dependent formulas, expected at least {atLeast}";
            if (e.GetProperty("dependents").GetInt32() != count) return $"EditCellsHaveTheirDependents: manifest.{name}.dependents says {e.GetProperty("dependents").GetInt32()}, the formulas give {count}";
        }
        return null;
    }
}
