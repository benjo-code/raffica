using System.Globalization;
using System.Text.RegularExpressions;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>Compares the calculation with what Excel gives (testdata/sheets-functions, excel.tsv written by tools/excel-function-probe.ps1).</summary>
public sealed class ExcelFunctionTests
{
    // Their result is another one every day; DateFunctionTests covers them.
    private static readonly string[] s_withoutCases = ["NOW", "TODAY"];

    private static string[] Lines(string name) => File.ReadAllLines(Path.Combine(TestData.Root, "testdata", "sheets-functions", name));

    // The settings of the Excel that answered: German Windows, with the separators of numbers the script sets.
    private static CultureInfo CultureOfExcel()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
        culture.NumberFormat.NumberDecimalSeparator = ".";
        culture.NumberFormat.NumberGroupSeparator = ",";
        culture.DateTimeFormat.DateSeparator = ".";
        culture.DateTimeFormat.TimeSeparator = ":";
        return culture;
    }

    private static CalcBook Book()
    {
        var book = new CalcBook(CultureOfExcel(), "Inputs", "Case");
        foreach (var line in Lines("inputs.tsv"))
        {
            var fields = line.Split('\t');
            if (fields[0] == "hidden")
            {
                var row = int.Parse(fields[1], CultureInfo.InvariantCulture) - 1;
                book.Workbook.Sheets[0].SetRow(row, new RowInfo(null, false, true, null, 0, false, []));
                continue;
            }

            book.Set(fields[0], Input(InEnglish(fields[1])));
        }

        return book;
    }

    // The logical values are asked for as texts in the words of the Excel that answers; Raffica Sheets has the English ones.
    private static string InEnglish(string text) => EnglishR1C1(EnglishCriteria(text))
        .Replace("\"WAHR\"", "\"TRUE\"", StringComparison.OrdinalIgnoreCase)
        .Replace("\"FALSCH\"", "\"FALSE\"", StringComparison.OrdinalIgnoreCase)
        .Replace("'WAHR", "'TRUE", StringComparison.Ordinal);

    // The words of a criterion behind an operator, and the German name of #N/A.
    private static string EnglishCriteria(string text) => Regex.Replace(
            text,
            "\"(<>|<=|>=|=|<|>)(WAHR|FALSCH)\"",
            match => $"\"{match.Groups[1].Value}{(match.Groups[2].Value == "WAHR" ? "TRUE" : "FALSE")}\"",
            RegexOptions.CultureInvariant)
        .Replace("#NV\"", "#N/A\"", StringComparison.Ordinal);

    // The German Excel writes R1C1 references as "Z(2)S(3)"; Raffica Sheets reads "R[2]C[3]".
    private static string EnglishR1C1(string text) => !text.Contains("\",FALSE)", StringComparison.Ordinal)
        ? text
        : Regex.Replace(
            text,
            "(?<=INDIRECT\\(\"(?:[A-Za-z]+!)?)[ZS0-9():]+(?=\")",
            match => match.Value.Replace('Z', 'R').Replace('S', 'C').Replace('(', '[').Replace(')', ']'),
            RegexOptions.CultureInvariant);

    private static object Input(string value)
    {
        if (value.StartsWith('='))
        {
            return value;
        }

        if (value.StartsWith('\''))
        {
            return CellValue.Str(value[1..]);
        }

        if (value is "TRUE" or "FALSE")
        {
            return value == "TRUE";
        }

        if (value.StartsWith('#'))
        {
            return CellValue.Err(Errors.Single(error => error.Value == value).Key);
        }

        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : value;
    }

    private static readonly Dictionary<CellError, string> Errors = new()
    {
        [CellError.Null] = "#NULL!",
        [CellError.Div0] = "#DIV/0!",
        [CellError.Value] = "#VALUE!",
        [CellError.Ref] = "#REF!",
        [CellError.Name] = "#NAME?",
        [CellError.Num] = "#NUM!",
        [CellError.NA] = "#N/A",
        [CellError.Spill] = "#SPILL!",
        [CellError.Calc] = "#CALC!",
    };

    [Fact]
    public void EveryCaseEqualsExcel()
    {
        var book = Book();
        var culture = book.Culture;
        var cases = Lines("cases.tsv");
        var expected = Lines("excel.tsv").Select(line => line.Split('\t')).ToLookup(fields => int.Parse(fields[0], CultureInfo.InvariantCulture));
        var differences = new List<string>();
        var evaluator = book.Evaluator;
        for (var i = 0; i < cases.Length; i++)
        {
            var excel = expected[i + 1].ToList();
            // A line that starts with "=" is a normal formula, the others are array formulas.
            var isArray = !cases[i].StartsWith('=');
            var result = evaluator.Evaluate(Nth(1), default, InEnglish(isArray ? cases[i] : cases[i][1..]), isArray);
            var rows = excel.Count == 0 ? 0 : excel.Max(f => int.Parse(f[1], CultureInfo.InvariantCulture)) + 1;
            var columns = excel.Count == 0 ? 0 : excel.Max(f => int.Parse(f[2], CultureInfo.InvariantCulture)) + 1;
            if ((result.GetLength(0), result.GetLength(1)) != (rows, columns))
            {
                differences.Add($"{i + 1} {cases[i]}: Excel {rows}x{columns}, Sheets {result.GetLength(0)}x{result.GetLength(1)}");
                continue;
            }

            foreach (var fields in excel)
            {
                var value = result[int.Parse(fields[1], CultureInfo.InvariantCulture), int.Parse(fields[2], CultureInfo.InvariantCulture)];
                if (!IsEqual(value, fields[3], fields[4], fields[5], culture))
                {
                    differences.Add($"{i + 1} {cases[i]} [{fields[1]},{fields[2]}]: Excel {fields[3]} {Cut(fields[4])}, Sheets {Described(value)}");
                }
            }
        }

        Assert.Equal(0, evaluator.Failures);
        Assert.True(cases.Length >= 600);
        Assert.True(differences.Count == 0, $"{differences.Count} differences:\n" + string.Join('\n', differences));
    }

    [Fact]
    public void EveryFunctionWithABodyHasAtLeastFiveCases()
    {
        var cases = Lines("cases.tsv");
        var tooFew = FunctionTable.All
            .Where(function => function.Body is not null && !s_withoutCases.Contains(function.Name))
            .Select(function => (function.Name, Count: cases.Count(line => Regex.IsMatch(line, $@"(?<![A-Za-z0-9]){Regex.Escape(function.Name)}\(", RegexOptions.CultureInvariant))))
            .Where(f => f.Count < 5)
            .Select(f => $"{f.Name}: {f.Count}");

        Assert.Empty(tooFew);
        Assert.True(FunctionTable.All.Count(function => function.Body is not null) >= 20);
    }

    [Fact]
    public void EveryFunctionHasABody()
    {
        // LET is no call: the parser makes a node of its own of it.
        Assert.Empty(FunctionTable.All.Where(function => function.Body is null && function.Name != "LET").Select(function => function.Name));
    }

    [Fact]
    public void ExcelWasAskedForEveryCase()
    {
        var asked = Lines("excel.tsv").Select(line => int.Parse(line[..line.IndexOf('\t', StringComparison.Ordinal)], CultureInfo.InvariantCulture)).Distinct();

        Assert.Equal(Enumerable.Range(1, Lines("cases.tsv").Length), asked);
    }

    private static bool IsEqual(CellValue value, string kind, string excel, string shown, CultureInfo culture)
    {
        var context = new FormatContext(false, culture);
        switch (value.Kind)
        {
            case CellKind.Number:
                return kind == "number"
                    && ExcelNumbers.Compare(value.Number, double.Parse(excel, NumberStyles.Float, CultureInfo.InvariantCulture)) == 0
                    && NumberFormat.General.Format(value, context).Text == shown;
            case CellKind.Text:
                return kind == "text" && value.Text == excel;
            case CellKind.Bool:
                return kind == "bool" && excel == (value.Number != 0 ? "TRUE" : "FALSE");
            case CellKind.Error:
                return kind == "error" && excel == Errors[value.Error];
            default:
                return false;
        }
    }

    private static string Cut(string text) => text.Length > 40 ? text[..40] + "... (" + text.Length.ToString(CultureInfo.InvariantCulture) + ")" : text;

    private static string Described(CellValue value) => value.Kind switch
    {
        CellKind.Number => "number " + value.Number.ToString("R", CultureInfo.InvariantCulture),
        CellKind.Text => "text " + Cut(value.Text!),
        CellKind.Bool => "bool " + (value.Number != 0),
        CellKind.Error => "error " + Errors[value.Error],
        _ => "empty",
    };
}
