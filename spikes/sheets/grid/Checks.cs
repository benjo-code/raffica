using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Engine.Common;
using Engine.CSharp.Store;
using SkiaSharp;

namespace GridSpike;

/// <summary>
/// The headless checks of the grid (<c>sheets-grid --check</c>): exit 0 when all pass, 1 when one fails. Each check asserts that
/// its inputs are not empty and has a negative control where one fits, so a check that compares nothing cannot pass. No text of a
/// cell is printed (the test files are generated; the rule holds anyway).
/// </summary>
public sealed class Checks(string data)
{
    int _failed;

    public int Run()
    {
        Check("AxisIndexFindsRows", AxisIndexFindsRows);
        Check("SnapshotIsImmutable", SnapshotIsImmutable);
        Check("RulesMatch", RulesMatch);
        Check("SortIsStable", SortIsStable);
        Check("TextRanksMatchTheComparer", TextRanksMatchTheComparer);
        Check("CultureRanksMatchTheCollator", CultureRanksMatchTheCollator);
        Check("FilterMatches", FilterMatches);
        Check("OverflowAndMerges", OverflowAndMerges);
        Console.WriteLine(_failed == 0 ? "all checks passed" : $"{_failed} check(s) failed");
        return _failed == 0 ? 0 : 1;
    }

    void Check(string name, Func<string> body)
    {
        try
        {
            var detail = body();
            Console.WriteLine($"PASS {name}: {detail}");
        }
        catch (CheckSkipped e)
        {
            Console.WriteLine($"SKIP {name}: {e.Message}");
        }
        catch (Exception e)
        {
            _failed++;
            Console.WriteLine($"FAIL {name}: {e.GetType().Name}: {e.Message}");
        }
    }

    sealed class CheckFailed(string message) : Exception(message);

    /// <summary>A check that cannot run in this build (said as SKIP, not counted as a failure).</summary>
    sealed class CheckSkipped(string message) : Exception(message);

    static void Assert(bool ok, string message) { if (!ok) throw new CheckFailed(message); }

    // ---- AxisIndexFindsRows ---------------------------------------------------------------------------------------------

    /// <summary>
    /// For 1,000 seeded offsets (and every boundary of the custom rows), <see cref="AxisIndex.IndexAt"/> equals a linear scan over the
    /// same heights: 50,001 rows of 20 DIPs, about one in a hundred at a custom height between 5 and 120 and one in five hundred hidden
    /// (height 0). Negative control: an axis that ignores the custom heights gives another row for some of the offsets.
    /// </summary>
    static string AxisIndexFindsRows()
    {
        const int n = 50_001;
        var rng = new Random(4242);
        var custom = new Dictionary<int, double>();
        for (int i = 0; i < n; i++)
        {
            int k = rng.Next(500);
            if (k == 0) custom[i] = 0;
            else if (k < 6) custom[i] = 5 + rng.Next(116);
        }
        int hidden = custom.Count(kv => kv.Value == 0);
        Assert(custom.Count > 100 && hidden > 10, "too few custom heights to test");
        var heights = new double[n];
        for (int i = 0; i < n; i++) heights[i] = custom.TryGetValue(i, out var h) ? h : GridSheet.DefaultRowHeight;
        var axis = AxisIndex.FromSource(n, GridSheet.DefaultRowHeight, custom);
        var uniform = AxisIndex.Uniform(n, GridSheet.DefaultRowHeight);

        var prefix = new double[n + 1];
        for (int i = 0; i < n; i++) prefix[i + 1] = prefix[i] + heights[i];
        Assert(Math.Abs(axis.Total - prefix[n]) < 1e-6, "total height differs");

        int Linear(double offset)
        {
            if (offset <= 0) return 0;
            for (int i = 0; i < n; i++) if (offset < prefix[i + 1]) return i;
            return n - 1;
        }

        var offsets = new List<double>();
        for (int i = 0; i < 1000; i++) offsets.Add(rng.NextDouble() * prefix[n] * 1.02 - 10);
        foreach (var row in custom.Keys.Take(200)) { offsets.Add(prefix[row]); offsets.Add(prefix[row + 1]); offsets.Add(prefix[row] + 0.5); }
        int differsFromUniform = 0, checkedCount = 0;
        foreach (var off in offsets)
        {
            int want = Linear(off), got = axis.IndexAt(off);
            Assert(want == got, $"IndexAt({off:F2}) = {got}, linear scan gives {want}");
            if (want >= 0 && want < n) Assert(Math.Abs(axis.Offset(want) - prefix[want]) < 1e-6, $"Offset({want}) differs");
            if (uniform.IndexAt(off) != want) differsFromUniform++;
            checkedCount++;
        }
        Assert(differsFromUniform > 0, "negative control: the uniform axis agrees everywhere, so the custom heights were not tested");
        // the uniform axis against its own linear scan (a smaller one: no array behind it)
        var small = AxisIndex.Uniform(3001, 20);
        for (int i = 0; i < 1000; i++)
        {
            double off = rng.NextDouble() * 3001 * 20 * 1.02 - 5;
            int want = off <= 0 ? 0 : Math.Min((int)(off / 20), 3000);
            for (int k = 0; k < 3001; k++) if (off < (k + 1) * 20.0) { want = off <= 0 ? 0 : k; break; }
            Assert(small.IndexAt(off) == want, $"uniform IndexAt({off:F2})");
        }
        return $"{checkedCount} offsets, {custom.Count} custom rows ({hidden} hidden), {differsFromUniform} differ from a uniform axis (negative control)";
    }

