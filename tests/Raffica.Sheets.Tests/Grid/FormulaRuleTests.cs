using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

/// <summary>Colour rules with a formula: what the engine says about the cells of a view, and what the grid makes of it.</summary>
public sealed class FormulaRuleTests
{
    private const uint Red = 0xFFFF0000;
    private const uint Blue = 0xFF0000FF;

    private static readonly CultureInfo s_german = CultureInfo.GetCultureInfo("de-DE");

    private readonly Workbook _workbook = new();
    private readonly Worksheet _sheet;
    private readonly int _red;
    private readonly int _blue;
    private Calculator? _calculator;

    public FormulaRuleTests()
    {
        _sheet = _workbook.AddSheet("S");
        _red = _workbook.Styles.AddDifferential("<dxf><fill><patternFill><bgColor rgb=\"FFFF0000\"/></patternFill></fill></dxf>");
        _blue = _workbook.Styles.AddDifferential("<dxf><fill><patternFill><bgColor rgb=\"FF0000FF\"/></patternFill></fill></dxf>");
    }

    private Calculator Calculator => _calculator ??= new Calculator(_workbook, new CalcOptions(s_german, () => new DateTime(2026, 12, 30, 12, 0, 0)));

    private static CellRef Cell(string text) => CellRef.TryParse(text, out var cell) ? cell : throw new ArgumentException("Not a cell.", nameof(text));

    private static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("Not a range.", nameof(text));

    private ConditionalRule Rule(string type, string? op, string[] formulas, int priority = 1, bool stop = false, int? dxf = null) =>
        new(type, priority, dxf ?? _red, stop, op, formulas, [], null);

    private ConditionalRule Formula(string formula, int priority = 1, bool stop = false, int? dxf = null) => Rule("expression", null, [formula], priority, stop, dxf);

    private void Add(string ranges, params ConditionalRule[] rules) => _sheet.ConditionalFormats.Add(new ConditionalFormat([.. ranges.Split(' ').Select(Range)], rules));

    private void Numbers(int col, int rows)
    {
        for (var row = 0; row < rows; row++)
        {
            _sheet.SetValue(new CellRef(row, col), CellValue.Num(row + 1));
        }
    }

    private CellStyles Styles() => new(_workbook.Styles, null, s_german);

    private ConditionalRules Rules()
    {
        var rules = new ConditionalRules(GridSheet.Capture(_workbook, _sheet, int.MaxValue), Styles(), new DateOnly(2026, 12, 30));
        rules.Prepare(CancellationToken.None);
        return rules;
    }

    private RuleAsker Asker(ConditionalRules rules, string area) => new(rules.Formulas, Calculator, _sheet, s_german, Range(area), [Range(area)]);

    private RuleAnswers Answers(ConditionalRules rules, string area)
    {
        var asker = Asker(rules, area);
        Assert.True(asker.Run(() => false));
        Assert.Equal(0, Calculator.Failures);
        return asker.Answers();
    }

    /// <summary>The cells of an area that get a colour, row by row.</summary>
    private string Coloured(ConditionalRules rules, RuleAnswers? answers, string area, uint colour = Red)
    {
        var (range, plain) = (Range(area), Styles().Default);
        return string.Join(' ',
            from row in Enumerable.Range(range.First.Row, range.Last.Row - range.First.Row + 1)
            from col in Enumerable.Range(range.First.Col, range.Last.Col - range.First.Col + 1)
            let at = new CellRef(row, col)
            where rules.Apply(plain, at, _sheet.Cells.Get(row, col), out _, answers).Fill == colour
            select at.ToString());
    }

    private string Coloured(string area)
    {
        var rules = Rules();
        return Coloured(rules, Answers(rules, area), area);
    }

    [Fact]
    public void EveryProbedFormulaRuleEqualsExcel()
    {
        var lines = File.ReadAllLines(Path.Combine(TestData.Root, "testdata", "sheets-rules", "formulas.jsonl"));
        using var setup = JsonDocument.Parse(lines[0]);
        var (differences, skipped) = (new List<string>(), new List<string>());
        for (var i = 1; i < lines.Length; i++)
        {
            using var json = JsonDocument.Parse(lines[i]);
            var root = json.RootElement;
            var test = new FormulaRuleTests();
            test.Fill(setup.RootElement);
            var ranges = root.GetProperty("ranges").GetString()!;
            string[] formulas = [.. root.GetProperty("formulas").EnumerateArray().Select(f => f.GetString()!)];
            test.Add(ranges, test.Rule(root.GetProperty("type").GetString()!, root.GetProperty("op").GetString(), formulas));

            // One case is about the last rows of the sheet.
            var area = ranges.Contains("1048576", StringComparison.Ordinal) ? "A1048570:H1048576" : "A1:H12";
            var coloured = test.Coloured(area);

            var rules = test.Rules();
            if (rules.SkippedWith(test.Answers(rules, area)) > 0)
            {
                // What Sheets does not calculate it says, and colours nothing.
                skipped.Add(string.Join(" | ", formulas));
                Assert.Equal("", coloured);
                continue;
            }

            // The text TRUE counts as the logical value in the words of the program; the Excel that answered was German and has WAHR.
            if (coloured != root.GetProperty("expected").GetString() && formulas is not ["\"TRUE\""])
            {
                differences.Add($"line {i + 1}: Excel {root.GetProperty("expected").GetString()}, Sheets {coloured}");
            }
        }

        Assert.True(lines.Length > 250);
        Assert.True(differences.Count == 0, $"{differences.Count} rules differ:\n" + string.Join('\n', differences));

        // Only functions that Sheets does not have.
        Assert.Equal(14, skipped.Count);
        Assert.All(skipped, formula => Assert.Contains(Regex.Matches(formula, "([A-Z]+)\\("), name => FunctionTable.Find(name.Groups[1].Value) is null));
    }

