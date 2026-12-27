using System.Globalization;
using System.Text;
using Raffica.Sheets.Engine.Formulas;

namespace SheetsCorpus;

/// <summary><c>functions</c>: the list of the functions of the engine (Docs/sheets-functions.md), with how many cases of each Excel has answered.</summary>
internal static class FunctionsCommand
{
    private static readonly string s_cases = Path.Combine("testdata", "sheets-functions", "cases.tsv");

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (!Options.TryParse(args, ["--out", "--cases"], [], 0, out var options, out var problem) || options.Value("--out") is not { } path)
        {
            return Program.Fail(error, problem ?? "functions needs --out");
        }

        var cases = options.Value("--cases") ?? s_cases;
        if (!File.Exists(cases))
        {
            return Program.Fail(error, "the file of the cases is missing (--cases)");
        }

        File.WriteAllText(path, Build(File.ReadLines(cases)));
        output.WriteLine("sheets-corpus functions: written");
        return 0;
    }

    private static string Build(IEnumerable<string> cases)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in cases)
        {
            // A "=" in front makes a case a normal formula.
            foreach (var name in FunctionNames.Of(line.StartsWith('=') ? line[1..] : line) ?? [])
            {
                counts[name] = counts.GetValueOrDefault(name) + 1;
            }
        }

        var text = new StringBuilder()
            .Append("# Functions of Raffica Sheets\n\n")
            .Append("Generated, not edited by hand: `dotnet run --project bench/sheets-corpus -c Release -- functions --out Docs/sheets-functions.md`.\n\n")
            .Append("A volatile function is calculated again after every change. \"Excel cases\" is the number of formulas in `testdata/sheets-functions/cases.tsv` that name the function and are compared with Excel's answer.\n\n")
            .Append(CultureInfo.InvariantCulture, $"{FunctionTable.All.Count} functions.\n\n")
            .Append("| Function | Arguments | Volatile | Excel cases |\n| --- | --- | --- | --- |\n");
        foreach (var function in FunctionTable.All.OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            var volatility = function.IsVolatile ? "yes" : "no";
            text.Append(CultureInfo.InvariantCulture, $"| {function.Name} | {Arguments(function)} | {volatility} | {counts.GetValueOrDefault(function.Name)} |\n");
        }

        return text.ToString();
    }

    private static string Arguments(FunctionInfo function)
    {
        var (min, max) = (function.MinArguments, function.MaxArguments);
        if (min == max)
        {
            return min.ToString(CultureInfo.InvariantCulture);
        }

        var taken = Enumerable.Range(min, max - min + 1).Where(count => FunctionTable.Takes(function, count)).ToList();
        if (taken.Count == max - min + 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{min} to {max}");
        }

        return taken.Zip(taken.Skip(1), (a, b) => b - a).All(step => step == 2)
            ? string.Create(CultureInfo.InvariantCulture, $"{min} to {taken[^1]}, in steps of 2")
            : string.Join(", ", taken.Take(4).Select(count => count.ToString(CultureInfo.InvariantCulture))) + string.Create(CultureInfo.InvariantCulture, $", … {taken[^1]}");
    }
}
