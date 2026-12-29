using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

[Collection(WallClockGroup.Name)]
public sealed class ConditionalRulesTests
{
    private const uint Red = 0xFFFF0000;
    private const uint Blue = 0xFF0000FF;

    /// <summary>A Thursday.</summary>
    private static readonly DateOnly s_today = new(2026, 12, 24);
    private static readonly CultureInfo s_english = CultureInfo.GetCultureInfo("en-US");

    private readonly Workbook _workbook = new();
    private readonly Worksheet _sheet;
    private readonly int _red;
    private readonly int _blueBold;
    private readonly int _italic;

    public ConditionalRulesTests()
    {
        _sheet = _workbook.AddSheet("S");
        _red = _workbook.Styles.AddDifferential("<dxf><fill><patternFill><bgColor rgb=\"FFFF0000\"/></patternFill></fill></dxf>");
        _blueBold = _workbook.Styles.AddDifferential("<dxf><font><b/></font><fill><patternFill><bgColor rgb=\"FF0000FF\"/></patternFill></fill></dxf>");
        _italic = _workbook.Styles.AddDifferential("<dxf><font><i/></font></dxf>");
    }

    private static CellRef Cell(string text) => CellRef.TryParse(text, out var cell) ? cell : throw new ArgumentException("Not a cell.", nameof(text));

    private static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("Not a range.", nameof(text));

    /// <summary>A rule; <paramref name="attributes"/> is "name=value" with spaces between.</summary>
    private ConditionalRule Rule(string type, string? op = null, string[]? formulas = null, string attributes = "", int priority = 1, int? dxf = null, bool stop = false) => new(
        type,
        priority,
        dxf ?? _red,
        stop,
        op,
        formulas ?? [],
        [.. attributes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(a => a.Split('=')).Select(a => new RawAttr("", a[0], "", a[1]))],
        null);

    private void Add(string ranges, params ConditionalRule[] rules) => _sheet.ConditionalFormats.Add(new ConditionalFormat([.. ranges.Split(' ').Select(Range)], rules));

    private void Set(string at, CellValue value) => _sheet.SetValue(Cell(at), value);

    private void SetColumn(IEnumerable<CellValue> values)
    {
        var row = 0;
        foreach (var value in values)
        {
            if (value.Kind != CellKind.Empty)
            {
                _sheet.SetValue(new CellRef(row, 0), value);
            }

            row++;
        }
    }

    private ConditionalRules Rules(bool prepared = true, int loaded = int.MaxValue, CultureInfo? culture = null, DateOnly? today = null)
    {
        var rules = new ConditionalRules(
            GridSheet.Capture(_workbook, _sheet, loaded),
            new CellStyles(_workbook.Styles, null, culture ?? s_english),
            today ?? s_today);
        if (prepared)
        {
            rules.Prepare(CancellationToken.None);
        }

        return rules;
    }

    private CellLook Look(ConditionalRules rules, string at)
    {
        var look = rules.Apply(new CellStyles(_workbook.Styles, null, s_english).Default, Cell(at), _sheet.Cells.Get(Cell(at).Row, Cell(at).Col), out var decoration);
        Assert.Null(decoration);
        return look;
    }

    private uint? Fill(ConditionalRules rules, string at) => Look(rules, at).Fill;

    /// <summary>The cells of the first column that are coloured, as a line of x and dots.</summary>
    private string Coloured(ConditionalRules rules, int rows) =>
        string.Concat(Enumerable.Range(1, rows).Select(r => Fill(rules, "A" + r.ToString(CultureInfo.InvariantCulture)) is null ? '.' : 'x'));

    /// <summary>A value of a test: a number, a text, a logical value, null, or an error written as "#N/A".</summary>
    private static CellValue Value(object? value) => value switch
    {
        null => default,
        bool logical => CellValue.Bool(logical),
        "#N/A" => CellValue.Err(CellError.NA),
        string text => CellValue.Str(text),
        _ => CellValue.Num(Convert.ToDouble(value, CultureInfo.InvariantCulture)),
    };

    [Theory]
    [InlineData("equal", "5", 5, 6)]
    [InlineData("equal", "0", null, 1)]
    [InlineData("equal", "50%", .5, 50)]
    [InlineData("equal", "0.3", .1 + .2, .31)]
    [InlineData("equal", "\"Abc\"", "aBC", "abcd")]
    [InlineData("equal", "\"say \"\"a\"\"\"", "say \"a\"", "say a")]
    [InlineData("equal", "TRUE", true, 1)]
    [InlineData("equal", "FALSE", false, "FALSE")]
    [InlineData("notEqual", "5", "5", 5)]
    [InlineData("notEqual", "5", 6, "#N/A")]
    [InlineData("greaterThan", "-5", -4.5, -5)]
    [InlineData("greaterThan", "5", "a", 5)]
    [InlineData("greaterThanOrEqual", "5", 5, 4)]
    [InlineData("lessThan", "5", 4, 5)]
    [InlineData("lessThan", "\"b\"", "-a", "b")]
    [InlineData("lessThanOrEqual", "5", 5, 6)]
    public void AComparisonColoursWhatMatches(string op, string operand, object? match, object? other)
    {
        Set("A1", Value(match));
        Set("A2", Value(other));
        Add("A1:A2", Rule("cellIs", op, [operand]));

        var rules = Rules(prepared: false);

        Assert.Equal((Red, null, 0), (Fill(rules, "A1"), Fill(rules, "A2"), rules.SkippedRules));
    }