    // ---- SnapshotIsImmutable --------------------------------------------------------------------------------------------

    sealed class PlainFormat : ICellFormat
    {
        public string Shown(int row, int col, in CellValue v, out CellAlign align)
        {
            align = v.Kind == CellKind.Number ? CellAlign.Right : CellAlign.Left;
            return v.Kind switch { CellKind.Text => v.Text ?? "", CellKind.Number => GridSheet.General(v.Number), _ => "" };
        }

        public int Font(int row, int col) => row == 0 ? 1 : 0;
    }

    static GridSheet SmallSheet(int rows, int cols, Func<int, int, CellValue> value, List<Merge>? merges = null)
    {
        var store = new ColumnStore();
        int sheet = store.AddSheet("small");
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                var v = value(r, c);
                if (!v.IsEmpty) store.Set(sheet, r, c, v);
            }
        return new GridSheet
        {
            Name = "small", Store = store, Sheet = sheet, Format = new PlainFormat(),
            Rows = store.RowCount(sheet), Cols = store.ColCount(sheet), Merges = merges ?? [],
        };
    }

    static byte[] Pixels(ViewportSnapshot s, GridRenderer renderer, int width, int height, float scale)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.Magenta);
            renderer.Draw(canvas, s, scale);
        }
        return bmp.Bytes;
    }

    /// <summary>
    /// A snapshot drawn after the store changed draws exactly what it drew before (pixel for pixel), and a snapshot taken after the
    /// change draws something else (the negative control: the change is visible, so equality means something). Then the same in a
    /// headless Avalonia window: the frame drawn again without a new render pass equals the first, and the frame after an invalidation
    /// differs.
    /// </summary>
    static string SnapshotIsImmutable()
    {
        var sheet = SmallSheet(300, 10, (r, c) => r == 0 ? CellValue.Str("head " + c) : c % 3 == 2 ? CellValue.Num(r * 10 + c) : CellValue.Str($"r{r} c{c}"));
        var view = new GridView(sheet);
        var snap = ViewportSnapshot.Build(view, 800, 600, 1);
        int texts = snap.AllTexts.Count();
        Assert(texts > 100, $"the snapshot holds only {texts} texts");
        var before = snap.AllTexts.First(t => t.Row == 5 && t.Col == 1).Text;

        using var cache = new TextCache(TextCache.DefaultFaces());
        var renderer = new GridRenderer(cache);
        var a = Pixels(snap, renderer, 800, 600, 1f);
        Assert(a.Any(b => b != 0), "nothing was drawn");

        for (int r = 0; r < 300; r++) for (int c = 0; c < 10; c++) sheet.Store.Set(sheet.Sheet, r, c, CellValue.Str("changed"));
        var b = Pixels(snap, renderer, 800, 600, 1f);
        Assert(a.AsSpan().SequenceEqual(b), "the old snapshot drew differently after the store changed");
        Assert(snap.AllTexts.First(t => t.Row == 5 && t.Col == 1).Text == before, "the snapshot's text changed with the store");

        var snap2 = ViewportSnapshot.Build(view, 800, 600, 2);
        var c2 = Pixels(snap2, renderer, 800, 600, 1f);
        Assert(!a.AsSpan().SequenceEqual(c2), "negative control: a new snapshot of the changed store draws the same pixels");

        // the same through Avalonia: the render thread's draw operation keeps its snapshot
        var sheet2 = SmallSheet(300, 10, (r, c) => CellValue.Str($"r{r} c{c}"));
        var control = new GridControl(new GridView(sheet2));
        var window = new Window { Width = 640, Height = 480 };
        GridControl.ApplyBareTemplate(window, control);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var f1 = Frame(window);
        int draws1 = control.DrawCount;
        for (int r = 0; r < 300; r++) for (int c = 0; c < 10; c++) sheet2.Store.Set(sheet2.Sheet, r, c, CellValue.Str("changed"));
        var f2 = Frame(window);
        control.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();
        var f3 = Frame(window);
        window.Close();
        Assert(draws1 > 0, "the headless window never drew the grid");
        Assert(f1.AsSpan().SequenceEqual(f2), "the headless frame changed without a new snapshot");
        Assert(!f1.AsSpan().SequenceEqual(f3), "negative control: the frame after the invalidation equals the old one");
        return $"{texts} texts, pixels equal after the store changed, differ for a new snapshot; headless window: same frame without a render pass, new frame after one ({control.DrawCount} draws)";
    }

    static byte[] Frame(Window window)
    {
        var frame = window.CaptureRenderedFrame() ?? throw new CheckFailed("no frame captured");
        using var fb = frame.Lock();
        var bytes = new byte[fb.RowBytes * fb.Size.Height];
        System.Runtime.InteropServices.Marshal.Copy(fb.Address, bytes, 0, bytes.Length);
        return bytes;
    }

    // ---- RulesMatch -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// For every visible cell of the first screen of <c>rules.xlsx</c> (the generator's and, when present, Excel's saved copy, whose
    /// <c>dxf</c> entries are in another order), the snapshot's fill and text colour are what the file's rule definitions give: red for
    /// <c>deny</c> in D, amber for <c>any</c> in F and H, grey for a hit count of 0 in M, nothing elsewhere. The expected colour is worked
    /// out here from the cell values, not by <see cref="ColourRules"/>. Each colour must occur on the screen, and Excel's <c>=</c> rules
    /// are checked as negative controls (case, a text "0" against 0, a blank against 0).
    /// </summary>
    string RulesMatch()
    {
        Assert(ColourRules.Equal(CellValue.Str("Deny"), CellValue.Str("deny")), "Excel's = ignores case");
        Assert(!ColourRules.Equal(CellValue.Str("0"), CellValue.Num(0)), "negative control: a text \"0\" is not the number 0");
        Assert(ColourRules.Equal(CellValue.Empty, CellValue.Num(0)), "a blank cell equals 0");
        Assert(!ColourRules.Equal(CellValue.Empty, CellValue.Str("any")), "negative control: a blank cell is not \"any\"");

        var files = new List<string> { Path.Combine(data, "rules.xlsx") };
        var excel = Path.Combine(data, "excel", "rules.xlsx");
        if (File.Exists(excel)) files.Add(excel);
        var notes = new List<string>();
        foreach (var file in files)
        {
            Assert(File.Exists(file), "missing " + file);
            var sheet = GridSheet.LoadXlsx(file);
            Assert(sheet.Rules.Rules.Count == 3, $"{Path.GetFileName(file)}: {sheet.Rules.Rules.Count} rules read, 3 expected");
            Assert(sheet.FrozenRows == 1, "the frozen header row was not read");
            var view = new GridView(sheet);
            var snap = ViewportSnapshot.Build(view, 1600, 900, 1);
            var fills = new Dictionary<(int, int), uint>();
            foreach (var region in snap.Regions.Where(r => !r.Name.StartsWith("header", StringComparison.Ordinal)))
                foreach (var f in region.Fills) if (f.Layer != FillLayer.Overflow && f.Color != 0xFFFFFFFF) fills[(f.Row, f.Col)] = f.Color;
            int red = 0, amber = 0, grey = 0, plain = 0, cells = 0;
            var seen = new HashSet<(int, int)>();
            foreach (var region in snap.Regions.Where(r => !r.Name.StartsWith("header", StringComparison.Ordinal)))
            {
                foreach (var t in region.Texts)
                {
                    if (!seen.Add((t.Row, t.Col))) continue;
                    cells++;
                    var v = sheet.Store.Get(sheet.Sheet, t.Row, t.Col);
                    uint want = 0, ink = 0;
                    if (t.Row >= 1 && t.Row <= 50_000)
                    {
                        if (t.Col == 3 && v.Kind == CellKind.Text && string.Equals(v.Text, "deny", StringComparison.OrdinalIgnoreCase)) { want = 0xFFFFC7CE; ink = 0xFF9C0006; red++; }
                        else if (t.Col is 5 or 7 && v.Kind == CellKind.Text && string.Equals(v.Text, "any", StringComparison.OrdinalIgnoreCase)) { want = 0xFFFFEB9C; ink = 0xFF9C5700; amber++; }
                        else if (t.Col == 12 && (v.Kind == CellKind.Empty || (v.Kind == CellKind.Number && v.Number == 0))) { want = 0xFFD9D9D9; ink = 0xFF595959; grey++; }
                        else if (t.Col is 3 or 5 or 7 or 12) plain++;
                    }
                    uint got = fills.TryGetValue((t.Row, t.Col), out var g) ? g : 0;
                    Assert(got == want, $"{Path.GetFileName(file)} cell R{t.Row + 1}C{t.Col + 1}: fill {got:X8}, the rules give {want:X8}");
                    if (want != 0) Assert(t.Ink == ink, $"{Path.GetFileName(file)} cell R{t.Row + 1}C{t.Col + 1}: text colour {t.Ink:X8}, the rules give {ink:X8}");
                    else Assert(t.Ink == 0, $"{Path.GetFileName(file)} cell R{t.Row + 1}C{t.Col + 1}: coloured text without a rule");
                }
            }
            foreach (var ((row, col), color) in fills)
                Assert(seen.Contains((row, col)) || color == 0xFFD9D9D9, $"a fill at R{row + 1}C{col + 1} with no visible cell");
            Assert(red > 0 && amber > 0 && grey > 0 && plain > 0, $"{Path.GetFileName(file)}: the first screen lacks a case (red {red}, amber {amber}, grey {grey}, plain {plain})");
            Assert(snap.AllTexts.Any(t => t.Col == 12), "column M is not on the first screen");
            notes.Add($"{(file == excel ? "excel/" : "")}{Path.GetFileName(file)}: {cells} cells, red {red}, amber {amber}, grey {grey}, uncoloured in rule columns {plain}");
        }
        return string.Join("; ", notes);
    }

    // ---- SortIsStable, FilterMatches ------------------------------------------------------------------------------------

    GridSheet? _fifty;
    GridSheet Fifty() => _fifty ??= GridSheet.LoadCsv(Path.Combine(data, "firewall-50k.csv"), demoMerges: false, duplicates: false);

    static int ClassOf(in CellValue v) => v.Kind switch { CellKind.Number => 0, CellKind.Text => 1, CellKind.Bool => 2, CellKind.Error => 3, _ => 4 };

    /// <summary>Excel's ascending order: numbers, then text ignoring case, then logicals, errors, blanks; written here apart from <see cref="SortFilter"/>.</summary>
    static int Compare(in CellValue a, in CellValue b)
    {
        int ca = ClassOf(a), cb = ClassOf(b);
        if (ca != cb) return ca.CompareTo(cb);
        return ca switch
        {
            0 or 2 => a.Number.CompareTo(b.Number),
            1 => string.Compare(a.Text, b.Text, StringComparison.OrdinalIgnoreCase),
            3 => ((int)a.Error).CompareTo((int)b.Error),
            _ => 0,
        };
    }

    /// <summary>(ordered, stable, adjacent equal pairs) of a row order by a column.</summary>
    static (bool Ordered, bool Stable, int Ties) Judge(GridSheet s, int col, int[] order)
    {
        bool ordered = true, stable = true;
        int ties = 0;
        for (int i = 1; i < order.Length; i++)
        {
            var a = s.Store.Get(s.Sheet, order[i - 1], col);
            var b = s.Store.Get(s.Sheet, order[i], col);
            int c = Compare(a, b);
            if (c > 0) ordered = false;
            if (c == 0) { ties++; if (order[i - 1] > order[i]) stable = false; }
        }
        return (ordered, stable, ties);
    }

    /// <summary>
    /// Sorting <c>firewall-50k.csv</c> by the source address (text) and by the hit count (number) gives a permutation of the data rows in
    /// Excel's order that keeps equal keys in their old order; the header stays out. Negative control: an unstable sort of the same
    /// keys (<see cref="Array.Sort(Array, Array)"/>, an introsort) is caught by the same stability test.
    /// </summary>
    string SortIsStable()
    {
        var s = Fifty();
        var rows = SortFilter.DataRows(s);
        Assert(rows.Length == 50_000, $"{rows.Length} data rows, 50,000 expected");
        var notes = new List<string>();
        foreach (var (col, label) in new[] { (5, "address"), (12, "hit count") })
        {
            var order = SortFilter.Sort(s.Store, s.Sheet, col, rows);
            Assert(order.Length == rows.Length && order.Order().SequenceEqual(rows), $"{label}: not a permutation of the data rows");
            Assert(!order.SequenceEqual(rows), $"{label}: the order did not change");
            var (ordered, stable, ties) = Judge(s, col, order);
            Assert(ordered, $"{label}: not in ascending order");
            Assert(ties > 100, $"{label}: only {ties} equal neighbours, stability is not tested");
            Assert(stable, $"{label}: equal keys changed their order");
            notes.Add($"{label} {ties} equal neighbours kept in order");
        }
        // descending by hit count: reverse order of values, equal keys still in their old order
        {
            var order = SortFilter.Sort(s.Store, s.Sheet, 12, rows, descending: true);
            for (int i = 1; i < order.Length; i++)
            {
                var a = s.Store.Get(s.Sheet, order[i - 1], 12); var b = s.Store.Get(s.Sheet, order[i], 12);
                int c = Compare(a, b);
                Assert(c >= 0, "descending: not in descending order");
                if (c == 0) Assert(order[i - 1] < order[i], "descending: equal keys changed their order");
            }
        }
        // negative control: an introsort of the address keys is not stable, and Judge says so
        var keys = rows.Select(r => s.Store.Get(s.Sheet, r, 5).Text ?? "").ToArray();
        var items = rows.ToArray();
        Array.Sort(keys, items, StringComparer.OrdinalIgnoreCase);
        var (_, unstable, _) = Judge(s, 5, items);
        Assert(!unstable, "negative control: an introsort passed the stability test, so the test cannot see instability");
        notes.Add("descending ok, introsort caught as unstable (negative control)");
        return string.Join("; ", notes);
    }

    /// <summary>The texts the rank checks share: the distinct addresses of <c>firewall-50k.csv</c> and seeded synthetic texts.</summary>
    (string[] Addresses, string[] Synthetic, int NonAscii, int CaseTwins) RankInputs()
    {
        var s = Fifty();
        var addresses = SortFilter.DataRows(s).Select(r => s.Store.Get(s.Sheet, r, 5).Text).OfType<string>().Distinct().ToArray();
        Assert(addresses.Length > 10_000, $"only {addresses.Length} distinct addresses");
        var rng = new Random(4242);
        const string ascii = "aAbBzZ09.:/- _~";
        string[] odd = ["\u00e4", "\u00c4", "\u00fc", "\u00df", "\u0131", "\u0130", "\u017f", "\u212a", "\u00e9", "\ud83d\ude00", "\0", "\u00ff", "\u0100"];
        var synthetic = new List<string> { "", "a", "A", "aaaaaaaa", "AAAAAAAA", "aaaaaaaa\0", "aaaaaaaa" + "\u00e4", "aaaaaaaab", "aaaaaaa", "\u0131x", "Ix", "iy", "\u017fa", "Sb" };
        for (int i = 0; i < 20_000; i++)
        {
            var b = new System.Text.StringBuilder();
            string prefix = (i % 4) switch { 0 => "", 1 => "2001:DB8:", 2 => "2001:db8:0000:", _ => "2001:DB8:0000:1111:2222:" };
            b.Append(prefix);
            int len = rng.Next(0, 14);
            for (int k = 0; k < len; k++)
                b.Append(rng.Next(40) == 0 ? odd[rng.Next(odd.Length)] : ascii[rng.Next(ascii.Length)].ToString());
            var t = b.ToString();
            synthetic.Add(t);
            if (rng.Next(5) == 0) synthetic.Add(rng.Next(2) == 0 ? t.ToUpperInvariant() : t.ToLowerInvariant());
        }
        var synth = synthetic.Distinct(StringComparer.Ordinal).ToArray();
        int nonAscii = synth.Count(t => t.Any(c => c >= 0x80 || c == 0));
        int caseTwins = synth.Length - synth.Distinct(StringComparer.OrdinalIgnoreCase).Count();
        Assert(nonAscii > 100 && caseTwins > 100, $"synthetic texts too tame: {nonAscii} with NUL or non-ASCII, {caseTwins} case twins");
        return (addresses, synth, nonAscii, caseTwins);
    }

    /// <summary>Ranks by a comparison sort: equal (comparer 0) texts share a rank.</summary>
    static int[] RankOracle(string[] texts, IComparer<string> comparer)
    {
        var idx = Enumerable.Range(0, texts.Length).ToArray();
        var keys = (string[])texts.Clone();
        Array.Sort(keys, idx, comparer);
        var rank = new int[texts.Length];
        int r = 0;
        for (int k = 0; k < idx.Length; k++)
        {
            if (k > 0 && comparer.Compare(keys[k - 1], keys[k]) != 0) r++;
            rank[idx[k]] = r;
        }
        return rank;
    }

    /// <summary>
    /// The text ranks of a sort (<see cref="SortFilter.TextRanks"/>, a prefix-key radix sort since the optimisation round) equal the ranks
    /// that <see cref="Array.Sort{T}(T[], IComparer{T})"/> with <see cref="StringComparer.OrdinalIgnoreCase"/> gives: the same order, and
    /// one rank exactly for texts equal ignoring case. Inputs: every address of <c>firewall-50k.csv</c> (long shared prefixes, IPv6), and
    /// seeded synthetic texts with case variants, prefixes of 8, 16 and 24 characters, NUL, non-ASCII letters (ı, ſ and the Kelvin sign among them, which other case foldings map to ASCII
    /// letters), a surrogate pair and the empty text; the fallback path is ranked too. Negative control: a case-sensitive ordinal ranking differs from the oracle.
    /// </summary>
    string TextRanksMatchTheComparer()
    {
        var (addresses, synth, nonAscii, caseTwins) = RankInputs();

        foreach (var (label, texts) in new[] { ("addresses", addresses), ("synthetic", synth) })
        {
            var want = RankOracle(texts, StringComparer.OrdinalIgnoreCase);
            var got = SortFilter.TextRanks(texts);
            Assert(got.Length == texts.Length, $"{label}: {got.Length} ranks for {texts.Length} texts");
            for (int i = 0; i < texts.Length; i++) Assert(got[i] == want[i], $"{label}: text {i} has rank {got[i]}, the comparer gives {want[i]}");
            Assert(SortFilter.TextRanks(texts, forceFallback: true).SequenceEqual(want), $"{label}: the fallback to the comparer ranks differently");
        }
        var ordinal = RankOracle(synth, StringComparer.Ordinal);
        Assert(!ordinal.SequenceEqual(RankOracle(synth, StringComparer.OrdinalIgnoreCase)), "negative control: a case-sensitive ranking equals the oracle");
        return $"{addresses.Length} addresses and {synth.Length} synthetic texts ({nonAscii} with NUL or non-ASCII, {caseTwins} case twins) ranked as the comparer ranks them, by the prefix keys and by the fallback; a case-sensitive ranking differs (negative control)";
    }

    /// <summary>
    /// The culture text sort (<see cref="SortFilter.CultureRanks"/>: ICU or NLS sort keys per distinct text, ignoring case, ordered by
    /// prefix keys over their bytes) ranks as a comparison sort with the culture's own comparer
    /// (<see cref="StringComparer.Create(System.Globalization.CultureInfo, System.Globalization.CompareOptions)"/>, ignoring case) ranks,
    /// for en-US and de-DE, over the inputs of <see cref="TextRanksMatchTheComparer"/>; and a sort of <c>firewall-50k.csv</c> by the
    /// address in that order is a stable permutation. Negative control: for the addresses the culture order differs from the ordinal
    /// one (punctuation is weighted differently), so the two sorts are not the same behaviour. Only in a build without invariant
    /// globalization (<c>-p:SheetsCulture=true</c>); the invariant build says SKIP.
    /// </summary>
    string CultureRanksMatchTheCollator()
    {
        if (!SortFilter.CultureAvailable) throw new CheckSkipped("invariant globalization build (publish with -p:SheetsCulture=true to run it)");
        var (addresses, synth, _, _) = RankInputs();
        var notes = new List<string>();
        foreach (var name in new[] { "en-US", "de-DE" })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(name);
            var comparer = StringComparer.Create(culture, System.Globalization.CompareOptions.IgnoreCase);
            foreach (var (label, texts) in new[] { ("addresses", addresses), ("synthetic", synth) })
            {
                var want = RankOracle(texts, comparer);
                var got = SortFilter.CultureRanks(texts, culture.CompareInfo);
                Assert(got.Length == texts.Length, $"{name} {label}: {got.Length} ranks for {texts.Length} texts");
                for (int i = 0; i < texts.Length; i++) Assert(got[i] == want[i], $"{name} {label}: text {i} has rank {got[i]}, the collator gives {want[i]}");
            }
            // neighbours in the ordinal order that the collation puts the other way round
            static int Reversed(int[] ordinal, int[] cultural)
            {
                var idx = Enumerable.Range(0, ordinal.Length).OrderBy(i => ordinal[i]).ToArray();
                int n = 0;
                for (int k = 1; k < idx.Length; k++) if (cultural[idx[k - 1]] > cultural[idx[k]]) n++;
                return n;
            }
            int differ = Reversed(SortFilter.TextRanks(addresses), SortFilter.CultureRanks(addresses, culture.CompareInfo));
            int differSynth = Reversed(SortFilter.TextRanks(synth), SortFilter.CultureRanks(synth, culture.CompareInfo));
            Assert(differ > 0, $"negative control: {name} orders the addresses as the ordinal sort does");

            var s = Fifty();
            var rows = SortFilter.DataRows(s);
            var order = SortFilter.Sort(s.Store, s.Sheet, 5, rows, culture: culture.CompareInfo);
            Assert(order.Order().SequenceEqual(rows), $"{name}: not a permutation of the data rows");
            int ties = 0;
            for (int i = 1; i < order.Length; i++)
            {
                string a = s.Store.Get(s.Sheet, order[i - 1], 5).Text ?? "", b = s.Store.Get(s.Sheet, order[i], 5).Text ?? "";
                int c = comparer.Compare(a, b);
                Assert(c <= 0, $"{name}: rows not in the collator's order");
                if (c == 0) { ties++; Assert(order[i - 1] < order[i], $"{name}: equal keys changed their order"); }
            }
            Assert(ties > 100, $"{name}: only {ties} equal neighbours, stability is not tested");
            notes.Add($"{name} ({addresses.Length} addresses and {synth.Length} synthetic texts as the collator ranks them; {differ} address and {differSynth} synthetic neighbour pairs of the ordinal order reversed; the 50k sort stable over {ties} ties)");
        }
        return SortFilter.Collation + ": " + string.Join("; ", notes);
    }

    /// <summary>
    /// Filtering by "contains <c>10.0.</c>" on the source address keeps exactly the rows whose shown text contains it (ignoring case,
    /// as Excel's text filter), in the order given; the same after a sort. Negative controls: a text that occurs nowhere keeps nothing,
    /// and the filter does not keep every row.
    /// </summary>
    string FilterMatches()
    {
        var s = Fifty();
        var rows = SortFilter.DataRows(s);
        int[] Oracle(int[] input, string needle) => input.Where(r =>
        {
            var v = s.Store.Get(s.Sheet, r, 5);
            if (v.IsEmpty) return false;
            return s.Format.Shown(r, 5, v, out _).Contains(needle, StringComparison.OrdinalIgnoreCase);
        }).ToArray();

        var got = SortFilter.Filter(s, 5, rows, "10.0.");
        var want = Oracle(rows, "10.0.");
        Assert(want.Length > 0 && want.Length < rows.Length, $"the oracle keeps {want.Length} of {rows.Length} rows");
        Assert(got.SequenceEqual(want), $"filter keeps {got.Length} rows, the oracle {want.Length} (or another order)");

        var sorted = SortFilter.Sort(s.Store, s.Sheet, 12, rows);
        var got2 = SortFilter.Filter(s, 5, sorted, "10.0.");
        Assert(got2.SequenceEqual(Oracle(sorted, "10.0.")), "the filter of a sorted order differs from the oracle");
        var none = SortFilter.Filter(s, 5, rows, "no-such-address-zz");
        Assert(none.Length == 0, "negative control: a text that occurs nowhere kept rows");
        return $"{got.Length} of {rows.Length} rows kept, equal to the oracle, also after a sort; a missing text keeps none";
    }

    // ---- OverflowAndMerges ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Text overflows into empty neighbours and stops at the next non-empty cell; a number never overflows; a text whose cell is
    /// scrolled out to the left still draws into the visible empty cells; a merged area draws one text over its whole rectangle,
    /// hides its covered cells and the grid lines inside it.
    /// </summary>
    static string OverflowAndMerges()
    {
        var merges = new List<Merge> { new(6, 1, 7, 3) };
        var sheet = SmallSheet(12, 8, (r, c) => (r, c) switch
        {
            (0, _) => CellValue.Str("h" + c),
            (2, 1) => CellValue.Str("a long text that does not fit its cell"),
            (2, 4) => CellValue.Str("stop"),
            (3, 1) => CellValue.Str("blocked text that does not fit"),
            (3, 2) => CellValue.Str("x"),
            (4, 1) => CellValue.Num(123456789012),
            (6, 1) => CellValue.Str("merged"),
            (6, 2) => CellValue.Str("covered"),
            (7, 1) => CellValue.Str("covered too"),
            (9, 7) => CellValue.Str("end"),
            _ => CellValue.Empty,
        }, merges);
        var view = new GridView(sheet);
        var snap = ViewportSnapshot.Build(view, 900, 500, 1);
        TextItem At(ViewportSnapshot s, int r, int c) => s.AllTexts.Single(t => t.Row == r && t.Col == c);

        var a = At(snap, 2, 1);
        double col4 = a.Cell.X + view.ColAxis.Offset(4) - view.ColAxis.Offset(1);
        Assert(Math.Abs(a.Clip.Right - col4) < 0.01, $"overflow clip ends at {a.Clip.Right:F1}, the next non-empty cell starts at {col4:F1}");
        var b = At(snap, 3, 1);
        Assert(Math.Abs(b.Clip.Right - b.Cell.Right) < 0.01, "text overflowed into a non-empty neighbour");
        var n = At(snap, 4, 1);
        Assert(n.IsNumber && Math.Abs(n.Clip.Right - n.Cell.Right) < 0.01, "a number overflowed");
        var m = At(snap, 6, 1);
        double mergedW = view.ColAxis.Offset(4) - view.ColAxis.Offset(1), mergedH = view.RowAxis.Offset(8) - view.RowAxis.Offset(6);
        Assert(Math.Abs(m.Cell.W - mergedW) < 0.01 && Math.Abs(m.Cell.H - mergedH) < 0.01, "the merged text does not span the merged area");
        Assert(!snap.AllTexts.Any(t => (t.Row, t.Col) is (6, 2) or (7, 1)), "a covered cell of a merge was drawn");
        Assert(snap.Regions.SelectMany(r => r.Fills).Any(f => f.Layer == FillLayer.Merge && f.Row == 6 && f.Col == 1), "the merged area does not hide the grid lines inside it");
        Assert(snap.Regions.SelectMany(r => r.MergeOutlines).Any(), "the merged area has no outline");

        // scrolled right by column B's width: B is out of view, its text still overflows into C and D
        var body = ViewportSnapshot.BodyRect(view, 900, 500);
        view.ScrollTo(view.ColAxis.Offset(2) - view.FrozenWidth, 0, body.W, body.H);
        var scrolled = ViewportSnapshot.Build(view, 900, 500, 2);
        var s = At(scrolled, 2, 1);
        Assert(s.Cell.Right <= body.X + 0.01 && s.Clip.Right > body.X, "the text of a cell left of the view does not reach into the view");

        // drawn: the vertical lines are hidden only as far as the text reaches (the real display showed the lines gone to the next
        // value or the end of the view, also behind a short text); row 2 reaches into D, row 10 ("ab", short) stays in its cell
        var lines = SmallSheet(12, 8, (r, c) => (r, c) switch
        {
            (0, _) => CellValue.Str("h" + c),
            (2, 1) => CellValue.Str("a long text that does not fit its cell"),
            (2, 4) => CellValue.Str("stop"),
            (10, 1) => CellValue.Str("ab"),
            _ => CellValue.Empty,
        });
        var lv = new GridView(lines);
        var ls = ViewportSnapshot.Build(lv, 900, 500, 3);
        using var lineCache = new TextCache(TextCache.DefaultFaces());
        var px = Pixels(ls, new GridRenderer(lineCache), 900, 500, 1);
        var origin = At(ls, 2, 1).Cell;
        bool LineAt(int col, int row)
        {
            // the vertical line at the left edge of the column, 3 DIPs below the row's top (above the glyphs of a bottom-aligned
            // text, which would read as a line), at scale 1 (one device pixel per DIP); lines are drawn at round(x) - 1
            double x = origin.X + lv.ColAxis.Offset(col) - lv.ColAxis.Offset(1);
            double y = origin.Y + lv.RowAxis.Offset(row) - lv.RowAxis.Offset(2) + 3;
            int i = ((int)y * 900 + (int)Math.Round(x) - 1) * 4;
            return px[i] < 0xF0;   // a grid line (D4D4D4), not white
        }
        Assert(!LineAt(2, 2) && !LineAt(3, 2), "the long text did not hide the lines it runs across");
        Assert(LineAt(4, 2), "the line before the next value is gone");
        Assert(LineAt(2, 10) && LineAt(3, 10) && LineAt(5, 10), "a short text hid the lines of empty cells it never reaches");
        Assert(LineAt(2, 5) && LineAt(3, 5), "negative control: an empty row has no lines to test");
        return "overflow stops at the next non-empty cell and hides only the lines the text runs across, numbers clip, merges span and hide covered cells and lines, overflow from a hidden column reaches the view";
    }
}
