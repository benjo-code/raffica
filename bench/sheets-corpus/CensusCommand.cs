using System.Globalization;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;

namespace SheetsCorpus;

/// <summary>
/// <c>census</c>: which functions the workbooks below a folder use, in cells, defined names, colour rules and validations. A line is <c>function,files,formulas</c>.
/// The output holds only names of <see cref="ExcelFunctions"/> and counts: any other name counts as <c>other</c>, a file or formula that cannot be read as
/// <c>unreadable</c>, and <c>total</c> counts the files read and their formulas.
/// </summary>
internal static class CensusCommand
{
    private const string Other = "other";

    private static readonly EnumerationOptions s_walk = new() { RecurseSubdirectories = true, IgnoreInaccessible = true };

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (!Options.TryParse(args, ["--root"], [], 0, out var options, out var problem) || options.Value("--root") is not { } root)
        {
            return Program.Fail(error, problem ?? "census needs --root");
        }

        if (!Directory.Exists(root))
        {
            return Program.Fail(error, "the folder of --root is missing");
        }

        var census = new Census();
        foreach (var path in Directory.EnumerateFiles(root, "*", s_walk))
        {
            if (Path.GetExtension(path).ToLowerInvariant() is ".xlsx" or ".xlsm")
            {
                census.Add(path);
            }
        }

        census.Write(output);
        return 0;
    }

    private sealed class Census
    {
        private readonly Dictionary<string, (int Files, long Formulas)> _functions = new(StringComparer.Ordinal);
        private int _files;
        private int _unreadableFiles;
        private long _formulas;
        private long _unreadableFormulas;

        public void Add(string path)
        {
            // Counted by itself first: a file that fails half way counts as unreadable and nothing else.
            var file = new Dictionary<string, long>(StringComparer.Ordinal);
            long formulas = 0, unreadable = 0;
            try
            {
                using var xlsx = XlsxFile.Open(path);
                xlsx.ReadAll();
                foreach (var (formula, times) in FormulasOf(xlsx.Workbook))
                {
                    formulas += times;
                    if (FunctionNames.Of(formula) is not { } names)
                    {
                        unreadable += times;
                        continue;
                    }

                    // The name of the list is printed, never that of the file.
                    foreach (var name in names.Select(n => ExcelFunctions.Names.TryGetValue(n, out var known) ? known : Other).Distinct(StringComparer.Ordinal))
                    {
                        file[name] = file.GetValueOrDefault(name) + times;
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _unreadableFiles++;
                return;
            }

            _files++;
            _formulas += formulas;
            _unreadableFormulas += unreadable;
            foreach (var (name, count) in file)
            {
                var (files, total) = _functions.GetValueOrDefault(name);
                _functions[name] = (files + 1, total + count);
            }
        }

        public void Write(TextWriter output)
        {
            output.WriteLine("function,files,formulas");
            foreach (var (name, count) in _functions.OrderBy(f => f.Key == Other).ThenByDescending(f => f.Value.Formulas).ThenBy(f => f.Key, StringComparer.Ordinal))
            {
                Line(name, count.Files, count.Formulas);
            }

            Line("unreadable", _unreadableFiles, _unreadableFormulas);
            Line("total", _files, _formulas);

            void Line(string name, int files, long formulas) => output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{name},{files},{formulas}"));
        }
    }

    /// <summary>Every formula and how many cells or places have it: a shared formula counts once for each of its cells.</summary>
    private static IEnumerable<(string Formula, int Times)> FormulasOf(Workbook workbook)
    {
        foreach (var sheet in workbook.Sheets.Where(s => s.IsLoaded))
        {
            var cells = new int[sheet.Formulas.Count];
            foreach (var cell in sheet.Cells.CellsInRowOrder())
            {
                if (sheet.Cells.Formula(cell.Row, cell.Col) is >= 0 and var id)
                {
                    cells[id]++;
                }
            }

            for (var id = 0; id < cells.Length; id++)
            {
                if (cells[id] > 0 && sheet.Formulas[id] is { Kind: not FormulaKind.DataTable } formula)
                {
                    yield return (formula.Text, cells[id]);
                }
            }

            foreach (var formula in sheet.ConditionalFormats.SelectMany(f => f.Rules).SelectMany(r => r.Formulas))
            {
                yield return (formula, 1);
            }

            foreach (var validation in sheet.Validations)
            {
                if (validation.Formula1 is { } first)
                {
                    yield return (first, 1);
                }

                if (validation.Formula2 is { } second)
                {
                    yield return (second, 1);
                }
            }
        }

        foreach (var name in workbook.Names)
        {
            yield return (name.Formula, 1);
        }
    }
}
