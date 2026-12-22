using System.Diagnostics;
using System.Globalization;
using Engine.Common;

namespace EngineBench;

/// <summary>Where the time of an incremental edit goes, for the optimisation round: the whole Recalculate against the time inside formula evaluation (C# candidate only).</summary>
static class Profile
{
    public static int Run(Func<ISheetEngine> factory, string dataDir)
    {
#if !PROFILE
        Console.Error.WriteLine("profile needs a build with the counters: dotnet build spikes/sheets/engine/EngineBench -c Release -p:SheetsProfile=true");
        return 2;
#else
        var manifest = Manifest.Load(Path.Combine(dataDir, "manifest.json"));
        var input = WorkbookLoader.Read(Path.Combine(dataDir, "formulas.xlsx"));
        using var e = factory();
        if (e is not Engine.CSharp.CSharpEngine cs) { Console.Error.WriteLine("profile is for the csharp engine only"); return 2; }
        e.Load(input);
        e.RecalculateAll();
        foreach (var (name, cell, a, b) in new[] { ("edit-few", manifest.EditFew, CellValue.Num(250), CellValue.Num(100)), ("edit-many", manifest.EditMany, CellValue.Str("other"), CellValue.Str("unknown")) })
        {
            int sheet = input.Sheets.Select((s, i) => (s, i)).First(x => x.s.Name == cell.Sheet).i;
            if (!A1.TryParse(cell.Cell, out int row, out int col)) throw new FormatException(cell.Cell);
            var at = new CellRef(sheet, row, col);
            const int Edits = 40;
            long ticks0 = cs.EvaluateTicks, n0 = cs.Evaluations;
            var sw = new Stopwatch();
            for (int i = 0; i < Edits; i++)
            {
                e.SetValue(at, i % 2 == 0 ? a : b);
                sw.Start();
                e.Recalculate();
                sw.Stop();
            }
            double total = sw.Elapsed.TotalMilliseconds / Edits;
            double eval = (cs.EvaluateTicks - ticks0) * 1000.0 / Stopwatch.Frequency / Edits;
            long evals = (cs.Evaluations - n0) / Edits;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{name}: Recalculate {total:F3} ms per edit; formula evaluation {eval:F3} ms over {evals} formulas ({eval * 1000 / Math.Max(1, evals):F1} us each); dirty marking, ordering and the rest {total - eval:F3} ms"));
        }
        return 0;
#endif
    }
}