    private void Fill(JsonElement setup)
    {
        foreach (var each in setup.GetProperty("sheets").EnumerateObject())
        {
            var sheet = each.Name == "S" ? _sheet : _workbook.AddSheet(each.Name);
            foreach (var cell in each.Value.EnumerateObject())
            {
                sheet.SetValue(Cell(cell.Name), cell.Value.ValueKind switch
                {
                    JsonValueKind.Number => CellValue.Num(cell.Value.GetDouble()),
                    JsonValueKind.String => CellValue.Str(cell.Value.GetString()!),
                    JsonValueKind.Object => CellValue.Err(cell.Value.GetProperty("error").GetString() == "#N/A" ? CellError.NA : CellError.Div0),
                    var logical => CellValue.Bool(logical == JsonValueKind.True),
                });
            }
        }

        foreach (var name in setup.GetProperty("names").EnumerateObject())
        {
            _workbook.Names.Add(new DefinedName(name.Name, null, name.Value.GetString()!, false, []));
        }
    }

    [Fact]
    public void WithoutAnswersARuleColoursNothingAndHoldsBackThoseBelow()
    {
        Numbers(0, 3);
        Add("A1:A3", Formula("A1>1", priority: 1, stop: true), Rule("cellIs", "greaterThan", ["0"], priority: 2, dxf: _blue));
        var rules = Rules();

        Assert.Equal(("", ""), (Coloured(rules, null, "A1:A3"), Coloured(rules, null, "A1:A3", Blue)));

        var answers = Answers(rules, "A1:A2");

        // The third cell was not asked about.
        Assert.Equal(("A2", "A1"), (Coloured(rules, answers, "A1:A3"), Coloured(rules, answers, "A1:A3", Blue)));
        Assert.Equal(0, rules.SkippedWith(answers));
    }

    [Fact]
    public void AnswersOfOtherRulesMeanNothing()
    {
        Numbers(0, 3);
        Add("A1:A3", Formula("A1>1"));
        var answers = Answers(Rules(), "A1:A3");

        Assert.Equal("", Coloured(Rules(), answers, "A1:A3"));
    }

    [Fact]
    public void ARuleThatReadsWhatWaitsOrIsStaleIsNotKnown()
    {
        Numbers(0, 3);
        _sheet.SetFormula(Cell("B1"), "A1*2");
        _sheet.SetFormula(Cell("B2"), "CELL(\"row\",A1)");
        _sheet.SetFormula(Cell("B3"), "A3*2");
        Assert.True(Calculator.Run(() => false));
        Add("C1:C3", Formula("B1>=2", priority: 1), Rule("cellIs", "lessThan", ["B1"], priority: 2, dxf: _blue));

        // The function is not one of Sheets', so nobody knows what the second cell has.
        Assert.Equal("C1 C3", Coloured("C1:C3"));

        _sheet.SetValue(Cell("A3"), CellValue.Num(0));
        Calculator.CellsChanged(Nth(0), Range("A3:A3"));
        Assert.Equal("C1", Coloured("C1:C3"));

        Assert.True(Calculator.Run(() => false));
        Assert.Equal("C1", Coloured("C1:C3"));
        _sheet.SetValue(Cell("A3"), CellValue.Num(4));
        Calculator.CellsChanged(Nth(0), Range("A3:A3"));
        Assert.True(Calculator.Run(() => false));
        Assert.Equal("C1 C3", Coloured("C1:C3"));
    }

