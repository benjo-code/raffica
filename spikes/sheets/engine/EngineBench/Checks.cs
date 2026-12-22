using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Engine.Common;

namespace EngineBench;

/// <summary>
/// The engine checks (spike 1): LoadsEveryCell, MatchesExcel (with Excel's copies), IncrementalEqualsFull, CyclesAreErrors.
/// The first failure ends the run with exit 1. Engine-neutral: only ISheetEngine is used.
/// </summary>
sealed class Checks(Func<ISheetEngine> factory, string engine, string dataDir, string? excelDir, string resultsDir, string explainedPath)
{
    const int Seed = 4242;
    LoadedWorkbook? _data;
    Manifest? _manifest;

    LoadedWorkbook Data => _data ??= Timed("read formulas.xlsx", () => WorkbookLoader.ReadFull(Path.Combine(dataDir, "formulas.xlsx")));
    Manifest Manifest => _manifest ??= Manifest.Load(Path.Combine(dataDir, "manifest.json"));

    public int Run()
    {
        var checks = new List<(string Name, Func<string?> Body)>
        {
            ("LoadsEveryCell", LoadsEveryCell),
        };
        if (excelDir is not null) checks.Add(("MatchesExcel", MatchesExcel));
        checks.Add(("IncrementalEqualsFull", IncrementalEqualsFull));
        checks.Add(("CyclesAreErrors", CyclesAreErrors));
        foreach (var (name, body) in checks)
        {
            var sw = Stopwatch.StartNew();
            string? failure;
            try { failure = body(); }
            catch (Exception e) { failure = $"{e.GetType().Name}: {e.Message}"; }
            if (failure is not null)
            {
                Console.WriteLine($"FAIL {name}: {failure}");
                return 1;
            }
            Console.WriteLine($"PASS {name} ({sw.Elapsed.TotalSeconds:F1} s)");
        }
        if (excelDir is null) Console.WriteLine("note: MatchesExcel skipped (no --excel)");
        return 0;
    }

    static T Timed<T>(string what, Func<T> f)
    {
        var sw = Stopwatch.StartNew();
        var r = f();
        Console.WriteLine($"  {what}: {sw.Elapsed.TotalSeconds:F1} s");
        return r;
    }

    ISheetEngine LoadFull(WorkbookInput input)
    {
        var e = factory();
        var sw = Stopwatch.StartNew();
        e.Load(input);
        long load = sw.ElapsedMilliseconds;
        e.RecalculateAll();
        Console.WriteLine($"  {e.Name}: load {load} ms, full recalc {sw.ElapsedMilliseconds - load} ms");
        return e;
    }

    int SheetIndex(string name)
    {
        var sheets = Data.Input.Sheets;
        for (int i = 0; i < sheets.Count; i++) if (sheets[i].Name == name) return i;
        throw new InvalidDataException("no sheet " + name);
    }

    string Address(int sheet, int row, int col) => A1.Format(Data.Input.Sheets[sheet].Name, row, col);

    // ---- LoadsEveryCell ---------------------------------------------------------------------------------------------

    string? LoadsEveryCell()
    {
        using var e = LoadFull(Data.Input);
        int formulas = 0, computed = 0, inputs = 0;
        var missing = new List<string>();
        for (int s = 0; s < Data.Input.Sheets.Count; s++)
            foreach (var c in Data.Input.Sheets[s].Cells)
            {
                var at = new CellRef(s, c.Row, c.Col);
                var v = e.Get(at);
                if (c.Formula is null)
                {
                    inputs++;
                    if (!ExcelEquality.Same(c.Value, v)) return $"input {Address(s, c.Row, c.Col)} reads back {v} instead of {c.Value}";
                    continue;
                }
                formulas++;
                if (e.Computes(at))
                {
                    computed++;
                    if (v.IsEmpty) return $"{Address(s, c.Row, c.Col)} is computed but has no value";
                }
                else if (missing.Count < 20) missing.Add(Address(s, c.Row, c.Col));
            }
        Console.WriteLine($"  {inputs:N0} inputs read back; {formulas:N0} formula cells, {computed:N0} computed, {formulas - computed:N0} not computed{(missing.Count > 0 ? " (first: " + string.Join(", ", missing) + ")" : "")}");
        return null;
    }

    // ---- MatchesExcel -----------------------------------------------------------------------------------------------

    static long Key(int sheet, int row, int col) => ((long)sheet << 48) | ((long)row << 20) | (uint)col;

