using Engine.Common;
using Engine.CSharp.Store;

namespace GridSpike;

public enum CfKind : byte { CellIsEqual, DuplicateValues }

/// <summary>A rectangle of source cells, 0-based and inclusive.</summary>
public readonly record struct CellRange(int Row1, int Col1, int Row2, int Col2)
{
    public bool Contains(int row, int col) => row >= Row1 && row <= Row2 && col >= Col1 && col <= Col2;

    /// <summary>"A1" or "A1:B2" (absolute marks allowed).</summary>
    public static CellRange Parse(string a1)
    {
        var parts = a1.Split(':');
        var (r1, c1) = Ref(parts[0]);
        var (r2, c2) = parts.Length > 1 ? Ref(parts[1]) : (r1, c1);
        return new CellRange(Math.Min(r1, r2), Math.Min(c1, c2), Math.Max(r1, r2), Math.Max(c1, c2));
    }

    static (int Row, int Col) Ref(string s)
    {
        int i = 0, col = 0, row = 0;
        while (i < s.Length && (s[i] == '$' || char.IsAsciiLetter(s[i])))
        {
            if (s[i] != '$') col = col * 26 + (char.ToUpperInvariant(s[i]) - 'A' + 1);
            i++;
        }
        for (; i < s.Length; i++) if (s[i] != '$') row = row * 10 + (s[i] - '0');
        return (row - 1, col - 1);
    }
}

/// <summary>One conditional-formatting rule: where, what it tests, and the fill and text colour (0xAARRGGBB) it gives.</summary>
public sealed record CfRule(CfKind Kind, CellRange[] Ranges, CellValue Operand, uint Fill, uint Ink, int Priority)
{
    public bool Covers(int row, int col)
    {
        foreach (var r in Ranges) if (r.Contains(row, col)) return true;
        return false;
    }
}

/// <summary>
/// Excel's conditional formatting for the grid: the rules of a sheet in priority order, asked per visible cell by the snapshot
/// builder (<see cref="TryMatch"/>, the cell's own source position, so a sort or filter keeps a cell's colour with the cell).
/// The first matching rule gives the fill and the text colour (every rule here sets both, so Excel's merging of the properties of
/// several matching rules gives the same). <c>cellIs equal</c> compares as Excel's <c>=</c> does: text against text ignoring case,
/// a number against a number, a blank cell as 0 against a number and as "" against a text, never text against a number.
/// A <see cref="CfKind.DuplicateValues"/> rule needs the whole column: <see cref="PrepareDuplicates"/> counts every value of its
/// ranges once (timed apart), after which a cell is a duplicate when its value occurs twice or more (blanks never).
/// </summary>
public sealed class ColourRules
{
    public static readonly ColourRules None = new([]);

    public IReadOnlyList<CfRule> Rules { get; }
    readonly bool[] _ruleColumns;
    readonly Dictionary<CfRule, DuplicateSet> _dups = new();

    sealed class DuplicateSet
    {
        public required bool[] TextIdIsDuplicate;
        public required HashSet<double> Numbers;
    }

    public ColourRules(IEnumerable<CfRule> rules)
    {
        Rules = [.. rules.OrderBy(r => r.Priority)];
        int maxCol = Rules.Count == 0 ? 0 : Rules.SelectMany(r => r.Ranges).Max(r => r.Col2) + 1;
        _ruleColumns = new bool[maxCol];
        foreach (var r in Rules) foreach (var g in r.Ranges) for (int c = g.Col1; c <= g.Col2; c++) _ruleColumns[c] = true;
    }

    /// <summary>Whether any rule covers column <paramref name="col"/> (the snapshot skips the others without asking).</summary>
    public bool HasRulesIn(int col) => col < _ruleColumns.Length && _ruleColumns[col];

    public bool NeedsDuplicates => Rules.Any(r => r.Kind == CfKind.DuplicateValues);
    public bool DuplicatesReady => Rules.Where(r => r.Kind == CfKind.DuplicateValues).All(_dups.ContainsKey);

    // the three rules of rules.xlsx (the generator's definitions) and their colours
    public const uint DenyFill = 0xFFFFC7CE, DenyInk = 0xFF9C0006, AnyFill = 0xFFFFEB9C, AnyInk = 0xFF9C5700, ZeroFill = 0xFFD9D9D9, ZeroInk = 0xFF595959;
    public const uint DupFill = 0xFFDDEBF7, DupInk = 0xFF1F4E79;

