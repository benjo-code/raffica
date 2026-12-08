using System.Diagnostics;
using System.Text;
using WeCantSpell.Hunspell;

// Throwaway spike (M4.6c): can WeCantSpell.Hunspell carry spelling on Native AOT?
// Usage: spell-spike <dictionary folder with en_US.*, en_GB.*, de_DE_frami.*> [runs]
// The dictionaries are read from the folder; nothing of them lives in the repository.

if (args.Length < 1) { Console.Error.WriteLine("usage: spell-spike <dir> [runs]"); return 2; }
string dir = args[0];
int runs = args.Length > 1 ? int.Parse(args[1]) : 15;
bool failed = false;

var languages = new (string Name, string File, (string Word, bool Ok)[] Known, (string Wrong, string Expect)[] Fixes)[]
{
    ("en_US", "en_US", [("color", true), ("colour", false), ("honor", true), ("honour", false), ("receive", true), ("recieve", false), ("don’t", true), ("don't", true)],
        [("recieve", "receive"), ("wierd", "weird")]),
    ("en_GB", "en_GB", [("colour", true), ("color", false), ("honour", true), ("honor", false), ("organisation", true), ("recieve", false), ("don’t", true)],
        [("recieve", "receive"), ("colur", "colour")]),
    ("de_DE_frami", "de_DE_frami", [("Hauptstadt", true), ("Hauptstat", false), ("Bundesregierung", true), ("Bundesregirung", false), ("Straße", true), ("Größe", true), ("Strasse", false), ("Übung", true)],
        [("Hauptstat", "Hauptstadt"), ("Bundesregirung", "Bundesregierung")]),
};

Console.WriteLine($"runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, dynamic code: {System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported}");
Console.WriteLine("CodePagesEncodingProvider: never registered by this program");
Console.WriteLine($"{"lang",-12} {"set",-10} {"load ms",8} {"ws MiB",7} {"+ws MiB",7} {"chk5% med",9} {"p95",7} {"allok med",9} {"stress med",10} {"sugg med",9} {"sugg p95",9} {"sugg max",9}");

foreach (var lang in languages)
{
    string dic = Path.Combine(dir, lang.File + ".dic"), aff = Path.Combine(dir, lang.File + ".aff");
    string set = "?";
    foreach (var line in File.ReadLines(aff, Encoding.Latin1)) { if (line.StartsWith("SET ", StringComparison.Ordinal)) { set = line[4..].Trim(); break; } }

    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    double before = Process.GetCurrentProcess().WorkingSet64 / 1048576.0;
    var sw = Stopwatch.StartNew();
    WordList list;
    using (var d = File.OpenRead(dic))
    using (var a = File.OpenRead(aff))
        list = WordList.CreateFromStreams(d, a);
    sw.Stop();
    double loadMs = sw.Elapsed.TotalMilliseconds;
    double after = Process.GetCurrentProcess().WorkingSet64 / 1048576.0;

    // Known words.
    foreach (var (word, ok) in lang.Known)
    {
        if (list.Check(word) != ok) { Console.WriteLine($"  FAIL {lang.Name}: Check of a known {(ok ? "right" : "wrong")} word answered the other way ({word})"); failed = true; }
    }
    foreach (var (wrong, expect) in lang.Fixes)
    {
        if (!list.Suggest(wrong).Contains(expect)) { Console.WriteLine($"  FAIL {lang.Name}: suggestion {expect} missing for {wrong}"); failed = true; }
    }

    // Word lists from the dictionary's own stems, deterministic (xorshift, seed 4242).
    var stems = new List<string>();
    var enc = set.StartsWith("UTF", StringComparison.OrdinalIgnoreCase) ? Encoding.UTF8 : Encoding.Latin1;
    bool first = true;
    foreach (var line in File.ReadLines(dic, enc))
    {
        if (first) { first = false; continue; }
        int slash = line.IndexOf('/'); var stem = slash >= 0 ? line[..slash] : line;
        stem = stem.Trim();
        if (stem.Length >= 4 && stem.All(char.IsLetter)) stems.Add(stem);
    }
    ulong s = 4242;
    ulong Next() { s ^= s << 13; s ^= s >> 7; s ^= s << 17; return s; }
    var right = new List<string>();
    for (int i = 0; i < 4000; i++) right.Add(stems[(int)(Next() % (ulong)stems.Count)]);
    var wrongWords = new List<string>();
    while (wrongWords.Count < 3000)
    {
        var w = stems[(int)(Next() % (ulong)stems.Count)];
        if (w.Length < 5) continue;
        int p = 1 + (int)(Next() % (ulong)(w.Length - 2));
        string m = (Next() % 3) switch
        {
            0 => w.Remove(p, 1),
            1 => w[..p] + w[p + 1] + w[p] + w[(p + 2)..],
            _ => w[..p] + (char)('a' + (int)(Next() % 26)) + w[(p + 1)..],
        };
        if (!list.Check(m)) wrongWords.Add(m);
    }
    for (int i = 4000; i < 7000; i++) right.Add(stems[(int)(Next() % (ulong)stems.Count)]);
    var checkSet = right.Take(6650).Concat(wrongWords.Take(350)).ToArray(); // 7000, 5 percent wrong (typical text)
    var allRight = right.Take(7000).ToArray();
    var stress = right.Take(4000).Concat(wrongWords).ToArray(); // 7000, 43 percent wrong (worst case)
    var suggestSet = wrongWords.Take(300).ToArray();

    int hits = 0;
    for (int i = 0; i < 3; i++) foreach (var w in checkSet) if (list.Check(w)) hits++;
    List<double> Time(string[] set)
    {
        var l = new List<double>();
        for (int r = 0; r < runs; r++) { sw.Restart(); foreach (var w in set) if (list.Check(w)) hits++; sw.Stop(); l.Add(sw.Elapsed.TotalMilliseconds); }
        l.Sort(); return l;
    }
    var runsMs = Time(checkSet); var rightMs = Time(allRight); var stressMs = Time(stress);
    var sugg = new List<double>(); int answered = 0;
    foreach (var w in suggestSet.Take(10)) _ = list.Suggest(w).Count(); // warm up
    foreach (var w in suggestSet)
    {
        sw.Restart();
        int n = list.Suggest(w).Count();
        sw.Stop(); sugg.Add(sw.Elapsed.TotalMilliseconds); if (n > 0) answered++;
    }
    sugg.Sort();
    if (answered < suggestSet.Length) { Console.WriteLine($"  FAIL {lang.Name}: {suggestSet.Length - answered} of {suggestSet.Length} misspelled words got no suggestion"); failed = true; }
    double P(List<double> l, double q) => l[Math.Min(l.Count - 1, (int)Math.Ceiling(q * l.Count) - 1)];
    Console.WriteLine($"{lang.Name,-12} {set,-10} {loadMs,8:F0} {after,7:F0} {after - before,7:F0} {P(runsMs, .5),9:F2} {P(runsMs, .95),7:F2} {P(rightMs, .5),9:F2} {P(stressMs, .5),10:F2} {P(sugg, .5),9:F2} {P(sugg, .95),9:F2} {sugg[^1],9:F2}  (checks {checkSet.Length}, suggests {suggestSet.Length} answered {answered}, hits {hits % 1000000 >= 0})");
}
Console.WriteLine(failed ? "RESULT: wrong answers" : "RESULT: all known answers right");
return failed ? 1 : 0;
