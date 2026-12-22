using System.Text.RegularExpressions;

namespace SheetsTestData;

/// <summary>A reference rectangle of a formula: sheet index, columns and rows, 1-based.</summary>
readonly record struct Ref(int Sheet, int C1, int R1, int C2, int R2);

/// <summary>Walks the formulas' references: which cells depend, directly or through other formulas, on a set of cells.</summary>
sealed partial class Deps
{
    static readonly Regex s_string = new("\"(?:[^\"]|\"\")*\"");
    static readonly Regex s_ref = new(@"(?<![A-Za-z0-9_.])(?:(?<sh>'[^']+'|[A-Za-z_][A-Za-z0-9_.]*)!)?\$?(?<c1>[A-Z]{1,3})\$?(?<r1>\d+)(?::\$?(?<c2>[A-Z]{1,3})\$?(?<r2>\d+))?(?![A-Za-z0-9_(])");
    static readonly Regex s_volatile = new(@"\b(?:NOW|TODAY|OFFSET|INDIRECT|RAND|RANDBETWEEN)\(");

    readonly List<(Formula F, Ref[] Refs)> _formulas = [];

    public Deps(List<SheetInfo> sheets)
    {
        var names = sheets.Select((s, i) => (s.Name, i)).ToDictionary(x => x.Name, x => x.i);
        foreach (var sheet in sheets)
            foreach (var f in sheet.Formulas)
            {
                var text = s_string.Replace(f.Text, "\"\"");
                var refs = new List<Ref>();
                foreach (Match m in s_ref.Matches(text))
                {
                    int sh = f.Sheet;
                    if (m.Groups["sh"].Success) sh = names[m.Groups["sh"].Value.Trim('\'')];
                    var (c1, _) = Cell.Parse(m.Groups["c1"].Value + "1");
                    int r1 = int.Parse(m.Groups["r1"].Value);
                    int c2 = c1, r2 = r1;
                    if (m.Groups["c2"].Success) { (c2, _) = Cell.Parse(m.Groups["c2"].Value + "1"); r2 = int.Parse(m.Groups["r2"].Value); }
                    refs.Add(new Ref(sh, Math.Min(c1, c2), Math.Min(r1, r2), Math.Max(c1, c2), Math.Max(r1, r2)));
                }
                _formulas.Add((f, refs.ToArray()));
            }
    }

    public IEnumerable<Formula> Formulas => _formulas.Select(x => x.F);

    public static long Key(int sheet, int col, int row) => ((long)sheet << 40) | ((long)row << 16) | (uint)col;

    public static bool IsVolatile(Formula f) => s_volatile.IsMatch(f.Text);

    /// <summary>The formula cells that depend (transitively) on any of the seeds; the seeds themselves are not in the result.</summary>
    public HashSet<long> Dependents(IEnumerable<long> seeds)
    {
        var reached = new HashSet<long>(seeds);
        var found = new HashSet<long>();
        bool grew = true;
        while (grew)
        {
            grew = false;
            // Index the reached cells by (sheet, column) with sorted rows, so a range is one binary search per column.
            var byCol = new Dictionary<(int, int), List<int>>();
            foreach (var k in reached)
            {
                var key = ((int)(k >> 40), (int)(k & 0xFFFF));
                if (!byCol.TryGetValue(key, out var list)) byCol[key] = list = [];
                list.Add((int)((k >> 16) & 0xFFFFFF));
            }
            foreach (var l in byCol.Values) l.Sort();
            var added = new List<long>();
            foreach (var (f, refs) in _formulas)
            {
                long fk = Key(f.Sheet, f.Col, f.Row);
                if (reached.Contains(fk)) continue;
                foreach (var r in refs)
                    if (Hits(byCol, r)) { added.Add(fk); break; }
            }
            foreach (var k in added) if (reached.Add(k)) { found.Add(k); grew = true; }
        }
        return found;
    }

    static bool Hits(Dictionary<(int, int), List<int>> byCol, Ref r)
    {
        for (int c = r.C1; c <= r.C2; c++)
        {
            if (!byCol.TryGetValue((r.Sheet, c), out var rows)) continue;
            int i = rows.BinarySearch(r.R1);
            if (i < 0) i = ~i;
            if (i < rows.Count && rows[i] <= r.R2) return true;
        }
        return false;
    }

    public static string Name(IReadOnlyList<SheetInfo> sheets, long key) =>
        sheets[(int)(key >> 40)].Name + "!" + Cell.A1((int)(key & 0xFFFF), (int)((key >> 16) & 0xFFFFFF));
}