    /// <summary>
    /// The rule set of <c>rules.xlsx</c> for a sheet of the firewall layout (action in D, addresses in F and H, hit count in M), for the CSV
    /// that has none of its own; with <paramref name="duplicates"/> also a duplicate-values rule on the comment column P (the spike's
    /// whole-column rule: the test files have none).
    /// </summary>
    public static ColourRules Firewall(int lastRow, bool duplicates)
    {
        var rules = new List<CfRule>
        {
            new(CfKind.CellIsEqual, [new CellRange(1, 3, lastRow, 3)], CellValue.Str("deny"), DenyFill, DenyInk, 1),
            new(CfKind.CellIsEqual, [new CellRange(1, 5, lastRow, 5), new CellRange(1, 7, lastRow, 7)], CellValue.Str("any"), AnyFill, AnyInk, 2),
            new(CfKind.CellIsEqual, [new CellRange(1, 12, lastRow, 12)], CellValue.Num(0), ZeroFill, ZeroInk, 3),
        };
        if (duplicates) rules.Add(new(CfKind.DuplicateValues, [new CellRange(1, 15, lastRow, 15)], default, DupFill, DupInk, 4));
        return new ColourRules(rules);
    }

    public bool TryMatch(ColumnStore store, int sheet, int row, int col, in CellValue v, out uint fill, out uint ink)
    {
        foreach (var r in Rules)
        {
            if (!r.Covers(row, col)) continue;
            bool hit = r.Kind switch
            {
                CfKind.CellIsEqual => Equal(v, r.Operand),
                CfKind.DuplicateValues => IsDuplicate(store, sheet, r, row, col, v),
                _ => false,
            };
            if (hit) { fill = r.Fill; ink = r.Ink; return true; }
        }
        fill = ink = 0;
        return false;
    }

    /// <summary>Excel's <c>=</c> for a cell against a rule operand.</summary>
    public static bool Equal(in CellValue cell, in CellValue operand)
    {
        var c = cell.Kind == CellKind.Empty ? (operand.Kind == CellKind.Text ? CellValue.Str("") : CellValue.Num(0)) : cell;
        if (c.Kind != operand.Kind) return false;
        return c.Kind switch
        {
            CellKind.Number or CellKind.Bool => c.Number == operand.Number,
            CellKind.Text => string.Equals(c.Text, operand.Text, StringComparison.OrdinalIgnoreCase),
            CellKind.Error => c.Error == operand.Error,
            _ => false,
        };
    }

    bool IsDuplicate(ColumnStore store, int sheet, CfRule r, int row, int col, in CellValue v)
    {
        if (!_dups.TryGetValue(r, out var set)) return false;   // not prepared: no colour, never a wrong one
        switch (v.Kind)
        {
            case CellKind.Number: return set.Numbers.Contains(v.Number);
            case CellKind.Text:
                {
                    var b = store.BlockAt(sheet, col, row >> ColumnStore.Shift);
                    int id = b?.Ints?[row & ColumnStore.Mask] ?? -1;
                    return id >= 0 && id < set.TextIdIsDuplicate.Length && set.TextIdIsDuplicate[id];
                }
            default: return false;
        }
    }

    /// <summary>
    /// The whole-column pass of every duplicate-values rule: counts each value of its ranges (text by pool id, then the ids grouped
    /// ignoring case), so <see cref="TryMatch"/> answers a cell with one look-up. Returns the time it took in milliseconds.
    /// </summary>
    public double PrepareDuplicates(ColumnStore store, int sheet)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var r in Rules.Where(x => x.Kind == CfKind.DuplicateValues))
        {
            var idCount = new int[store.Strings.Count];
            var numbers = new Dictionary<double, int>();
            foreach (var g in r.Ranges)
            {
                for (int col = g.Col1; col <= g.Col2; col++)
                {
                    int last = Math.Min(g.Row2, store.RowCount(sheet) - 1);
                    for (int row = g.Row1; row <= last;)
                    {
                        int bi = row >> ColumnStore.Shift, off = row & ColumnStore.Mask;
                        int n = Math.Min(last - row + 1, ColumnStore.BlockSize - off);
                        var b = store.BlockAt(sheet, col, bi);
                        if (b is not null)
                        {
                            for (int k = off; k < off + n; k++)
                            {
                                var kind = (CellKind)(b.Kinds[k] & ColumnStore.KindMask);
                                if (kind == CellKind.Text) idCount[b.Ints![k]]++;
                                else if (kind == CellKind.Number) numbers[b.Numbers![k]] = numbers.GetValueOrDefault(b.Numbers![k]) + 1;
                            }
                        }
                        row += n;
                    }
                }
            }
            // ids that differ only in case are one value for Excel
            var byText = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int id = 0; id < idCount.Length; id++)
                if (idCount[id] > 0) byText[store.Strings[id]] = byText.GetValueOrDefault(store.Strings[id]) + idCount[id];
            var dupIds = new bool[idCount.Length];
            for (int id = 0; id < idCount.Length; id++)
                if (idCount[id] > 0 && byText[store.Strings[id]] >= 2) dupIds[id] = true;
            _dups[r] = new DuplicateSet
            {
                TextIdIsDuplicate = dupIds,
                Numbers = [.. numbers.Where(kv => kv.Value >= 2).Select(kv => kv.Key)],
            };
        }
        return (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }
}