    [Theory]
    [InlineData("between", "1", "10", 10, 11)]
    [InlineData("between", "10", "1", 1, 0)]
    [InlineData("between", "\"a\"", "\"c\"", "B", "d")]
    [InlineData("notBetween", "1", "10", 11, 1)]
    [InlineData("notBetween", "1", "10", null, "#N/A")]
    public void ARangeOfTwoConstantsColoursWhatMatches(string op, string first, string second, object? match, object? other)
    {
        Set("A1", Value(match));
        Set("A2", Value(other));
        Add("A1:A2", Rule("cellIs", op, [first, second]));

        var rules = Rules(prepared: false);

        Assert.Equal((Red, null, 0), (Fill(rules, "A1"), Fill(rules, "A2"), rules.SkippedRules));
    }

    [Theory]
    [InlineData("containsText", "NOT(ISERROR(SEARCH(\"bc\",A1)))", "aBCd", "acb")]
    [InlineData("containsText", "NOT(ISERROR(SEARCH(\"b?d\",A1)))", "abcd", "abd")]
    [InlineData("containsText", "NOT(ISERROR(SEARCH(\"0.5\",A1)))", 10.5, 105)]
    [InlineData("containsText", "NOT(ISERROR(SEARCH(\"RU\",A1)))", true, false)]
    [InlineData("notContainsText", "ISERROR(SEARCH(\"bc\",A1))", null, "abc")]
    [InlineData("notContainsText", "ISERROR(SEARCH(\"bc\",A1))", "#N/A", "bc")]
    [InlineData("beginsWith", "LEFT(A1,LEN(\"ab\"))=\"ab\"", "ABc", "cab")]
    [InlineData("beginsWith", "LEFT(A1,2)=\"ab\"", "ABc", "#N/A")]
    [InlineData("endsWith", "RIGHT(A1,LEN(\"ab\"))=\"ab\"", "cAB", "abc")]
    [InlineData("endsWith", "RIGHT(A1, 3) = \"a b\"", "xa b", "xab")]
    [InlineData("endsWith", "RIGHT(A1,2)=\"b\"", "b", "ab")]
    [InlineData("containsBlanks", "LEN(TRIM(A1))=0", "  ", "a")]
    [InlineData("containsBlanks", "LEN(TRIM(A1))=0", null, "#N/A")]
    [InlineData("notContainsBlanks", "LEN(TRIM(A1))>0", 0, " ")]
    [InlineData("notContainsBlanks", "LEN(TRIM(A1))>0", "#N/A", null)]
    [InlineData("containsErrors", "ISERROR(A1)", "#N/A", "N/A")]
    [InlineData("notContainsErrors", "NOT(ISERROR(A1))", null, "#N/A")]
    public void ARuleAboutATextColoursWhatMatches(string type, string formula, object? match, object? other)
    {
        Set("A1", Value(match));
        Set("A2", Value(other));
        Add("A1:A2", Rule(type, null, [formula]));

        var rules = Rules(prepared: false);

        Assert.Equal((Red, null, 0), (Fill(rules, "A1"), Fill(rules, "A2"), rules.SkippedRules));
    }