    [Fact]
    public void AMillionRowsAreAskedForTheAreaOnly()
    {
        Numbers(0, 40);
        Add("A1:C1048576", Formula("$A1>$A$20"), Rule("cellIs", "between", ["$A1", "$A1+1"], priority: 2, dxf: _blue));
        var rules = Rules();
        var asker = Asker(rules, "A1:Z30");

        Assert.True(asker.Run(() => false));

        Assert.Equal(2 * 3 * 30, asker.Asked);
        Assert.Equal(string.Join(' ', Enumerable.Range(21, 10).Select(r => $"A{r} B{r} C{r}")), Coloured(rules, asker.Answers(), "A1:C30"));
    }

    [Fact]
    public void MoreAnswersThanAViewHasTimeForAreSaid()
    {
        Numbers(0, 3);
        Add("A1:J30000", Formula("$A1>1", priority: 2, dxf: _blue));
        Add("A1:J30000", Formula("$A1>2", priority: 1));
        Add("A1:A3", Formula("$A1=1", priority: 3));
        var rules = Rules();
        var asker = Asker(rules, "A1:J30000");

        // The second in importance does not fit behind the first any more, the third does.
        Assert.True(asker.Run(() => false));

        Assert.Equal(300_003, asker.Asked);
        Assert.Equal(1, rules.SkippedWith(asker.Answers()));
        Assert.Equal(("A1 A3", ""), (Coloured(rules, asker.Answers(), "A1:A3"), Coloured(rules, asker.Answers(), "A1:A3", Blue)));
    }

    [Fact]
    public void APauseLosesNoAnswer()
    {
        Numbers(0, 20);
        Add("A1:B20", Formula("SUM($A$1:$A1)>50"), Rule("cellIs", "greaterThan", ["$A$5+$A$6"], priority: 2, dxf: _blue));
        var rules = Rules();
        var whole = Answers(rules, "A1:C25");
        var asker = Asker(rules, "A1:C25");
        var (asked, runs) = (0, 1);

        while (!asker.Run(() => ++asked % 7 == 0))
        {
            runs++;
        }

        Assert.True(runs > 3);
        Assert.Equal(Coloured(rules, whole, "A1:B20"), Coloured(rules, asker.Answers(), "A1:B20"));
        Assert.Equal(Coloured(rules, whole, "A1:B20", Blue), Coloured(rules, asker.Answers(), "A1:B20", Blue));
    }

    [Fact]
    public void ARuleOfManyRangesKnowsEachOfItsCells()
    {
        Numbers(0, 60);
        Add(string.Join(' ', Enumerable.Range(0, 20).Select(i => $"A{(i * 3) + 1}:B{(i * 3) + 1}")), Formula("$A1>30"));

        Assert.Equal(string.Join(' ', Enumerable.Range(0, 20).Select(i => (i * 3) + 1).Where(r => r > 30).Select(r => $"A{r} B{r}")), Coloured("A1:C60"));
    }

    [Fact]
    public void NothingIsAppliedWhereNothingIsCalculated()
    {
        Numbers(0, 3);
        Add("A1:A3", Formula("A1>1"));
        var rules = Rules();
        var none = RuleAnswers.NoneOf(rules.Formulas, Range("A1:A3"));

        Assert.Equal((1, ""), (rules.SkippedWith(none), Coloured(rules, none, "A1:A3")));
    }

    [Fact]
    public void AnAnswerIsGivenOnlyWhereItIsKnown()
    {
        Numbers(0, 3);
        _sheet.SetFormula(Cell("B1"), "CELL(\"row\",A1)");
        Assert.True(Calculator.Run(() => false));

        Assert.Equal(CellValue.Num(3), Calculator.EvaluateFrom(Nth(0), Cell("C3"), "A1", Cell("C1")));
        Assert.Equal(CellValue.Num(1), Calculator.EvaluateFrom(Nth(0), Cell("C3"), "$A$1:$A$3", Cell("C1")));
        Assert.Null(Calculator.EvaluateFrom(Nth(0), Cell("C1"), "B1", Cell("C1")));
        Assert.Null(Calculator.EvaluateFrom(Nth(0), Cell("C1"), "CELL(\"row\",A1)", Cell("C1")));
        Assert.Null(Calculator.EvaluateFrom(Nth(0), Cell("C1"), "1+", Cell("C1")));
        Assert.Equal(CellValue.Num(1), Calculator.EvaluateFrom(Nth(0), Cell("C1"), "IF(TRUE,A1,B1)", Cell("C1")));
        Assert.Equal(0, Calculator.Failures);
    }

