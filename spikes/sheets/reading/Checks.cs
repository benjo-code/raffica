using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Engine.Common;
using Engine.CSharp.Store;
using ReadBench.Csv;
using ReadBench.Xlsx;

namespace ReadBench;

/// <summary>
/// The checks of the reading spike: EncodingDetected, CsvFidelity, NoFormulaFromCsv, ColumnTypesKeepText,
/// RoundTripKeepsUntouchedParts, ReadersAgree. The first failure ends the run with exit 1. A failure names positions, kinds and
/// lengths, never the text of a cell.
/// </summary>
sealed class Checks(string dataDir, string? excelDir, string workDir)
{
    const string Csv50k = "firewall-50k.csv", Csv1252 = "firewall-50k-de-1252.csv", CsvBom = "firewall-50k-de-utf8bom.csv";
    const int HitCount = 12, LastHit = 13;
    static readonly string[] LeadingKinds = ["leadingEquals", "leadingPlus", "leadingMinus", "leadingAt"];

    readonly Dictionary<string, CsvTable> _tables = [];
    List<string[]>? _tsv;
    JsonDocument? _manifest;

    string P(string name) => Path.Combine(dataDir, name);

    public int Run()
    {
        var checks = new List<(string, Func<string?>)>
        {
            ("EncodingDetected", EncodingDetected),
            ("CsvFidelity", CsvFidelity),
            ("NoFormulaFromCsv", NoFormulaFromCsv),
            ("ColumnTypesKeepText", ColumnTypesKeepText),
            ("RoundTripKeepsUntouchedParts", RoundTripKeepsUntouchedParts),
            ("ReadersAgree", ReadersAgree),
        };
        foreach (var (name, body) in checks)
        {
            var sw = Stopwatch.StartNew();
            string? failure;
            try { failure = body(); }
            catch (Exception e) { failure = $"{e.GetType().Name}: {e.Message}\n{e.StackTrace}"; }
            if (failure is not null)
            {
                Console.WriteLine($"FAIL {name}: {failure}");
                return 1;
            }
            Console.WriteLine($"PASS {name} ({sw.Elapsed.TotalSeconds:F1} s)");
        }
        return 0;
    }

    // ---- shared inputs ----------------------------------------------------------------------------------------------

    CsvTable Table(string file, int chunkBytes = 0)
    {
        string key = file + "#" + chunkBytes;
        if (_tables.TryGetValue(key, out var t)) return t;
        var sw = Stopwatch.StartNew();
        using var r = CsvReader.Open(P(file), new CsvReadOptions { ChunkBytes = chunkBytes });
        r.ReadFirstScreen();
        t = r.ReadRest();
        Console.WriteLine($"  {file}{(chunkBytes > 0 ? $" (chunks of {chunkBytes} bytes)" : "")}: {t.Rows} records, {t.Cols} columns, {t.Chunks} chunks, {t.Format.Describe()}, {sw.ElapsedMilliseconds} ms");
        _tables[key] = t;
        return t;
    }

    List<string[]> Tsv => _tsv ??= ReadTsv(P("firewall-50k.values.tsv"));

    static List<string[]> ReadTsv(string path)
    {
        var rows = new List<string[]>();
        foreach (var line in File.ReadAllText(path, new UTF8Encoding(false)).Split('\n'))
        {
            if (line.Length == 0) continue;
            rows.Add(line.Split('\t').Select(Unescape).ToArray());
        }
        return rows;
    }

    static string Unescape(string t)
    {
        if (t.IndexOf('\\') < 0) return t;
        var sb = new StringBuilder(t.Length);
        for (int i = 0; i < t.Length; i++)
        {
            if (t[i] == '\\' && i + 1 < t.Length)
            {
                char n = t[++i];
                sb.Append(n switch { 't' => '\t', 'n' => '\n', _ => n });
            }
            else sb.Append(t[i]);
        }
        return sb.ToString();
    }

    JsonElement Manifest => (_manifest ??= JsonDocument.Parse(File.ReadAllBytes(P("manifest.json")))).RootElement;

    List<(int Row, int Col)> Awkward(string kind)
    {
        var list = new List<(int, int)>();
        foreach (var e in Manifest.GetProperty("awkward").GetProperty(kind).EnumerateArray())
        {
            var parts = e.GetString()!.Split(':');
            list.Add((int.Parse(parts[0]), int.Parse(parts[1])));
        }
        return list;
    }