    Dictionary<string, string> Explained()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(explainedPath)) return result;
        using var doc = JsonDocument.Parse(File.ReadAllBytes(explainedPath));
        if (doc.RootElement.TryGetProperty(engine, out var mine))
            foreach (var p in mine.EnumerateObject()) result[p.Name] = p.Value.GetString() ?? "";
        return result;
    }

    string? MatchesExcel()
    {
        var excel = Timed("read Excel's formulas.xlsx", () => WorkbookLoader.ReadFull(Path.Combine(excelDir!, "formulas.xlsx")));
        // Excel's values by our sheet index (sheets matched by name)
        var values = new Dictionary<long, CellValue>();
        var map = new int[excel.Input.Sheets.Count];
        for (int s = 0; s < map.Length; s++) map[s] = SheetIndex(excel.Input.Sheets[s].Name);
        for (int s = 0; s < excel.Input.Sheets.Count; s++)
            foreach (var c in excel.Input.Sheets[s].Cells) values[Key(map[s], c.Row, c.Col)] = c.Value;
        foreach (var (s, c) in excel.SpilledCells) values[Key(map[s], c.Row, c.Col)] = c.Value;
        CellValue Excel(int s, int r, int c) => values.TryGetValue(Key(s, r, c), out var v) ? v : CellValue.Empty;

        var explained = Explained();
        var used = new HashSet<string>(StringComparer.Ordinal);
        var cone = Manifest.VolatileCone;
        using var e = LoadFull(Data.Input);
        var diffs = new List<(string Cell, CellValue Excel, CellValue Ours, string? Why)>();
        int compared = 0, skippedCone = 0, notComputed = 0;
        var seen = new HashSet<long>();

        bool Compare(int s, int r, int c)
        {
            if (!seen.Add(Key(s, r, c))) return false;
            var addr = Address(s, r, c);
            if (cone.Contains(addr)) { skippedCone++; return false; }
            var at = new CellRef(s, r, c);
            compared++;
            var ours = e.Get(at);
            var x = Excel(s, r, c);
            if (ExcelEquality.Same(x, ours)) return true;
            explained.TryGetValue(addr, out var why);
            if (why is not null) used.Add(addr);
            diffs.Add((addr, x, ours, why));
            return true;
        }

        for (int s = 0; s < Data.Input.Sheets.Count; s++)
            foreach (var c in Data.Input.Sheets[s].Cells)
            {
                if (c.Formula is null) continue;
                if (!e.Computes(new CellRef(s, c.Row, c.Col))) { notComputed++; continue; }
                Compare(s, c.Row, c.Col);
            }
        // spill ranges: Excel's range plus one row below and one column to the right, so a range of another size shows
        int spillCells = 0;
        foreach (var sp in excel.Spills)
        {
            int s = map[sp.Sheet];
            if (!e.Computes(new CellRef(s, sp.Row, sp.Col))) continue;
            for (int r = sp.Row; r <= sp.Row + sp.Rows; r++)
                for (int c = sp.Col; c <= sp.Col + sp.Cols; c++)
                {
                    bool margin = r == sp.Row + sp.Rows || c == sp.Col + sp.Cols;
                    if (margin && values.ContainsKey(Key(s, r, c))) continue;   // the neighbour has content of its own in Excel
                    if (Compare(s, r, c)) spillCells++;
                }
        }

        // the other way round: a value of the candidate where Excel's copy has none (a spill Excel did not make, a spill
        // larger than Excel's, a value written outside its cell) is a difference too. Every cell of each sheet's extent
        // (Excel's values, the inputs and Excel's spill ranges) plus a margin of 2 rows and 2 columns is read; a cell that
        // is not an input or formula of the workbook and not one of Excel's values must be empty.
        var inputCells = new HashSet<long>();
        for (int s = 0; s < Data.Input.Sheets.Count; s++)
            foreach (var c in Data.Input.Sheets[s].Cells) inputCells.Add(Key(s, c.Row, c.Col));
        var extent = new (int Rows, int Cols)[Data.Input.Sheets.Count];
        for (int s = 0; s < Data.Input.Sheets.Count; s++)
            foreach (var c in Data.Input.Sheets[s].Cells) Grow(ref extent[s], c.Row, c.Col);
        for (int s = 0; s < excel.Input.Sheets.Count; s++)
            if (map[s] >= 0) foreach (var c in excel.Input.Sheets[s].Cells) Grow(ref extent[map[s]], c.Row, c.Col);
        foreach (var (s, c) in excel.SpilledCells) if (map[s] >= 0) Grow(ref extent[map[s]], c.Row, c.Col);
        static void Grow(ref (int Rows, int Cols) e, int row, int col) => e = (Math.Max(e.Rows, row + 1), Math.Max(e.Cols, col + 1));
        int extraCells = 0, swept = 0;
        const int Chunk = 4096;
        for (int s = 0; s < extent.Length; s++)
        {
            int rows = extent[s].Rows + 2, cols = extent[s].Cols + 2;
            var buf = new CellValue[Chunk * cols];
            for (int r0 = 0; r0 < rows; r0 += Chunk)
            {
                int n = Math.Min(Chunk, rows - r0);
                e.ReadRange(s, r0, 0, n, cols, buf.AsSpan(0, n * cols));
                for (int i = 0; i < n; i++)
                    for (int c = 0; c < cols; c++)
                    {
                        int r = r0 + i;
                        swept++;
                        if (buf[i * cols + c].IsEmpty) continue;
                        long k = Key(s, r, c);
                        if (inputCells.Contains(k) || values.ContainsKey(k)) continue;
                        if (Compare(s, r, c)) extraCells++;
                    }
            }
        }

        Directory.CreateDirectory(resultsDir);
        var diffPath = Path.Combine(resultsDir, $"diff-{engine}.csv");
        using (var w = new StreamWriter(diffPath, false, new UTF8Encoding(false)) { NewLine = "\n" })
        {
            w.WriteLine("cell,excel,ours,explained");
            foreach (var d in diffs) w.WriteLine($"{d.Cell},{Csv(d.Excel)},{Csv(d.Ours)},{Csv(d.Why ?? "")}");
        }
        var unexplained = diffs.Where(d => d.Why is null).ToList();
        Console.WriteLine($"  compared {compared:N0} cells ({spillCells:N0} of them in or next to Excel's spill ranges and not formula cells; {swept:N0} cells swept for values Excel does not have, {extraCells:N0} found), {skippedCone} in the volatile cone skipped, {notComputed} not computed; {diffs.Count} differ, {diffs.Count - unexplained.Count} explained; diff file {diffPath}");
        foreach (var stale in explained.Keys.Where(k => !used.Contains(k))) Console.WriteLine($"  warning: explained.json entry {stale} is not a difference");
        if (unexplained.Count > 0)
        {
            foreach (var d in unexplained.Take(10)) Console.WriteLine($"  {d.Cell}: Excel {Show(d.Excel)}, ours {Show(d.Ours)}");
            return $"{unexplained.Count} cells differ from Excel without an explanation (first {unexplained[0].Cell})";
        }
        return null;
    }

    static string Show(CellValue v) => v.Kind switch { CellKind.Text => "\"" + v.Text + "\"", _ => v.Kind + " " + v };

    static string Csv(CellValue v) => Csv(Show(v));

    static string Csv(string s) => s.AsSpan().IndexOfAny(",\"\n\r") < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";

    // ---- IncrementalEqualsFull --------------------------------------------------------------------------------------

    sealed record Edit(int Sheet, int Row, int Col, CellValue Value, string Why);

    List<Edit> Edits()
    {
        var m = Manifest;
        var edits = new List<Edit>();
        var (fs, fr, fc) = A1.ParseAddress(m.EditFew.Sheet + "!" + m.EditFew.Cell);
        edits.Add(new Edit(SheetIndex(fs), fr, fc, CellValue.Num(250), "editFew"));
        var (ms, mr, mc) = A1.ParseAddress(m.EditMany.Sheet + "!" + m.EditMany.Cell);
        edits.Add(new Edit(SheetIndex(ms), mr, mc, CellValue.Str("other"), "editMany"));

        // 20 seeded input cells of Rules and Lookup, each given a value of a different kind or content
        var rng = new Rng(Seed);
        int rules = SheetIndex("Rules"), lookup = SheetIndex("Lookup");
        string[] zones = ["trust", "untrust", "dmz", "guest", "vpn", "mgmt", "iot", "cloud", "lab", "wan"];
        int[] ruleCols = [3, 4, 6, 9, 12, 5, 7, 0];
        for (int k = 0; k < 20; k++)
        {
            if (k % 5 == 4)
            {
                int row = 1 + rng.Next(1000);
                bool port = rng.Next(2) == 0;
                var v = port ? CellValue.Num(20000 + rng.Next(1000)) : CellValue.Str("edited-" + k);
                edits.Add(new Edit(lookup, row, port ? 0 : 1, v, port ? "Lookup port" : "Lookup service"));
                continue;
            }
            int r = 1 + rng.Next(50_000);
            int col = ruleCols[k % ruleCols.Length];
            CellValue value = col switch
            {
                3 => CellValue.Str(k % 2 == 0 ? "deny" : "allow"),
                4 or 6 => CellValue.Str(zones[rng.Next(zones.Length)]),
                9 => k % 3 == 0 ? CellValue.Str("8080-8090") : CellValue.Num(new[] { 22, 443, 161, 3389 }[rng.Next(4)]),
                12 => k % 4 == 1 ? CellValue.Empty : CellValue.Num(rng.Next(100_000) + 0.25),
                0 => CellValue.Num(900_000 + k),
                _ => CellValue.Str("10.9.8." + k + "/24"),
            };
            edits.Add(new Edit(rules, r, col, value, $"Rules col {col}"));
        }
        return edits;
    }

    static WorkbookInput Apply(WorkbookInput input, IReadOnlyList<Edit> edits)
    {
        var sheets = new List<SheetInput>();
        for (int s = 0; s < input.Sheets.Count; s++)
        {
            var mine = new Dictionary<(int, int), CellValue>();
            foreach (var e in edits) if (e.Sheet == s) mine[(e.Row, e.Col)] = e.Value;
            if (mine.Count == 0) { sheets.Add(input.Sheets[s]); continue; }
            var cells = new List<CellInput>(input.Sheets[s].Cells.Count + mine.Count);
            foreach (var c in input.Sheets[s].Cells)
            {
                if (!mine.Remove((c.Row, c.Col), out var v)) { cells.Add(c); continue; }
                if (!v.IsEmpty) cells.Add(new CellInput(c.Row, c.Col, v, null));
            }
            foreach (var ((r, c), v) in mine) if (!v.IsEmpty) cells.Add(new CellInput(r, c, v, null));
            sheets.Add(new SheetInput(input.Sheets[s].Name, cells));
        }
        return new WorkbookInput(sheets, input.Names);
    }

    (int Rows, int Cols)[] Extents()
    {
        var ext = new (int Rows, int Cols)[Data.Input.Sheets.Count];
        for (int s = 0; s < ext.Length; s++)
            foreach (var c in Data.Input.Sheets[s].Cells) ext[s] = (Math.Max(ext[s].Rows, c.Row + 1), Math.Max(ext[s].Cols, c.Col + 1));
        foreach (var sp in Data.Spills)
            ext[sp.Sheet] = (Math.Max(ext[sp.Sheet].Rows, sp.Row + sp.Rows), Math.Max(ext[sp.Sheet].Cols, sp.Col + sp.Cols));
        for (int s = 0; s < ext.Length; s++) ext[s] = (ext[s].Rows + 2, ext[s].Cols + 2);
        return ext;
    }

    string? IncrementalEqualsFull()
    {
        var edits = Edits();
        var ext = Extents();
        var cone = Manifest.VolatileCone;
        using var inc = LoadFull(Data.Input);
        for (int k = 0; k < edits.Count; k++)
        {
            var ed = edits[k];
            var sw = Stopwatch.StartNew();
            inc.SetValue(new CellRef(ed.Sheet, ed.Row, ed.Col), ed.Value);
            inc.Recalculate();
            double incMs = sw.Elapsed.TotalMilliseconds;
            using var full = factory();
            full.Load(Apply(Data.Input, edits.GetRange(0, k + 1)));
            full.RecalculateAll();
            string? diff = CompareAll(inc, full, ext, cone);
            Console.WriteLine($"  edit {k + 1,2} {Address(ed.Sheet, ed.Row, ed.Col),-14} {ed.Why,-15} incremental {incMs,8:F1} ms{(diff is null ? "" : "  DIFFERS")}");
            if (diff is not null) return $"after edit {k + 1} ({Address(ed.Sheet, ed.Row, ed.Col)} = {ed.Value}): {diff}";
        }
        return null;
    }

    string? CompareAll(ISheetEngine a, ISheetEngine b, (int Rows, int Cols)[] ext, HashSet<string> cone)
    {
        const int Chunk = 2048;
        for (int s = 0; s < ext.Length; s++)
        {
            int cols = ext[s].Cols;
            var x = new CellValue[Chunk * cols];
            var y = new CellValue[Chunk * cols];
            for (int r0 = 0; r0 < ext[s].Rows; r0 += Chunk)
            {
                int n = Math.Min(Chunk, ext[s].Rows - r0);
                a.ReadRange(s, r0, 0, n, cols, x.AsSpan(0, n * cols));
                b.ReadRange(s, r0, 0, n, cols, y.AsSpan(0, n * cols));
                for (int i = 0; i < n * cols; i++)
                {
                    if (ExcelEquality.Same(y[i], x[i])) continue;
                    var addr = Address(s, r0 + i / cols, i % cols);
                    if (cone.Contains(addr)) continue;
                    return $"{addr}: incremental {Show(x[i])}, full {Show(y[i])}";
                }
            }
        }
        return null;
    }

    // ---- CyclesAreErrors --------------------------------------------------------------------------------------------

    string? CyclesAreErrors()
    {
        int calc = SheetIndex("Calc"), lookup = SheetIndex("Lookup");
        // two cells past the used columns of Calc: AZ2 = BA2 + Lookup!E4, BA2 = AZ2 + 1
        var a = new CellRef(calc, 1, 51);
        var b = new CellRef(calc, 1, 52);
        CellInput[] cycle = [new(1, 51, CellValue.Num(0), "BA2+Lookup!$E$4"), new(1, 52, CellValue.Num(0), "AZ2+1")];

        // a small workbook: only the cycle and the cell it reads
        var small = new WorkbookInput(
            Data.Input.Sheets.Select((sh, i) => new SheetInput(sh.Name,
                i == calc ? cycle : i == lookup ? [new CellInput(3, 4, CellValue.Num(100), null)] : (IReadOnlyList<CellInput>)[])).ToList(),
            new Dictionary<string, string>());
        ISheetEngine? e = null;
        if (!Bounded(() => { e = factory(); e.Load(small); e.RecalculateAll(); }, 1000)) return "Load and RecalculateAll of a two-cell cycle did not finish within 1 s";
        using (e)
        {
            var (va, vb) = (e!.Get(a), e.Get(b));
            if (va.Kind != CellKind.Error || vb.Kind != CellKind.Error) return $"small workbook: AZ2 is {va}, BA2 is {vb}, not errors";
            Console.WriteLine($"  small workbook: AZ2 {va}, BA2 {vb}");
        }

        // the formula workbook with the cycle added: full recalc, then an edit of the cell the cycle reads
        var sheets = Data.Input.Sheets.Select((sh, i) => i != calc ? sh : new SheetInput(sh.Name, sh.Cells.Concat(cycle).ToList())).ToList();
        using var big = factory();
        if (!Bounded(() => { big.Load(new WorkbookInput(sheets, Data.Input.Names)); big.RecalculateAll(); }, 120_000)) return "the formula workbook with a cycle did not recalculate within 120 s";
        var (ba, bb) = (big.Get(a), big.Get(b));
        if (ba.Kind != CellKind.Error || bb.Kind != CellKind.Error) return $"formula workbook: AZ2 is {ba}, BA2 is {bb}, not errors";
        if (!Bounded(() => { big.SetValue(new CellRef(lookup, 3, 4), CellValue.Num(7)); big.Recalculate(); }, 1000)) return "Recalculate after an edit the cycle reads did not finish within 1 s";
        (ba, bb) = (big.Get(a), big.Get(b));
        if (ba.Kind != CellKind.Error || bb.Kind != CellKind.Error) return $"after the edit: AZ2 is {ba}, BA2 is {bb}, not errors";
        Console.WriteLine($"  formula workbook: AZ2 {ba}, BA2 {bb}, also after an edit of Lookup!E4");
        return null;
    }

    /// <summary>Runs on its own thread (64 MB stack) and waits at most <paramref name="ms"/>; an exception is rethrown here.</summary>
    static bool Bounded(Action a, int ms)
    {
        Exception? error = null;
        var t = new Thread(() => { try { a(); } catch (Exception e) { error = e; } }, 64 << 20) { IsBackground = true };
        t.Start();
        if (!t.Join(ms)) return false;
        if (error is not null) throw new InvalidOperationException(error.Message, error);
        return true;
    }

    /// <summary>splitmix64 over FNV-1a of the seed (never string.GetHashCode): the same picks on every machine.</summary>
    sealed class Rng(ulong seed)
    {
        ulong _s = Fnv(seed);

        static ulong Fnv(ulong v)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < 8; i++) { h ^= (byte)(v >> (8 * i)); h *= 1099511628211UL; }
            return h;
        }

        public int Next(int n)
        {
            ulong z = _s += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return (int)(z % (ulong)n);
        }
    }
}
