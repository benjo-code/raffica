using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SheetsTestData;

static class Generator
{
    public static void Generate(string dir)
    {
        Directory.CreateDirectory(dir);
        string P(string f) => Path.Combine(dir, f);
        var sw = Stopwatch.StartNew();
        void Log(string m) => Console.WriteLine($"[{sw.Elapsed.TotalSeconds,6:F1}s] {m}");

        // 50k export with header; every row has the 17th (empty) cell
        var rows = Firewall.Rows(Names.Rows50k).ToList();
        var data = rows.Skip(1).ToList();

        Write(P(Names.Csv50k), rows, ',', false, Enc.Utf8);
        // A character Windows-1252 cannot hold is one '?' per code point (Map1252) before the encoder sees the text.
        Write(P(Names.Csv50kDe1252), rows.Select(r => r.Select(Enc.Map1252).ToArray()), ';', true, Enc.Win1252);
        Write(P(Names.Csv50kDeBom), rows, ';', true, Enc.Utf8Bom);
        using (var fs = File.Create(P(Names.Tsv)))
        using (var w = new StreamWriter(fs, Enc.Utf8, 1 << 16))
            foreach (var row in rows)
            {
                w.Write(string.Join('\t', row.Select(Csv.Escape)));
                w.Write('\n');
            }
        Log("50k CSV variants and values file written");

        using (var fs = File.Create(P(Names.Csv1m))) Csv.Write(fs, Firewall.Rows(Names.Rows1m), ',', false, Enc.Utf8);
        Log("1M CSV written");

        Xlsx.WriteRules(P(Names.Rules), data);
        Log("rules.xlsx written");
        Xlsx.WriteFormulas(P(Names.Formulas), data);
        Log("formulas.xlsx written");
        Xlsx.WriteBig(P(Names.Formulas1m), i => Firewall.Row(i), Names.Rows1m);
        Log("formulas-1m.xlsx written");

        WriteManifest(dir, rows, data);
        Log("manifest.json written");
    }

    static void Write(string path, IEnumerable<string[]> rows, char sep, bool comma, Encoding enc)
    {
        using var fs = File.Create(path);
        Csv.Write(fs, rows, sep, comma, enc);
    }

    static void WriteManifest(string dir, List<string[]> rows, List<string[]> data)
    {
        var (_, pos) = Awkward.Scan(rows);
        var spills = Xlsx.Spills(data);

        // The cone and the dependents come from the same walk verify does, over the file just written.
        List<SheetInfo> sheets;
        using (var zip = System.IO.Compression.ZipFile.OpenRead(Path.Combine(dir, Names.Formulas))) sheets = XlsxRead.Read(zip);
        var deps = new Deps(sheets);
        var seeds = deps.Formulas.Where(Deps.IsVolatile).Select(f => Deps.Key(f.Sheet, f.Col, f.Row)).ToList();
        var cone = deps.Dependents(seeds);
        foreach (var s in seeds) cone.Add(s);
        int few = deps.Dependents([Deps.Key(1, 5, 4)]).Count;   // Lookup!E4
        int many = deps.Dependents([Deps.Key(1, 5, 2)]).Count;  // Lookup!E2

        using var ms = new MemoryStream();
        using (var j = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            j.WriteStartObject();
            j.WriteNumber("seed", Names.Seed);
            j.WriteStartObject("files");
            foreach (var f in Names.Hashed.Order(StringComparer.Ordinal))
            {
                using var fs = File.OpenRead(Path.Combine(dir, f));
                j.WriteString(f, Convert.ToHexStringLower(SHA256.HashData(fs)));
            }
            j.WriteEndObject();
            j.WriteStartObject("editFew"); j.WriteString("sheet", "Lookup"); j.WriteString("cell", "E4"); j.WriteNumber("dependents", few); j.WriteEndObject();
            j.WriteStartObject("editMany"); j.WriteString("sheet", "Lookup"); j.WriteString("cell", "E2"); j.WriteNumber("dependents", many); j.WriteEndObject();
            j.WriteStartObject("viewport"); j.WriteString("sheet", "Calc"); j.WriteNumber("row", 1000); j.WriteNumber("col", 0); j.WriteNumber("rows", 250); j.WriteNumber("cols", 20); j.WriteEndObject();
            j.WriteStartArray("volatileCone");
            foreach (var n in cone.Select(k => Deps.Name(sheets, k)).Order(StringComparer.Ordinal)) j.WriteStringValue(n);
            j.WriteEndArray();
            j.WriteStartObject("awkward");
            foreach (var k in Kinds.All)
            {
                j.WriteStartArray(k);
                foreach (var p in pos[k]) j.WriteStringValue(p);
                j.WriteEndArray();
            }
            j.WriteEndObject();
            j.WriteStartObject("spills");
            foreach (var s in spills) j.WriteString(Cell.Letters(s.Col) + "2", $"{s.Rows}x{s.Cols}");
            j.WriteEndObject();
            j.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(dir, Names.Manifest), ms.ToArray());
    }
}