    /// <summary>The 1252 file holds a '?' for each code point Windows-1252 cannot hold (as the generator and Excel write it).</summary>
    static string Map1252(string text)
    {
        if (System.Text.Ascii.IsValid(text)) return text;
        _ = CsvSniffer.Windows1252;   // registers the code pages provider
        var strict = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        var sb = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            var s = rune.ToString();
            try { strict.GetBytes(s); sb.Append(s); }
            catch (EncoderFallbackException) { sb.Append('?'); }
        }
        return sb.ToString();
    }

    /// <summary>The hit count is written with a decimal comma in the German files (as the generator writes it).</summary>
    static string DecimalComma(string t) => t.Length > 0 && t.All(ch => char.IsAsciiDigit(ch) || ch == '.') ? t.Replace('.', ',') : t;

    // ---- EncodingDetected -------------------------------------------------------------------------------------------

    string? EncodingDetected()
    {
        var expected = new (string File, CsvEncodingKind Kind, int CodePage, int Preamble, char Sep, char Mark)[]
        {
            (Csv50k, CsvEncodingKind.Utf8, 65001, 0, ',', '.'),
            (Csv1252, CsvEncodingKind.Windows1252, 1252, 0, ';', ','),
            (CsvBom, CsvEncodingKind.Utf8Bom, 65001, 3, ';', ','),
        };
        foreach (var x in expected)
        {
            var head = new byte[CsvSniffer.HeadBytes];
            int n;
            using (var fs = File.OpenRead(P(x.File))) n = fs.ReadAtLeast(head, head.Length, false);
            var f = CsvSniffer.Detect(head.AsSpan(0, n));
            if (f.Kind != x.Kind || f.Encoding.CodePage != x.CodePage || f.Encoding.Preamble.Length != x.Preamble)
                return $"{x.File}: encoding {f.Kind} (code page {f.Encoding.CodePage}, preamble {f.Encoding.Preamble.Length}), expected {x.Kind} ({x.CodePage}, {x.Preamble})";
            if (f.Separator != x.Sep || f.Quote != '"' || f.DecimalMark != x.Mark)
                return $"{x.File}: {f.Describe()}, expected separator '{x.Sep}', quote '\"', decimal mark '{x.Mark}'";
            var whole = Table(x.File).Format;
            if (whole.Kind != x.Kind || whole.Separator != x.Sep || whole.DecimalMark != x.Mark)
                return $"{x.File}: the whole read ended as {whole.Describe()}";
            Console.WriteLine($"  {x.File}: {f.Describe()}");
        }

        // the rules for files the generator does not make
        string? Expect(string what, byte[] bytes, Func<CsvFormat, bool> ok)
        {
            var f = CsvSniffer.Detect(bytes);
            return ok(f) ? null : $"{what}: {f.Describe()}";
        }
        try
        {
            CsvSniffer.Detect([0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00, 0x08, 0x00, 0x21, 0x00, 0xFF, 0x00]);
            return "a binary head (zip bytes with NULs) was not refused";
        }
        catch (CsvFormatException) { }
        try
        {
            var controls = new byte[2000];
            for (int i = 0; i < controls.Length; i++) controls[i] = (byte)(i % 3 == 0 ? 0x01 : 'a');
            CsvSniffer.Detect(controls);
            return "a head full of control bytes was not refused";
        }
        catch (CsvFormatException) { }
        if (Expect("a German ASCII head", "a;b;c\r\n1,5;x;2\r\n3;y;4,25\r\n"u8.ToArray(), f => f.Separator == ';' && f.DecimalMark == ',' && f.Provisional) is { } e1) return e1;
        if (Expect("a tab head", "a\tb\r\n1.5\tx\r\n"u8.ToArray(), f => f.Separator == '\t' && f.DecimalMark == '.') is { } e2) return e2;
        if (Expect("a UTF-16 LE head with BOM", [0xFF, 0xFE, (byte)'a', 0, (byte)',', 0, (byte)'b', 0, 13, 0, 10, 0], f => f.Kind == CsvEncodingKind.Utf16LE) is { } e3) return e3;

        // a pure ASCII head and a Windows-1252 byte after it: the whole read falls back to Windows-1252
        var tmp = Path.Combine(workDir, "ascii-head-then-1252.csv");
        Directory.CreateDirectory(workDir);
        using (var fs = File.Create(tmp))
        {
            fs.Write("id;name\r\n"u8);
            for (int i = 0; i < 6000; i++) fs.Write(Encoding.ASCII.GetBytes($"{i};name {i}\r\n"));
            fs.Write([(byte)'9', (byte)';', (byte)'B', 0xFC, (byte)'r', (byte)'o', 13, 10]);   // "Büro" in Windows-1252
        }
        using (var r = CsvReader.Open(tmp))
        {
            var first = r.ReadFirstScreen();
            if (first.Format.Kind != CsvEncodingKind.Utf8 || !first.Format.Provisional) return "the ASCII head was not provisional UTF-8: " + first.Format.Describe();
            var t = r.ReadRest();
            if (!t.FellBackTo1252 || t.Format.Kind != CsvEncodingKind.Windows1252) return "an ASCII head with a later 1252 byte did not fall back: " + t.Format.Describe();
            if (t.Shown(t.Rows - 1, 1) != "Büro") return "the 1252 fallback did not decode the late umlaut";
        }
        File.Delete(tmp);
        return null;
    }

    // ---- CsvFidelity ------------------------------------------------------------------------------------------------

    string? CsvFidelity()
    {
        var tsv = Tsv;
        foreach (var (file, map, comma) in new (string, Func<string, string>, bool)[]
                 { (Csv50k, t => t, false), (Csv1252, Map1252, true), (CsvBom, t => t, true) })
        {
            if (Compare(file, Table(file), tsv, map, comma, tsv.Count) is { } f) return f;
        }
        // the quote-aware split: many small chunks, so multi-line comments cross chunk ends
        var small = Table(Csv50k, 4096);
        if (small.Chunks < 100) return $"the 4 KiB chunk run made only {small.Chunks} chunks";
        if (small.ReadSequentially) return "the 4 KiB chunk run fell back to a sequential read";
        if (Compare(Csv50k + " in 4 KiB chunks", small, tsv, t => t, false, tsv.Count) is { } g) return g;

        // the timed file: 1,000,001 records, its first 50,001 the 50k export (row i is a function of (seed, i))
        var big = Table("firewall-1m.csv");
        if (big.Rows != 1_000_001) return $"firewall-1m.csv: {big.Rows} records, expected 1000001";
        if (Compare("firewall-1m.csv (first 50,001 records)", big, tsv, t => t, false, tsv.Count, checkRows: false) is { } h) return h;
        _tables.Remove("firewall-1m.csv#0");   // about 1 GB; not needed again
        return null;
    }

    static string? Compare(string what, CsvTable t, List<string[]> tsv, Func<string, string> map, bool comma, int rows, bool checkRows = true)
    {
        if (checkRows && t.Rows != tsv.Count) return $"{what}: {t.Rows} records, the values file {tsv.Count}";
        if (t.Cols != 17) return $"{what}: {t.Cols} columns, expected 17";
        if (t.ReadSequentially) return $"{what}: the chunks fell back to a sequential read";
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < 17; c++)
            {
                var expected = tsv[r][c];
                if (comma && c == HitCount) expected = DecimalComma(expected);
                expected = map(expected);
                var shown = t.Shown(r, c);
                if (!string.Equals(shown, expected, StringComparison.Ordinal))
                    return $"{what}: cell {r}:{c} ({t.TypeOf(c)} column) shows {shown.Length} characters that differ from the values file ({expected.Length} characters)";
            }
        return null;
    }

    // ---- NoFormulaFromCsv -------------------------------------------------------------------------------------------

    string? NoFormulaFromCsv()
    {
        foreach (var file in new[] { Csv50k, Csv1252, CsvBom })
        {
            var t = Table(file);
            int checkedCells = 0;
            foreach (var kind in LeadingKinds)
                foreach (var (row, col) in Awkward(kind))
                {
                    var v = t.Store.Get(t.Sheet, row, col);
                    if (v.Kind != CellKind.Text) return $"{file}: cell {row}:{col} of kind {kind} is {v.Kind}, not Text";
                    if (t.Store.FormulaAt(t.Sheet, row, col) >= 0) return $"{file}: cell {row}:{col} of kind {kind} holds a formula";
                    char first = v.Text![0];
                    if (first is not ('=' or '+' or '-' or '@')) return $"{file}: cell {row}:{col} of kind {kind} does not start with its character";
                    checkedCells++;
                }
            // no formula anywhere in the store
            for (int c = 0; c < t.Cols; c++)
                if (t.Store.ColumnAt(t.Sheet, c) is { } column)
                    foreach (var b in column.Blocks)
                        if (b?.Formulas is not null) return $"{file}: column {c} has formula ids";
            Console.WriteLine($"  {file}: {checkedCells} cells starting with =, +, - or @ are text, no formula in the store");
        }
        return null;
    }

    // ---- ColumnTypesKeepText ----------------------------------------------------------------------------------------

    string? ColumnTypesKeepText()
    {
        var textCols = new SortedSet<int>();
        foreach (var kind in new[] { "portRange", "leadingZeroPort", "versionLike", "longId" })
            foreach (var (_, col) in Awkward(kind)) textCols.Add(col);
        foreach (var file in new[] { Csv50k, Csv1252, CsvBom })
        {
            var t = Table(file);
            if (t.Shown(0, HitCount) != "hit count" || t.Shown(0, LastHit) != "last hit") return $"{file}: the header is not where the generator puts it";
            foreach (int c in textCols)
                if (t.TypeOf(c) != ColumnType.Text) return $"{file}: column {c} ({t.Shown(0, c)}) is {t.TypeOf(c)}, expected Text";
            if (t.TypeOf(HitCount) != ColumnType.Number) return $"{file}: hit count is {t.TypeOf(HitCount)}, expected Number";
            if (t.TypeOf(LastHit) != ColumnType.Date || t.DateStyles[LastHit] != DateStyle.Iso) return $"{file}: last hit is {t.TypeOf(LastHit)} ({t.DateStyles[LastHit]}), expected an ISO Date";
            var listing = string.Join(", ", Enumerable.Range(0, t.Cols).Select(c => $"{t.Shown(0, c)}={t.TypeOf(c)}"));
            Console.WriteLine($"  {file}: {listing}");
        }

        // A column of ids with 16 digits that a double holds exactly (below 2^53) still stays Text: Excel keeps 15 significant
        // digits, so such a number would not survive a save as XLSX. Fifteen digits are a number.
        Directory.CreateDirectory(workDir);
        var ids = Path.Combine(workDir, "sixteen-digit-ids.csv");
        File.WriteAllText(ids, "id,count\r\n1234567890123456,123456789012345\r\n9007199254740992,1\r\n1000000000000001,2\r\n");
        using (var reader = CsvReader.Open(ids))
        {
            reader.ReadFirstScreen();
            var t = reader.ReadRest();
            if (t.TypeOf(0) != ColumnType.Text) return $"sixteen-digit-ids.csv: the 16-digit id column is {t.TypeOf(0)}, expected Text";
            if (t.TypeOf(1) != ColumnType.Number) return $"sixteen-digit-ids.csv: the 15-digit column is {t.TypeOf(1)}, expected Number";
            Console.WriteLine("  sixteen-digit-ids.csv: 16-digit ids Text, 15-digit numbers Number");
        }
        return null;
    }

    // ---- RoundTripKeepsUntouchedParts -------------------------------------------------------------------------------

    string? RoundTripKeepsUntouchedParts()
    {
        Directory.CreateDirectory(workDir);
        var sources = new List<(string Label, string Path, string Saved)> { ("rules.xlsx", P("rules.xlsx"), Path.Combine(workDir, "rules-saved.xlsx")) };
        if (excelDir is not null && File.Exists(Path.Combine(excelDir, "rules.xlsx")))
            sources.Add(("Excel's rules.xlsx", Path.Combine(excelDir, "rules.xlsx"), Path.Combine(workDir, "rules-excel-saved.xlsx")));
        foreach (var (label, source, saved) in sources)
        {
            using var before = SpanXlsxReader.Open(source);
            before.LoadAll();
            var book = before.Book;
            int sheet = book.ActiveSheet;
            var part = book.Sheets[sheet].Part;
            // a number replaced (hit count of rule 2), a text replaced (name of rule 3), a cell inserted into a gap (last hit of rule 1)
            if (book.Cell(sheet, 2, HitCount).Value.Kind != CellKind.Number) return $"{label}: M3 is not a number";
            if (book.Cell(sheet, 3, 1).Value.Kind != CellKind.Text) return $"{label}: B4 is not a text";
            if (!book.Cell(sheet, 1, LastHit).Value.IsEmpty) return $"{label}: N2 is not empty";
            var edits = new List<CellEdit>
            {
                new(2, HitCount, CellValue.Num(4242.5)),
                new(3, 1, CellValue.Str("changed by the round trip & <saved>")),
                new(1, LastHit, CellValue.Str("2026-12-21")),
            };
            var sw = Stopwatch.StartNew();
            SheetWriter.Save(source, saved, part, edits);
            Console.WriteLine($"  {label}: saved with three changed cells in {sw.ElapsedMilliseconds} ms to {saved}");

            var diff = PartCompare.Compare(source, saved);
            if (!diff.OnlyChanged(part)) return $"{label}: {diff}";
            var problems = PartCompare.CheckStructure(saved);
            if (problems.Count > 0) return $"{label}: package structure: {string.Join("; ", problems)}";

            using var after = SpanXlsxReader.Open(saved);
            after.LoadAll();
            foreach (var e in edits)
            {
                var got = after.Book.Cell(sheet, e.Row, e.Col);
                if (got.Value != e.Value) return $"{label}: {A1.Format(e.Row, e.Col)} reads {got.Value.Kind} after the save, not the new value";
                if (got.Style != book.Cell(sheet, e.Row, e.Col).Style) return $"{label}: {A1.Format(e.Row, e.Col)} lost its style";
            }
            var b1 = book.Sheets[sheet];
            var b2 = after.Book.Sheets[sheet];
            int rows = Math.Max(b1.Rows, b2.Rows), cols = Math.Max(b1.Cols, b2.Cols);
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    if (edits.Any(e => e.Row == r && e.Col == c)) continue;
                    if (book.Cell(sheet, r, c) != after.Book.Cell(sheet, r, c)) return $"{label}: {A1.Format(r, c)} changed though it was not edited";
                }
            Console.WriteLine($"  {label}: only {part} differs (decompressed), {rows} x {cols} cells equal but the three, package structure intact");
        }
        return null;
    }

    // ---- ReadersAgree -----------------------------------------------------------------------------------------------

    string? ReadersAgree()
    {
        var files = new List<(string Label, string Path)> { ("formulas.xlsx", P("formulas.xlsx")) };
        if (excelDir is not null && File.Exists(Path.Combine(excelDir, "formulas.xlsx"))) files.Add(("Excel's formulas.xlsx", Path.Combine(excelDir, "formulas.xlsx")));
        foreach (var (label, path) in files)
        {
            var sw = Stopwatch.StartNew();
            using var span = SpanXlsxReader.Open(path);
            span.LoadAll();
            long spanMs = sw.ElapsedMilliseconds;
            sw.Restart();
            using var sdk = SdkXlsxReader.Open(path);
            sdk.LoadAll();
            long sdkMs = sw.ElapsedMilliseconds;
            var a = span.Book;
            var b = sdk.Book;
            if (a.Sheets.Count != b.Sheets.Count) return $"{label}: {a.Sheets.Count} sheets against {b.Sheets.Count}";
            if (a.ActiveSheet != b.ActiveSheet) return $"{label}: active sheet {a.ActiveSheet} against {b.ActiveSheet}";
            if (!a.Styles.DateXf.SequenceEqual(b.Styles.DateXf)) return $"{label}: the date styles differ";
            long cells = 0, formulas = 0, dates = 0;
            for (int s = 0; s < a.Sheets.Count; s++)
            {
                var sa = a.Sheets[s];
                var sb = b.Sheets[s];
                if (sa.Name != sb.Name || sa.Part != sb.Part) return $"{label}: sheet {s} is {sa.Name} ({sa.Part}) against {sb.Name} ({sb.Part})";
                if (sa.Rows != sb.Rows || sa.Cols != sb.Cols) return $"{label}: {sa.Name} spans {sa.Rows} x {sa.Cols} against {sb.Rows} x {sb.Cols}";
                for (int r = 0; r < sa.Rows; r++)
                    for (int c = 0; c < sa.Cols; c++)
                    {
                        var x = a.Cell(s, r, c);
                        var y = b.Cell(s, r, c);
                        bool same = x.Value.Kind == y.Value.Kind
                            && (x.Value.Kind != CellKind.Number || BitConverter.DoubleToInt64Bits(x.Value.Number) == BitConverter.DoubleToInt64Bits(y.Value.Number))
                            && x.Value == y.Value && x.Style == y.Style && x.Formula == y.Formula;
                        if (!same) return $"{label}: {sa.Name}!{A1.Format(r, c)} differs ({x.Value.Kind}, style {x.Style}, formula {x.Formula is not null} against {y.Value.Kind}, style {y.Style}, formula {y.Formula is not null})";
                        if (!x.Value.IsEmpty) cells++;
                        if (x.Formula is not null) formulas++;
                        if (x.Value.Kind == CellKind.Number && a.Styles.IsDate(x.Style)) dates++;
                    }
            }
            Console.WriteLine($"  {label}: {cells} cells, {formulas} formulas (shared ones expanded), {dates} date cells equal in both readers; span {spanMs} ms, sdk {sdkMs} ms (JIT or AOT as built, not a timing)");
        }
        return null;
    }
}