    [Fact]
    public void AfterAChangeNoFormulaIsKnownBeforeTheFormulasWereRead()
    {
        Numbers(0, 3);
        _sheet.SetFormula(Cell("B1"), "A1*2");
        _sheet.SetResult(Cell("B1"), CellValue.Num(2));
        Assert.Equal(CellValue.Num(2), Calculator.EvaluateFrom(Nth(0), Cell("C1"), "B1", Cell("C1")));

        _sheet.SetValue(Cell("A1"), CellValue.Num(5));
        Calculator.CellsChanged(Nth(0), Range("A1:A1"));

        Assert.False(Calculator.IsPrepared);
        Assert.Null(Calculator.EvaluateFrom(Nth(0), Cell("C1"), "B1", Cell("C1")));
        Assert.Null(Calculator.EvaluateFrom(Nth(0), Cell("C1"), "SUM(B1:B1048576)", Cell("C1")));
        Assert.Equal(CellValue.Num(5), Calculator.EvaluateFrom(Nth(0), Cell("C1"), "A1", Cell("C1")));
        Assert.True(Calculator.Run(() => false));
        Assert.Equal(CellValue.Num(10), Calculator.EvaluateFrom(Nth(0), Cell("C1"), "B1", Cell("C1")));
    }

    [Fact]
    public void AFormulaWithoutAValueMakesTheOthersDoubtfulUntilTheFormulasWereRead()
    {
        // B1 has the value it had from a B2 that was empty.
        _sheet.SetFormula(Cell("B1"), "B2+1");
        _sheet.SetResult(Cell("B1"), CellValue.Num(1));
        _sheet.SetFormula(Cell("B2"), "2+3");
        _sheet.SetValue(Cell("A1"), CellValue.Num(7));

        Assert.Null(Calculator.EvaluateFrom(Nth(0), Cell("C1"), "B2", Cell("C1")));
        Assert.Null(Calculator.EvaluateFrom(Nth(0), Cell("C1"), "B1", Cell("C1")));
        Assert.Equal(CellValue.Num(7), Calculator.EvaluateFrom(Nth(0), Cell("C1"), "A1", Cell("C1")));

        Assert.True(Calculator.Run(() => false));
        Assert.Equal((CellValue.Num(5), CellValue.Num(6)), (Calculator.EvaluateFrom(Nth(0), Cell("C1"), "B2", Cell("C1")), Calculator.EvaluateFrom(Nth(0), Cell("C1"), "B1", Cell("C1"))));
    }

    [Fact]
    public void WhatAnyChangeReachesIsNotKnownBeforeItIsCalculated()
    {
        Numbers(0, 3);
        _sheet.SetFormula(Cell("B1"), "INDIRECT(\"A1\")");
        _sheet.SetFormula(Cell("B2"), "B1+1");
        Assert.True(Calculator.Run(() => false));

        _sheet.SetValue(Cell("A1"), CellValue.Num(5));
        Calculator.CellsChanged(Nth(0), Range("A1:A1"));

        Assert.Null(Calculator.EvaluateFrom(Nth(0), Cell("C1"), "B1", Cell("C1")));
        Assert.Null(Calculator.EvaluateFrom(Nth(0), Cell("C1"), "B2", Cell("C1")));
        Assert.True(Calculator.Run(() => false));
        Assert.Equal(CellValue.Num(6), Calculator.EvaluateFrom(Nth(0), Cell("C1"), "B2", Cell("C1")));
    }

    [Fact]
    public void ACellThatWaitsIsNotComparedWithWhatIsKnown()
    {
        // D1 is there for the engine to be asked, and never changes.
        Numbers(0, 3);
        _sheet.SetValue(Cell("D1"), CellValue.Num(3));
        foreach (var row in new[] { 1, 2, 3 })
        {
            _sheet.SetFormula(Cell($"B{row}"), $"A{row}*2");
        }

        Assert.True(Calculator.Run(() => false));
        Add("B1:B3", Rule("cellIs", "greaterThan", ["$D$1"]));
        Assert.Equal("B2 B3", Coloured("B1:B3"));

        _sheet.SetValue(Cell("A2"), CellValue.Num(1));
        Calculator.CellsChanged(Nth(0), Range("A2:A2"));
        Assert.Equal("B3", Coloured("B1:B3"));
    }

    [Fact]
    public void CellsWithTheSameValueAndOtherAnswersLookDifferent()
    {
        // So many rules that what came out for a value is kept.
        for (var row = 0; row < 6; row++)
        {
            _sheet.SetValue(new CellRef(row, 0), CellValue.Num(1));
        }

        Add("A1:A6", [Formula("ROW()=2"), Formula("ROW()=5", priority: 2, dxf: _blue),
            .. Enumerable.Range(0, 12).Select(i => Rule("cellIs", "greaterThan", [(100 + i).ToString(CultureInfo.InvariantCulture)], priority: 3 + i))]);
        var rules = Rules();
        var answers = Answers(rules, "A1:A6");

        Assert.Equal(("A2", "A5"), (Coloured(rules, answers, "A1:A6"), Coloured(rules, answers, "A1:A6", Blue)));
        Assert.Equal(("", ""), (Coloured(rules, null, "A1:A6"), Coloured(rules, null, "A1:A6", Blue)));
    }
}