    [Theory]
    [InlineData("today", "2026-12-24", "2026-12-24", false)]
    [InlineData("yesterday", "2026-12-23", "2026-12-23", false)]
    [InlineData("tomorrow", "2026-12-25", "2026-12-25", true)]
    [InlineData("last7Days", "2026-12-18", "2026-12-24", false)]
    [InlineData("lastWeek", "2026-12-13", "2026-12-19", false)]
    [InlineData("thisWeek", "2026-12-20", "2026-12-26", true)]
    [InlineData("nextWeek", "2026-12-27", "2027-01-02", false)]
    [InlineData("lastMonth", "2026-11-01", "2026-11-30", false)]
    [InlineData("thisMonth", "2026-12-01", "2026-12-31", false)]
    [InlineData("nextMonth", "2027-01-01", "2027-01-31", true)]
    public void ATimePeriodColoursItsDays(string period, string first, string last, bool date1904)
    {
        _workbook.Date1904 = date1904;
        var epoch = date1904 ? new DateOnly(1904, 1, 1) : new DateOnly(1899, 12, 30);
        var (from, to) = (Serial(first), Serial(last));
        SetColumn([CellValue.Num(from - 0.01), CellValue.Num(from), CellValue.Num(to + 0.99), CellValue.Num(to + 1), CellValue.Str(first), default, CellValue.Err(CellError.NA)]);
        Add("A1:A7", Rule("timePeriod", attributes: "timePeriod=" + period));

        Assert.Equal(".xx.x..", Coloured(Rules(prepared: false), 7));

        int Serial(string date) => DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture).DayNumber - epoch.DayNumber;
    }

    [Theory]
    [InlineData("duplicateValues", "", "x.xxx...")]
    [InlineData("uniqueValues", "", ".x...xx.")]
    [InlineData("top10", "rank=1", "x..x....")]
    [InlineData("top10", "rank=1 bottom=1", ".x......")]
    [InlineData("top10", "rank=70 percent=1", "x..x....")]
    [InlineData("top10", "rank=100 percent=1", "xx.x....")]
    [InlineData("aboveAverage", "", "x..x....")]
    [InlineData("aboveAverage", "aboveAverage=0", ".x......")]
    [InlineData("aboveAverage", "aboveAverage=0 stdDev=1", ".x......")]
    [InlineData("aboveAverage", "stdDev=1", "........")]
    public void ARuleAboutAllValuesColoursWhatMatches(string type, string attributes, string expected)
    {
        SetColumn([CellValue.Num(7), CellValue.Num(1), CellValue.Str("a"), CellValue.Num(7), CellValue.Str("A"), CellValue.Str("b"), CellValue.Bool(true), default]);
        Add("A1:A8", Rule(type, attributes: attributes));

        var rules = Rules();

        Assert.Equal((expected, 0), (Coloured(rules, 8), rules.SkippedRules));
    }

    [Fact]
    public void EveryProbedRuleEqualsExcel()
    {
        // The settings of the Excel that answered; the short date is written out because the language data of .NET differs between the systems.
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
        culture.DateTimeFormat.ShortDatePattern = "dd.MM.yyyy";
        var lines = File.ReadAllLines(Path.Combine(TestData.Root, "testdata", "sheets-rules", "excel.jsonl"));
        var differences = new List<string>();
        for (var i = 0; i < lines.Length; i++)
        {
            using var json = JsonDocument.Parse(lines[i]);
            var root = json.RootElement;
            var test = new ConditionalRulesTests();
            CellValue[] values = [.. root.GetProperty("values").EnumerateArray().Select(ProbedValue)];
            test.SetColumn(values);
            test.Add(
                "A1:A" + values.Length.ToString(CultureInfo.InvariantCulture),
                test.Rule(root.GetProperty("type").GetString()!, root.GetProperty("op").GetString(), [.. root.GetProperty("formulas").EnumerateArray().Select(f => f.GetString()!)]) with
                {
                    OtherAttributes = [.. root.GetProperty("attributes").EnumerateObject().Select(a => new RawAttr("", a.Name, "", a.Value.GetString()!))],
                });

            var rules = test.Rules(culture: culture);
            var expected = root.GetProperty("expected").GetString()!;

            var coloured = test.Coloured(rules, values.Length);
            if (Regex.IsMatch(lines[i], "SEARCH|LEFT|RIGHT"))
            {
                // A German Excel looks for the text in WAHR and FALSCH.
                (coloured, expected) = (WithoutLogical(coloured), WithoutLogical(expected));
            }

            // What Sheets does not calculate it says, and colours nothing.
            if (coloured != (rules.SkippedRules > 0 ? new string('.', expected.Length) : expected))
            {
                differences.Add($"line {i + 1}: Excel {expected}, Sheets {coloured}");
            }

            // Constant formulas (TRUE, FALSE), an operand in brackets, an error as an operand and a time period without a name.
            if (rules.SkippedRules > 0 && !Regex.IsMatch(lines[i], "\"formulas\": \\[\"(TRUE|FALSE|\\(5\\)|#N/A)\"\\]|\"timePeriod\", \"op\": null, \"attributes\": {}"))
            {
                differences.Add($"line {i + 1}: skipped");
            }

            string WithoutLogical(string cells) => string.Concat(cells.Where((_, c) => values[c].Kind != CellKind.Bool));
        }

        Assert.True(lines.Length >= 380);
        Assert.True(differences.Count == 0, $"{differences.Count} of {lines.Length} rules differ:\n" + string.Join('\n', differences));
    }

    private static CellValue ProbedValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number => CellValue.Num(value.GetDouble()),
        JsonValueKind.String => CellValue.Str(value.GetString()!),
        JsonValueKind.True => CellValue.Bool(true),
        JsonValueKind.False => CellValue.Bool(false),
        JsonValueKind.Object => CellValue.Err(value.GetProperty("error").GetString() == "#REF!" ? CellError.Ref : CellError.NA),
        _ => default,
    };

    [Fact]
    public void PriorityDecidesAndStopIfTrueEnds()
    {
        Set("A1", CellValue.Num(1));
        Set("B1", CellValue.Num(1));
        Set("C1", CellValue.Num(1));
        string[] one = ["1"];
        Add("A1", Rule("cellIs", "equal", one, priority: 3, dxf: _blueBold), Rule("cellIs", "equal", one, priority: 2));
        Add("A1", Rule("cellIs", "equal", one, priority: 9, dxf: _italic));
        Add("B1", Rule("cellIs", "equal", one, priority: 1, stop: true) with { DxfId = null }, Rule("cellIs", "equal", one, priority: 2));
        Add("C1", Rule("cellIs", "equal", ["2"], priority: 1, stop: true), Rule("cellIs", "equal", one, priority: 4, dxf: _blueBold), Rule("cellIs", "equal", one, priority: 4));

        var rules = Rules();

        // Each property goes by the first rule that says something about it.
        var look = Look(rules, "A1");
        Assert.Equal((Red, true, true), (look.Fill, look.Font.Bold, look.Font.Italic));
        Assert.Null(Fill(rules, "B1"));

        // A rule that does not hold stops nothing, and the order of the file decides between equal priorities.
        Assert.Equal(Blue, Fill(rules, "C1"));
    }

    [Fact]
    public void ACopyOfARuleKeepsItsPlaceInTheOrder()
    {
        Set("B1", CellValue.Num(1));
        Add("A1", Rule("cellIs", "equal", ["1"], priority: 1));
        Add("B1", Rule("cellIs", "equal", ["1"], priority: 3), Rule("cellIs", "equal", ["1"], priority: 2, dxf: _blueBold));

        Assert.Equal(Blue, Fill(Rules(), "B1"));
    }

    [Theory]
    [InlineData("expression", null, "A1>1")]
    [InlineData("colorScale", null, null)]
    [InlineData("noSuchType", null, null)]
    [InlineData("cellIs", "equal", "\"a\"&\"b\"")]
    [InlineData("cellIs", "equal", "1+1")]
    [InlineData("cellIs", "equal", "Limit")]
    [InlineData("cellIs", "noSuchOperator", "1")]
    [InlineData("cellIs", "between", "1")]
    [InlineData("containsText", "containsText", "NOT(ISERROR(SEARCH($C$1,A1)))")]
    [InlineData("containsText", "containsText", "NOT(ISERROR(SEARCH(\"a\",B1)))")]
    [InlineData("beginsWith", "beginsWith", "LEFT(A1,LEN(\"a\"))=\"a\"&\"\"")]
    [InlineData("timePeriod", null, null)]
    public void AFormulaRuleIsSkippedAndCounted(string type, string? op, string? formula)
    {
        Set("A1", CellValue.Num(1));
        Set("A2", CellValue.Str("a"));
        Add("A1:A2", Rule(type, op, formula is null ? null : [formula]), Rule("cellIs", "equal", ["1"], priority: 2));

        var rules = Rules();

        Assert.Equal((Red, null, 1), (Fill(rules, "A1"), Fill(rules, "A2"), rules.SkippedRules));
    }

    [Fact]
    public void ACellReferenceOperandIsSkipped()
    {
        Set("A1", CellValue.Num(1));
        Add("A1:A2", Rule("cellIs", "equal", ["$A$1"]));

        var rules = Rules();

        Assert.Equal((null, 1), (Fill(rules, "A1"), rules.SkippedRules));
    }

    [Fact]
    public void TheFormulaIsWrittenForTheFirstCellOfAllRanges()
    {
        Set("A1", CellValue.Str("a"));
        Set("C5", CellValue.Str("a"));
        Add("C5:C6 A1:A2", Rule("containsText", "containsText", ["NOT(ISERROR(SEARCH(\"a\",A1)))"]));
        Add("E5", Rule("containsText", "containsText", ["NOT(ISERROR(SEARCH(\"a\",$E$5)))"]));
        Add("G5:G6", Rule("containsText", "containsText", ["NOT(ISERROR(SEARCH(\"a\",$G$5)))"]));

        var rules = Rules();

        Assert.Equal((Red, Red, null), (Fill(rules, "A1"), Fill(rules, "C5"), Fill(rules, "C6")));

        // A fixed cell is the own one only where there is no other.
        Assert.Equal(1, rules.SkippedRules);
    }

    [Theory]
    [InlineData("duplicateValues", "")]
    [InlineData("top10", "rank=1")]
    [InlineData("aboveAverage", "equalAverage=1")]
    public void DuplicatesColourNothingBeforeTheSheetIsComplete(string type, string attributes)
    {
        SetColumn([CellValue.Num(1), CellValue.Num(1)]);
        Add("A1:A2", Rule(type, attributes: attributes));

        Assert.Equal("..", Coloured(Rules(loaded: 2), 2));

        var rules = Rules(prepared: false);
        Assert.Equal("..", Coloured(rules, 2));
        rules.Prepare(CancellationToken.None);
        Assert.Equal(("xx", 0), (Coloured(rules, 2), rules.SkippedRules));
    }

    [Fact]
    public void ACancelledPreparationPublishesNothing()
    {
        SetColumn([CellValue.Num(1), CellValue.Num(1)]);
        Add("A1:A2", Rule("duplicateValues"));
        var rules = Rules(prepared: false);

        Assert.ThrowsAny<OperationCanceledException>(() => rules.Prepare(new CancellationToken(true)));
        Assert.Equal("..", Coloured(rules, 2));
        rules.Prepare(CancellationToken.None);
        Assert.Equal("xx", Coloured(rules, 2));
    }

    [Fact]
    public void AFormulaWithoutAResultMakesARuleAboutAllValuesUnknown()
    {
        SetColumn([CellValue.Num(1), CellValue.Num(1)]);
        _sheet.SetFormula(Cell("A3"), "1");
        Add("A1:A3", Rule("duplicateValues"));
        Add("A1:A2", Rule("uniqueValues", dxf: _blueBold));

        var rules = Rules();

        Assert.Equal(("...", 1), (Coloured(rules, 3), rules.SkippedRules));
    }

    [Fact]
    public void OverlappingRangesCountACellOnce()
    {
        SetColumn([CellValue.Num(1), CellValue.Num(2), CellValue.Num(2)]);
        Add("A1:A2 A1:B3 A2", Rule("duplicateValues"));

        var rules = Rules();

        Assert.Equal((".xx", 3L), (Coloured(rules, 3), rules.PreparedCells));
    }

    private (GridSheet Capture, ConditionalRules Rules) After(GridSheet capture, ConditionalRules rules, CellStyles styles)
    {
        var next = GridSheet.Capture(_workbook, _sheet, int.MaxValue, capture);
        return (next, ConditionalRules.For(next, styles, s_today, rules));
    }

    [Fact]
    public void AnEditOutsideTheRangesOfARuleKeepsItsStatistics()
    {
        SetColumn([CellValue.Num(1), CellValue.Num(2), CellValue.Num(2)]);
        Set("C1", CellValue.Num(7));
        Add("A1:A3", Rule("duplicateValues"));
        Add("C1:C9", Rule("top10", attributes: "rank=1"));
        var styles = new CellStyles(_workbook.Styles, null, s_english);
        var capture = GridSheet.Capture(_workbook, _sheet, int.MaxValue);
        var rules = ConditionalRules.For(capture, styles, s_today, null);
        rules.Prepare(CancellationToken.None);
        Assert.Equal((".xx", 4L), (Coloured(rules, 3), rules.PreparedCells));

        // In no range: nothing is gone through again.
        Set("B1", CellValue.Num(2));
        (capture, rules) = After(capture, rules, styles);
        Assert.True(rules.IsPrepared);
        rules.Prepare(CancellationToken.None);
        Assert.Equal((".xx", 4L), (Coloured(rules, 3), rules.PreparedCells));

        // In one range: the rules keep what they knew until that one is gone through again.
        Set("A3", CellValue.Num(1));
        (_, rules) = After(capture, rules, styles);
        Assert.Equal((false, ".x."), (rules.IsPrepared, Coloured(rules, 3)));
        rules.Prepare(CancellationToken.None);
        Assert.Equal((true, "x.x", 7L), (rules.IsPrepared, Coloured(rules, 3), rules.PreparedCells));
    }

    [Fact]
    public void RulesThatWereMovedKeepWhatTheyKnewUntilTheyArePrepared()
    {
        SetColumn([CellValue.Num(1), CellValue.Num(2), CellValue.Num(2)]);
        Add("A1:A3", Rule("duplicateValues"));
        var styles = new CellStyles(_workbook.Styles, null, s_english);
        var capture = GridSheet.Capture(_workbook, _sheet, int.MaxValue);
        var rules = ConditionalRules.For(capture, styles, s_today, null);
        rules.Prepare(CancellationToken.None);

        var format = _sheet.ConditionalFormats[0];
        _sheet.ConditionalFormats[0] = new ConditionalFormat([Range("A1:A4")], format.Rules);
        Set("A4", CellValue.Num(1));
        (_, rules) = After(capture, rules, styles);

        Assert.Equal((false, ".xx."), (rules.IsPrepared, Coloured(rules, 4)));
        rules.Prepare(CancellationToken.None);
        Assert.Equal((true, "xxxx"), (rules.IsPrepared, Coloured(rules, 4)));
    }

    [Fact]
    public void WhatWasPreparedBeforeACancellationCounts()
    {
        SetColumn(Enumerable.Range(0, 3).Select(_ => CellValue.Num(1)));
        Add("A1:A3", Rule("duplicateValues"));
        var rules = Rules(prepared: false);

        Assert.Throws<OperationCanceledException>(() => rules.Prepare(new CancellationToken(true)));
        Assert.Equal((false, "..."), (rules.IsPrepared, Coloured(rules, 3)));
        rules.Prepare(CancellationToken.None);
        Assert.Equal((true, "xxx"), (rules.IsPrepared, Coloured(rules, 3)));
    }

    [Fact]
    public void PrepareOfAMillionCellsIsUnderTwoSeconds()
    {
        for (var row = 0; row < CellRef.MaxRows; row++)
        {
            _sheet.SetValue(new CellRef(row, 0), CellValue.Num(row / 7.0));
        }

        Set("B1", CellValue.Num(0));
        Add("A1:B1048576", Rule("duplicateValues"), Rule("top10", attributes: "rank=10", priority: 2), Rule("aboveAverage", attributes: "stdDev=1", priority: 3, dxf: _blueBold));
        var rules = Rules(prepared: false);

        var watch = Stopwatch.StartNew();
        rules.Prepare(CancellationToken.None);
        watch.Stop();

        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 2);
        Assert.Equal((Red, null, Red, 0), (Fill(rules, "A1"), Fill(rules, "A2"), Fill(rules, "A1048576"), rules.SkippedRules));
    }

    [Fact]
    public void ARuleOverTheWholeSheetScansOnlyStoredCells()
    {
        Set("A1", CellValue.Num(1));
        Set("C500000", CellValue.Num(1));
        Set("XFD1048576", CellValue.Str("a"));
        Add("A1:XFD1048576", Rule("duplicateValues"));
        var rules = Rules(prepared: false);

        var watch = Stopwatch.StartNew();
        rules.Prepare(CancellationToken.None);
        watch.Stop();

        Assert.Equal(3, rules.PreparedCells);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 0.5);
        Assert.Equal((Red, Red, null, null), (Fill(rules, "A1"), Fill(rules, "C500000"), Fill(rules, "XFD1048576"), Fill(rules, "B7")));
    }

    [Fact]
    public void TheSameOutcomeGivesTheSameLook()
    {
        SetColumn([CellValue.Str("ab"), CellValue.Str("ac"), CellValue.Num(1)]);
        Add("A1:A9", Rule("containsText", "containsText", ["NOT(ISERROR(SEARCH(\"a\",A1)))"]), Rule("cellIs", "greaterThan", ["0"], priority: 2, dxf: _blueBold));
        var rules = Rules();
        var plain = new CellStyles(_workbook.Styles, null, s_english).Default;

        CellLook At(int row) => rules.Apply(plain, new CellRef(row, 0), _sheet.Cells.Get(row, 0), out _);

        Assert.Same(At(0), At(0));
        Assert.Same(At(0), At(1));
        Assert.Same(At(2), At(2));
        Assert.NotSame(At(0), At(2));
        Assert.Same(plain, At(5));
    }

    [Fact]
    public void ManyWildcardTextsEndInASkippedRule()
    {
        // Each stands for all others with the same end, and none is found before the last.
        SetColumn(Enumerable.Range(0, 20_000).Select(i => CellValue.Str("*" + i.ToString(CultureInfo.InvariantCulture) + "z")));
        Add("A1:A20000", Rule("duplicateValues"));

        var watch = Stopwatch.StartNew();
        var rules = Rules();
        watch.Stop();

        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 10);
        Assert.Equal((null, 1), (Fill(rules, "A1"), rules.SkippedRules));
    }

    [Fact]
    public void ThousandsOfRulesCostAViewLittle()
    {
        // A sheet as copying makes it, 20,000 small ranges with rules of their own, and one rule over all.
        for (var i = 0; i < 20_000; i++)
        {
            _sheet.ConditionalFormats.Add(new ConditionalFormat(
                [new CellRange(new CellRef(i, i % 50), new CellRef(i + 2, (i % 50) + 1))],
                [Rule("cellIs", "equal", [(i % 7).ToString(CultureInfo.InvariantCulture)], priority: i + 1)]));
        }

        Add("A1:XFD1048576", Rule("cellIs", "equal", ["3"], priority: 99_999));
        var rules = Rules();
        var look = new CellStyles(_workbook.Styles, null, s_english).Default;
        var value = CellValue.Num(3);

        void View()
        {
            for (var row = 10_000; row < 10_050; row++)
            {
                for (var col = 0; col < 60; col++)
                {
                    Assert.Equal(Red, rules.Apply(look, new CellRef(row, col), value, out _).Fill);
                }
            }
        }

        View();
        var best = double.MaxValue;
        for (var run = 0; run < 5; run++)
        {
            var watch = Stopwatch.StartNew();
            View();
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
        }

        Assert.InRange(best, 0, 5);
        Assert.Equal(0, rules.SkippedRules);
    }

    [Fact]
    public void RulesWithoutNumberOnOneCellAreBounded()
    {
        Add("A1:Z100", [.. Enumerable.Range(0, 5000).Select(i => Rule("cellIs", "equal", [i.ToString(CultureInfo.InvariantCulture)], priority: i))]);
        Set("A1", CellValue.Num(200));
        Set("A2", CellValue.Num(2000));
        var rules = Rules();

        Assert.Equal((Red, null), (Fill(rules, "A1"), Fill(rules, "A2")));
        Assert.Equal(5000 - 256, rules.SkippedRules);
    }

    [Fact]
    public void RangesWithoutNumberInOneRowAreBounded()
    {
        for (var i = 0; i < 6000; i++)
        {
            _sheet.ConditionalFormats.Add(new ConditionalFormat([new CellRange(new CellRef(0, i), new CellRef(0, i))], [Rule("cellIs", "equal", [i.ToString(CultureInfo.InvariantCulture)], priority: i)]));
        }

        var rules = Rules();
        var look = new CellStyles(_workbook.Styles, null, s_english).Default;

        Assert.Equal(Red, rules.Apply(look, new CellRef(0, 4095), CellValue.Num(4095), out _).Fill);
        Assert.Null(rules.Apply(look, new CellRef(0, 4096), CellValue.Num(4096), out _).Fill);
        Assert.Equal(6000 - 4096, rules.SkippedRules);
    }

    [Fact]
    public void ASkippedRuleThatStopsHoldsBackTheRulesBelowIt()
    {
        Set("A2", CellValue.Num(1));
        Set("C2", CellValue.Num(1));
        Add("A1:A2", Rule("expression", formulas: ["ISBLANK(A1)"], priority: 2, stop: true));
        Add("A1:C2", Rule("cellIs", "lessThan", ["5"], priority: 3), Rule("cellIs", "lessThan", ["5"], priority: 1, dxf: _italic));

        var rules = Rules();

        // Nobody knows which cells the formula takes, so none of its range shows what stands below it.
        foreach (var cell in new[] { "A1", "A2" })
        {
            var look = Look(rules, cell);
            Assert.Equal((null, true), (look.Fill, look.Font.Italic));
        }

        Assert.Equal((Red, 1), (Fill(rules, "C2"), rules.SkippedRules));
    }

    [Fact]
    public void ARuleAboutAllValuesThatStopsHoldsBackUntilItIsKnown()
    {
        SetColumn([CellValue.Num(1), CellValue.Num(1), CellValue.Num(2)]);
        _sheet.SetFormula(Cell("B1"), "1");
        Set("B2", CellValue.Num(1));
        Add("A1:A3", Rule("duplicateValues", stop: true, dxf: _italic), Rule("cellIs", "greaterThan", ["0"], priority: 2));
        Add("B1:B2", Rule("duplicateValues", stop: true, dxf: _italic), Rule("cellIs", "greaterThan", ["0"], priority: 2));
        var rules = Rules(prepared: false);

        Assert.Equal("...", Coloured(rules, 3));
        rules.Prepare(CancellationToken.None);
        Assert.Equal("..x", Coloured(rules, 3));

        // This one is never known, because a formula has no result.
        Assert.Equal((null, 1), (Fill(rules, "B2"), rules.SkippedRules));
    }

    [Fact]
    public void ARuleThatStopsAndHasNoRoomHoldsBackToo()
    {
        // The first format takes the room of the row; the second stops, and the last rule of the first stands below it.
        var first = Enumerable.Range(0, 4096).Select(i => new CellRange(new CellRef(0, 0), new CellRef(i, 0))).ToList();
        _sheet.ConditionalFormats.Add(new ConditionalFormat(first, [Rule("cellIs", "equal", ["1"], dxf: _italic), Rule("cellIs", "equal", ["1"], priority: 3)]));
        Add("A1", Rule("cellIs", "equal", ["1"], priority: 2, stop: true, dxf: _italic));

        // More ranges than there is room for in a sheet.
        var many = Enumerable.Range(0, 140_000).Select(i => new CellRange(new CellRef(i + 10_000, 2), new CellRef(i + 10_000, 2))).ToList();
        _sheet.ConditionalFormats.Add(new ConditionalFormat(many, [Rule("cellIs", "equal", ["1"], priority: 4, stop: true, dxf: _italic)]));
        Add("C10001 E10001", Rule("cellIs", "equal", ["1"], priority: 5));
        foreach (var cell in new[] { "A1", "C10001", "E10001" })
        {
            Set(cell, CellValue.Num(1));
        }

        // A rule that stops elsewhere, the first of all, has nothing to do with a row that is full of others.
        Add("H9", Rule("cellIs", "equal", ["1"], priority: 0, stop: true, dxf: _italic));
        for (var i = 0; i < 4097; i++)
        {
            _sheet.ConditionalFormats.Add(new ConditionalFormat([new CellRange(new CellRef(9000, i), new CellRef(9000, i))], [Rule("cellIs", "equal", ["1"], priority: 10 + i)]));
        }

        Set("A9001", CellValue.Num(1));
        var rules = Rules();

        Assert.Equal(Red, Fill(rules, "A9001"));
        Assert.Equal((null, null, Red), (Fill(rules, "A1"), Fill(rules, "C10001"), Fill(rules, "E10001")));
        Assert.Equal(3, rules.SkippedRules);
    }

    [Fact]
    public void ManyOverlappingRangesOfOneFormatDoNotMultiplyItsRules()
    {
        var ranges = Enumerable.Range(0, 4000).Select(i => new CellRange(new CellRef(i, i), new CellRef(20_000 - i, 16_000 - i))).ToList();
        _sheet.ConditionalFormats.Add(new ConditionalFormat(ranges, [.. Enumerable.Range(0, 20_000).Select(i => Rule("cellIs", "equal", [i.ToString(CultureInfo.InvariantCulture)], priority: i))]));
        var rules = Rules();
        var look = new CellStyles(_workbook.Styles, null, s_english).Default;

        var before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        for (var row = 3900; row < 3920; row++)
        {
            for (var col = 3900; col < 3930; col++)
            {
                Assert.Equal(Red, rules.Apply(look, new CellRef(row, col), CellValue.Num(3), out _).Fill);
            }
        }

        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 2);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000_000);
        Assert.Equal(20_000 - 256, rules.SkippedRules);
    }

    [Theory]
    [InlineData('?')]
    [InlineData('a')]
    public void APatternInALongTextTakesLinearTime(char second)
    {
        // Every place of the text is a match but for the last character.
        var pattern = "a" + second + new string('a', 200);
        Set("A1", CellValue.Str(new string('a', 32_000)));
        Set("A2", CellValue.Str(new string('a', 32_000) + "\u00C4c"));
        Add("A1:A2", Rule("containsText", "containsText", [$"NOT(ISERROR(SEARCH(\"{pattern}\u00E4C\",A1)))"]));
        var rules = Rules();
        Assert.Equal((null, Red, 0), (Fill(rules, "A1"), Fill(rules, "A2"), rules.SkippedRules));

        var search = TextPattern.Parse(pattern + "b", keepsTilde: false);
        var text = new string('a', 32_000_000);
        var watch = Stopwatch.StartNew();
        Assert.False(search.IsIn(text));
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 3);
    }

    [Theory]
    [InlineData("b?d")]
    [InlineData("0123456789?bcdefghijklmnop")]
    [InlineData("0123456789?bcdefghijklmnop*xy?")]
    [InlineData("0123456789abcdefghijklmnop")]
    public void LongAndShortPatternsAreFoundInEveryPlace(string pattern)
    {
        var match = pattern.Replace('?', '-').Replace("*", "##", StringComparison.Ordinal).ToUpperInvariant();
        var search = TextPattern.Parse(pattern, keepsTilde: false);
        for (var at = 0; at < 140; at++)
        {
            Assert.True(search.IsIn(new string('0', at) + match + "0"));
            Assert.False(search.IsIn(new string('0', at) + match[..^2] + "0"));
        }
    }

    [Fact]
    public void LongTextsWithManyRulesAreBounded()
    {
        var text = new string('a', 32_000);
        Set("A1", CellValue.Str(text));
        Set("A2", CellValue.Str("a1"));
        Add("A1:A2", [.. Enumerable.Range(0, 250).Select(i => Rule("containsText", "containsText", [$"NOT(ISERROR(SEARCH(\"a?{i.ToString(CultureInfo.InvariantCulture)}\",A1)))"], priority: i))]);
        Add("A1:A2", Rule("cellIs", "greaterThan", ["\"a\""], priority: 1000, stop: true, dxf: _italic), Rule("notContainsBlanks", formulas: ["LEN(TRIM(A1))>0"], priority: 1001));
        var rules = Rules();

        Assert.Equal((null, 0), (Fill(rules, "A2"), rules.SkippedRules));

        // Too much is asked about the long text: what is left is not known, and the rule that stops holds back the last one.
        Assert.Null(Fill(rules, "A1"));
        Assert.InRange(rules.SkippedRules, 200, 251);
    }

    [Fact]
    public void ManyTextRulesOverManyRangesAreReadQuickly()
    {
        var ranges = Enumerable.Range(0, 100_000).Select(i => new CellRange(new CellRef(i, 0), new CellRef(i, 0))).ToList();
        _sheet.ConditionalFormats.Add(new ConditionalFormat(ranges, [.. Enumerable.Range(0, 20_000).Select(i => Rule("containsErrors", formulas: ["ISERROR(A1)"], priority: i))]));
        Set("A7", CellValue.Err(CellError.NA));

        var watch = Stopwatch.StartNew();
        var rules = Rules();

        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 2);
        Assert.Equal(Red, Fill(rules, "A7"));
    }

    [Fact]
    public void PrepareEndsWithItsWork()
    {
        // Rules about averages over the same cells, then far more cells than are looked at.
        SetColumn(Enumerable.Range(0, 200_000).Select(i => CellValue.Num(i)));
        Add("A1:A200000", [.. Enumerable.Range(0, 5000).Select(i => Rule("aboveAverage", attributes: "stdDev=" + (i % 3).ToString(CultureInfo.InvariantCulture), priority: i))]);
        for (var i = 0; i < 1000; i++)
        {
            Add("A1:A" + (199_000 + i).ToString(CultureInfo.InvariantCulture), Rule("top10", attributes: "rank=3", priority: 10_000 + i));
        }

        var rules = Rules(prepared: false);
        var watch = Stopwatch.StartNew();
        rules.Prepare(CancellationToken.None);

        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 5);
        Assert.InRange(rules.PreparedCells, 1_000_000, 32L * 1024 * 1024);
        Assert.InRange(rules.SkippedRules - (5000 - 256), 500, 999);
        Assert.Equal(Red, Fill(rules, "A200000"));
    }

    // Such a rule asks for the length of a text and not for the text; only the rules about duplicates compare texts.
    [Theory]
    [InlineData("top10", "rank=1")]
    [InlineData("aboveAverage", "")]
    public void ARuleAboutNumbersMakesNoStringsOfTheTexts(string type, string attributes)
    {
        const int Rows = 100_000;
        SetColumn(Enumerable.Range(0, Rows).Select(i => i < 2 ? CellValue.Num(i) : CellValue.Str($"text {i}")));
        Add($"A1:A{Rows}", Rule(type, attributes: attributes));
        var rules = Rules(prepared: false);

        var before = GC.GetAllocatedBytesForCurrentThread();
        rules.Prepare(TestContext.Current.CancellationToken);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal((Rows, null, Red, 0), ((int)rules.PreparedCells, Fill(rules, "A1"), Fill(rules, "A2"), rules.SkippedRules));
        Assert.InRange(allocated, 0, 1024 * 1024);
    }

    [Fact]
    public void LongTextsCountAsWorkOfPrepare()
    {
        // One text of the pool in very many cells.
        var text = new string('\u00E9', 32_000);
        SetColumn(Enumerable.Repeat(CellValue.Str(text), 100_000));
        Add("A1:A100000", Rule("duplicateValues"));

        var watch = Stopwatch.StartNew();
        var rules = Rules();

        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 10);
        Assert.Equal((null, 1), (Fill(rules, "A1"), rules.SkippedRules));
        Assert.InRange(rules.PreparedCells, 1, 20_000);
    }

    [Fact]
    public void RangesOutsideTheSheetAreHarmless()
    {
        _sheet.ConditionalFormats.Add(new ConditionalFormat([new CellRange(new CellRef(-5, -5), new CellRef(int.MaxValue, int.MaxValue)), new CellRange(new CellRef(5, 5), new CellRef(1, 1))], [Rule("uniqueValues")]));
        _sheet.ConditionalFormats.Add(new ConditionalFormat([], [Rule("uniqueValues")]));
        Set("A1", CellValue.Num(1));

        Assert.Equal(Red, Fill(Rules(), "A1"));
    }

    [Theory]
    [InlineData(1e-7, "0.0000001")]
    [InlineData(1.23e-15, "0.00000000000000123")]
    [InlineData(1e-19, "1E-19")]
    [InlineData(1.2345678901e-9, "1.2345678901E-09")]
    [InlineData(1.23456789e-9, "0.00000000123456789")]
    [InlineData(1e15, "1000000000000000")]
    [InlineData(1.2345678901234568e17, "123456789012346000")]
    [InlineData(1e20, "1E+20")]
    [InlineData(-1.0 / 3, "-0.333333333333333")]
    [InlineData(100.0 / 3, "33.3333333333333")]
    [InlineData(1.5e300, "1.5E+300")]
    [InlineData(-0.0, "0")]
    public void ANumberHasTheTextAFormulaGivesIt(double value, string expected) => Assert.Equal(expected, ExcelNumbers.TextOf(value, CultureInfo.InvariantCulture));
}
