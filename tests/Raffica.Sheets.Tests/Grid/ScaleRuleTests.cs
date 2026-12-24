using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Raffica.Fonts;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

[Collection(WallClockGroup.Name)]
public sealed class ScaleRuleTests
{
    private const uint Red = 0xFFFF0000;
    private const uint Yellow = 0xFFFFFF00;
    private const uint Green = 0xFF00B050;
    private const uint Blue = 0xFF0000FF;
    private const uint Bar = 0xFF638EC6;

    private const string MinMax = "<cfvo type=\"min\"/><cfvo type=\"max\"/>";
    private const string Thirds = "<cfvo type=\"percent\" val=\"0\"/><cfvo type=\"percent\" val=\"33\"/><cfvo type=\"percent\" val=\"67\"/>";
    private const string TwoColours = "<color rgb=\"FFFF0000\"/><color rgb=\"FF00B050\"/>";

    /// <summary>What Excel puts beside a data bar that it describes in its extension too.</summary>
    private const string Extension = "<extLst><ext uri=\"{B025F937-C7B1-47D3-B67F-A62EFF666E3E}\" xmlns:x14=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/main\"><x14:id>{0}</x14:id></ext></extLst>";

    private static readonly CultureInfo s_english = CultureInfo.GetCultureInfo("en-US");

    private readonly Workbook _workbook = new();
    private readonly Worksheet _sheet;
    private readonly int _blueBold;

    public ScaleRuleTests()
    {
        _sheet = _workbook.AddSheet("S");
        _blueBold = _workbook.Styles.AddDifferential("<dxf><font><b/></font><fill><patternFill><bgColor rgb=\"FF0000FF\"/></patternFill></fill></dxf>");
    }

    private sealed class NoFonts : ISystemFonts
    {
        public FontFace? Match(string family, bool bold, bool italic) => null;
    }

    private static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("Not a range.", nameof(text));

    private static ConditionalRule Rule(string type, string? xml, int priority = 1, bool stop = false) => new(type, priority, null, stop, null, [], [], xml);

    private static string Scale(string thresholds, string colours) => $"<colorScale>{thresholds}{colours}</colorScale>";

    private static string DataBar(string thresholds = MinMax, string attributes = "") => $"<dataBar {attributes}>{thresholds}<color rgb=\"FF638EC6\"/></dataBar>";

    private static string Icons(string set, string thresholds = Thirds, string attributes = "") => $"<iconSet iconSet=\"{set}\" {attributes}>{thresholds}</iconSet>";

    private static string Numbers(params string[] values) => string.Concat(values.Select(v => $"<cfvo type=\"num\" val=\"{v}\"/>"));

    private ConditionalRule Highlight(int priority) => new("cellIs", priority, _blueBold, false, "greaterThan", ["10"], [], null);

    private void Add(params ConditionalRule[] rules) => _sheet.ConditionalFormats.Add(new ConditionalFormat([Range("A1:A1000")], rules));

    private void SetColumn(params object?[] values)
    {
        for (var row = 0; row < values.Length; row++)
        {
            var value = values[row] switch
            {
                null => default,
                bool logical => CellValue.Bool(logical),
                "#N/A" => CellValue.Err(CellError.NA),
                string text => CellValue.Str(text),
                var number => CellValue.Num(Convert.ToDouble(number, CultureInfo.InvariantCulture)),
            };
            if (value.Kind != CellKind.Empty)
            {
                _sheet.SetValue(new CellRef(row, 0), value);
            }
        }
    }

    private Shown Show(bool prepared = true) => new(this, prepared);

    /// <summary>The cells of the frame, in which only the first column has any.</summary>
    private static IReadOnlyList<CellBox> BodyOf(Shown shown)
    {
        var builder = new FrameBuilder(
            shown.Sheet,
            shown.Styles,
            GridGeometry.Of(shown.Sheet, 1, 7),
            new TextShaper(FontCatalog.CreateShipped(new NoFonts())),
            shown.Rules);
        return builder.Build(new GridViewport(400, 300, 0, 0), GridSelection.At(default)).Regions.Single(r => r.Kind == RegionKind.Body).Cells;
    }

    /// <summary>The first column under its rules.</summary>
    private sealed class Shown
    {
        private readonly ScaleRuleTests _test;

        public Shown(ScaleRuleTests test, bool prepared)
        {
            _test = test;
            Sheet = GridSheet.Capture(test._workbook, test._sheet, int.MaxValue);
            Styles = new CellStyles(test._workbook.Styles, null, s_english);
            Rules = new ConditionalRules(Sheet, Styles, new DateOnly(2026, 12, 24));
            if (prepared)
            {
                Rules.Prepare(CancellationToken.None);
            }
        }

        public GridSheet Sheet { get; }

        public CellStyles Styles { get; }

        public ConditionalRules Rules { get; }

        public CellLook Look(int row) => Rules.Apply(Styles.Default, new CellRef(row, 0), _test._sheet.Cells.Get(row, 0), out _);

        public uint? Fill(int row) => Look(row).Fill;

        public CellDecoration? Decoration(int row)
        {
            Rules.Apply(Styles.Default, new CellRef(row, 0), _test._sheet.Cells.Get(row, 0), out var decoration);
            return decoration;
        }

        public string Icons(int rows) => string.Join(' ', Enumerable.Range(0, rows).Select(r => Decoration(r)?.Icon?.ToString() ?? "-"));
    }

    [Fact]
    public void AThreeColourScaleInterpolates()
    {
        SetColumn(0, 50, 100, 25, "50", true, null);
        Add(Rule("colorScale", Scale("<cfvo type=\"min\"/><cfvo type=\"percentile\" val=\"50\"/><cfvo type=\"max\"/>", "<color rgb=\"FFFF0000\"/><color rgb=\"FFFFFF00\"/><color rgb=\"FF00B050\"/>")));
        _sheet.SetValue(new CellRef(7, 0), CellValue.Num(75));

        var shown = Show();

        // Excel cuts the half of 255 off.
        Assert.Equal(new uint?[] { Red, Yellow, Green, 0xFFFF7F00, null, null, null }, Enumerable.Range(0, 7).Select(shown.Fill));
        Assert.Equal(0, shown.Rules.SkippedRules);
        Assert.Null(shown.Decoration(0));
    }

    [Fact]
    public void ADataBarSpansMinToMax()
    {
        SetColumn(0, 50, 100, "a", null);
        Add(Rule("dataBar", DataBar()));

        var shown = Show();

        // A bar of the first version of the format is a tenth of the cell for the lowest number and leaves a tenth free for the highest.
        Assert.Equal(new CellDecoration(0, 0.1, Bar, null), shown.Decoration(0));
        Assert.Equal(new CellDecoration(0, 0.5, Bar, null), shown.Decoration(1));
        Assert.Equal(new CellDecoration(0, 0.9, Bar, null), shown.Decoration(2));
        Assert.Null(shown.Decoration(3));
        Assert.Null(shown.Decoration(4));
        Assert.Null(shown.Fill(1));
    }

    [Fact]
    public void NegativeValuesGoLeftOfTheAxis()
    {
        SetColumn(-50, -25, 0, 25, 150);
        Add(Rule("dataBar", DataBar() + Extension));

        var shown = Show();

        Assert.Equal(new CellDecoration(0, 0.25, Red, null), shown.Decoration(0));
        Assert.Equal(new CellDecoration(0.125, 0.25, Red, null), shown.Decoration(1));
        Assert.Equal(new CellDecoration(0.25, 0.25, Bar, null), shown.Decoration(2));
        Assert.Equal(new CellDecoration(0.25, 0.375, Bar, null), shown.Decoration(3));
        Assert.Equal(new CellDecoration(0.25, 1, Bar, null), shown.Decoration(4));
    }

    [Fact]
    public void TheAutomaticEndsOfABarWithTheExtensionTakeIn0()
    {
        SetColumn(10, 20, 50, 100);
        Add(Rule("dataBar", DataBar() + Extension));
        var positive = Show();
        Assert.Equal([(0, 0.1), (0, 0.2), (0, 0.5), (0, 1)], Enumerable.Range(0, 4).Select(r => (positive.Decoration(r)!.BarFrom!.Value, positive.Decoration(r)!.BarTo!.Value)));
        Assert.All(Enumerable.Range(0, 4), r => Assert.Equal(Bar, positive.Decoration(r)!.Color));

        SetColumn(-100, -50, -25, -100);
        var negative = Show();
        Assert.Equal([(0, 1), (0.5, 1), (0.75, 1), (0, 1)], Enumerable.Range(0, 4).Select(r => (negative.Decoration(r)!.BarFrom!.Value, negative.Decoration(r)!.BarTo!.Value)));
        Assert.All(Enumerable.Range(0, 4), r => Assert.Equal(Red, negative.Decoration(r)!.Color));

        // Without the extension the lowest number has the shortest bar, and a negative one the same colour.
        _sheet.ConditionalFormats.Clear();
        Add(Rule("dataBar", DataBar()));
        Assert.Equal(new CellDecoration(0, 0.1, Bar, null), Show().Decoration(0));
    }

    [Fact]
    public void ADataBarReachesTheFrame()
    {
        SetColumn(-50, "a", 0, 150);
        Add(Rule("dataBar", DataBar(attributes: "showValue=\"0\"") + Extension));
        var hidden = BodyOf(Show());
        Assert.Equal([new CellDecoration(0, 0.25, Red, null) { HidesValue = true }, null, new(0.25, 0.25, Bar, null) { HidesValue = true }, new(0.25, 1, Bar, null) { HidesValue = true }], hidden.Select(c => c.Decoration));
        Assert.Equal(["", "a", "", ""], hidden.Select(c => c.Text));

        _sheet.ConditionalFormats.Clear();
        Add(Rule("dataBar", DataBar()));
        var shown = BodyOf(Show());
        Assert.Equal([new CellDecoration(0, 0.1, Bar, null), null, new(0, 0.3, Bar, null), new(0, 0.9, Bar, null)], shown.Select(c => c.Decoration));
        Assert.Equal(["-50", "a", "0", "150"], shown.Select(c => c.Text));
    }

    /// <summary>Copying cells leaves a rule many times over, and a cell takes no more than 256 different ones.</summary>
    [Theory]
    [InlineData("colorScale")]
    [InlineData("dataBar")]
    [InlineData("iconSet")]
    public void CopiesOfAConstantRuleCountOnce(string type)
    {
        SetColumn(50);
        Add(Highlight(1000));
        for (var i = 0; i < 300; i++)
        {
            Add(Rule(type, type switch
            {
                "colorScale" => Scale(Numbers("0", "100"), TwoColours),
                "dataBar" => DataBar(Numbers("0", "100")),
                _ => Icons("3Arrows", Numbers("0", "40", "80")),
            }, i + 1));
        }

        var shown = Show(prepared: false);

        // The highlight stands behind all of them.
        Assert.True(shown.Look(0).Font.Bold);
        Assert.Equal(0, shown.Rules.SkippedRules);
    }

    [Fact]
    public void ConstantTestsAreEqualByWhatTheyHold()
    {
        CellDecoration[] icons = [new(null, null, Red, IconKind.ArrowUp), new(null, null, Green, IconKind.ArrowDown)];
        var scale = new ColorScaleTest([0, 1], [Red, Green]);
        var set = new IconTest([0, 1], [true, false], icons, false);

        Assert.Equal(scale, new ColorScaleTest([0, 1], [Red, Green]));
        Assert.Equal(scale.GetHashCode(), new ColorScaleTest([0, 1], [Red, Green]).GetHashCode());
        Assert.NotEqual(scale, new ColorScaleTest([0, 2], [Red, Green]));
        Assert.NotEqual(scale, new ColorScaleTest([0, 1], [Red, Blue]));
        Assert.Equal(set, new IconTest([0, 1], [true, false], [.. icons], false));
        Assert.Equal(set.GetHashCode(), new IconTest([0, 1], [true, false], [.. icons], false).GetHashCode());
        Assert.NotEqual(set, new IconTest([0, 2], [true, false], icons, false));
        Assert.NotEqual(set, new IconTest([0, 1], [true, true], icons, false));
        Assert.NotEqual(set, new IconTest([0, 1], [true, false], [icons[1], icons[0]], false));
        Assert.NotEqual(set, new IconTest([0, 1], [true, false], icons, true));
    }

    private static CellValue ProbedValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number => CellValue.Num(value.GetDouble()),
        JsonValueKind.String => CellValue.Str(value.GetString()!),
        JsonValueKind.True => CellValue.Bool(true),
        JsonValueKind.Object => CellValue.Err(CellError.NA),
        _ => default,
    };

    /// <summary>Each line of a file with answers of Excel, laid over the first column.</summary>
    private static List<string> Differences(string file, Func<Shown, int, JsonElement, bool> isEqual, Func<string, bool> isKnownAsSkipped, out int count)
    {
        var lines = File.ReadAllLines(Path.Combine(TestData.Root, "testdata", "sheets-rules", file));
        var differences = new List<string>();
        count = lines.Length;
        for (var i = 0; i < lines.Length; i++)
        {
            using var json = JsonDocument.Parse(lines[i]);
            var root = json.RootElement;
            var test = new ScaleRuleTests();
            var values = root.GetProperty("values").EnumerateArray().Select(ProbedValue).ToList();
            for (var row = 0; row < values.Count; row++)
            {
                if (values[row].Kind != CellKind.Empty)
                {
                    test._sheet.SetValue(new CellRef(row, 0), values[row]);
                }
            }

            test.Add(Rule(root.GetProperty("type").GetString()!, root.GetProperty("xml").GetString()));
            var shown = test.Show();
            if (isKnownAsSkipped(lines[i]) != (shown.Rules.SkippedRules > 0))
            {
                differences.Add($"line {i + 1}: {shown.Rules.SkippedRules} skipped");
            }

            if (shown.Rules.SkippedRules == 0)
            {
                var expected = root.GetProperty("expected");
                differences.AddRange(Enumerable.Range(0, values.Count).Where(r => !isEqual(shown, r, expected[r])).Select(r => $"line {i + 1}, row {r + 1}: Excel {expected[r].GetRawText()}, Sheets {shown.Fill(r):X} {shown.Decoration(r)}"));
            }
        }

        return differences;
    }

    [Fact]
    public void EveryProbedColourScaleEqualsExcel()
    {
        var differences = Differences(
            "scales.jsonl",
            (shown, row, expected) => (shown.Fill(row) is { } fill ? (fill & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture) : "-") == expected.GetString(),

            // A formula, constants that are no numbers, and numbers further apart than any number.
            line => line.Contains("10+10", StringComparison.Ordinal) || line.Contains("&quot;", StringComparison.Ordinal) || line.Contains("TRUE", StringComparison.Ordinal) || line.Contains("e+308", StringComparison.Ordinal),
            out var count);

        Assert.True(count >= 68);
        Assert.True(differences.Count == 0, string.Join('\n', differences));
    }

    [Fact]
    public void EveryProbedDataBarEqualsExcel()
    {
        var differences = Differences("bars.jsonl", IsEqual, _ => false, out var count);

        Assert.True(count >= 26);
        Assert.True(differences.Count == 0, string.Join('\n', differences));

        // The expected places were measured in a picture.
        static bool IsEqual(Shown shown, int row, JsonElement expected)
        {
            var decoration = shown.Decoration(row);
            return expected.ValueKind == JsonValueKind.Null
                ? decoration is null || decoration.BarFrom == decoration.BarTo
                : decoration is { BarFrom: { } from, BarTo: { } to } && Math.Abs(from - expected[0].GetDouble()) < 0.008 && Math.Abs(to - expected[1].GetDouble()) < 0.008;
        }
    }

    [Fact]
    public void IconThresholdsRespectGte()
    {
        SetColumn(0, 33, 33.4, 67, 100, null, "a");
        const string Exclusive = "<cfvo type=\"percent\" val=\"0\"/><cfvo type=\"percent\" val=\"33\" gte=\"0\"/><cfvo type=\"percent\" val=\"67\" gte=\"0\"/>";
        Add(Rule("iconSet", Icons("3Arrows")));
        Assert.Equal("ArrowDown ArrowRight ArrowRight ArrowUp ArrowUp - -", Show().Icons(7));

        _sheet.ConditionalFormats.Clear();
        Add(Rule("iconSet", Icons("3Arrows", Exclusive)));
        Assert.Equal("ArrowDown ArrowDown ArrowRight ArrowRight ArrowUp - -", Show().Icons(7));

        _sheet.ConditionalFormats.Clear();
        Add(Rule("iconSet", Icons("3Arrows", attributes: "reverse=\"1\"")));
        Assert.Equal("ArrowUp ArrowRight ArrowRight ArrowDown ArrowDown - -", Show().Icons(7));
    }

    [Theory]
    [InlineData(new[] { 0.0, 10, 20, 30, 60 }, new[] { "20", "30", "60" }, "- - ArrowDown ArrowRight ArrowUp")]
    [InlineData(new[] { 0.0, 20, 30, 45, 60 }, new[] { "0", "60", "30" }, "ArrowDown ArrowDown ArrowUp ArrowUp ArrowUp")]
    [InlineData(new[] { 10.0, 20, 55, 60 }, new[] { "50", "20", "60" }, "- ArrowRight ArrowRight ArrowUp")]
    [InlineData(new[] { 0.3, 0.30000000000000004, 0.29999999999999993 }, new[] { "0", "0.30000000000000004", "0.7" }, "ArrowDown ArrowRight ArrowDown")]
    public void AnIconIsThatOfTheLastThresholdReached(double[] values, string[] thresholds, string expected)
    {
        SetColumn([.. values.Cast<object?>()]);
        Add(Rule("iconSet", Icons("3Arrows", Numbers(thresholds))));

        Assert.Equal(expected, Show(prepared: false).Icons(values.Length));
    }

    [Theory]
    [InlineData(new[] { 0.0, 7, 55, 100 }, "percent", "7", "55", "ArrowDown ArrowRight ArrowUp ArrowUp")]
    [InlineData(new[] { 0.0, 1.4, 5.6999999, 5.7, 10 }, "percent", "14", "57", "ArrowDown ArrowRight ArrowRight ArrowUp ArrowUp")]
    [InlineData(new[] { 1.0, 2, 4, 8, 16, 32, 64 }, "percentile", "40", "80", "ArrowDown ArrowDown ArrowDown ArrowRight ArrowRight ArrowUp ArrowUp")]
    [InlineData(new[] { 5.0, 5 }, "percent", "33", "67", "ArrowUp ArrowUp")]
    public void SharesAreThoseOfExcel(double[] values, string type, string second, string third, string expected)
    {
        SetColumn([.. values.Cast<object?>(), "#N/A"]);
        Add(Rule("iconSet", Icons("3Arrows", $"<cfvo type=\"{type}\" val=\"0\"/><cfvo type=\"{type}\" val=\"{second}\"/><cfvo type=\"{type}\" val=\"{third}\"/>")));

        Assert.Equal(expected + " -", Show().Icons(values.Length + 1));
    }

    [Theory]
    [InlineData("3ArrowsGray", 3, "ArrowDown ArrowRight ArrowUp")]
    [InlineData("3Flags", 3, "Flag Flag Flag")]
    [InlineData("3TrafficLights1", 3, "CircleRed CircleYellow CircleGreen")]
    [InlineData("3TrafficLights2", 3, "CircleRed CircleYellow CircleGreen")]
    [InlineData("3Symbols", 3, "Cross Exclamation Check")]
    [InlineData("3Symbols2", 3, "Cross Exclamation Check")]
    [InlineData("4Arrows", 4, "ArrowDown ArrowDownRight ArrowUpRight ArrowUp")]
    [InlineData("4ArrowsGray", 4, "ArrowDown ArrowDownRight ArrowUpRight ArrowUp")]
    [InlineData("4TrafficLights", 4, "CircleBlack CircleRed CircleYellow CircleGreen")]
    [InlineData("5Arrows", 5, "ArrowDown ArrowDownRight ArrowRight ArrowUpRight ArrowUp")]
    [InlineData("5ArrowsGray", 5, "ArrowDown ArrowDownRight ArrowRight ArrowUpRight ArrowUp")]
    [InlineData("3Signs", 3, null)]
    [InlineData("4RedToBlack", 4, null)]
    [InlineData("4Rating", 4, null)]
    [InlineData("5Rating", 5, null)]
    [InlineData("5Quarters", 5, null)]
    [InlineData("4Arrows", 3, null)]
    [InlineData("noSuchSet", 3, null)]
    public void AnIconSetWithoutItsIconsIsSkipped(string set, int count, string? expected)
    {
        SetColumn([.. Enumerable.Range(0, count).Cast<object?>()]);
        Add(Rule("iconSet", Icons(set, Numbers([.. Enumerable.Range(0, count).Select(i => i.ToString(CultureInfo.InvariantCulture))]))));

        var shown = Show();

        Assert.Equal((expected ?? string.Join(' ', Enumerable.Repeat("-", count)), expected is null ? 1 : 0), (shown.Icons(count), shown.Rules.SkippedRules));
    }

    [Fact]
    public void IconsOfOneShapeDifferInColour()
    {
        SetColumn(0, 50, 100);
        Add(Rule("iconSet", Icons("3Flags")));

        var shown = Show();

        Assert.Equal(3, Enumerable.Range(0, 3).Select(r => shown.Decoration(r)!.IconColor).Distinct().Count());
        Assert.Same(shown.Decoration(0), shown.Decoration(0));
    }

    [Theory]
    [InlineData("num", "$C$1")]
    [InlineData("formula", "A1")]
    [InlineData("formula", "10+10")]
    [InlineData("formula", "\"a\"")]
    [InlineData("percent", "$C$1")]
    [InlineData("num", null)]
    [InlineData("noSuchType", "1")]
    [InlineData("percentile", "101")]
    [InlineData("percentile", "-1")]
    public void AFormulaThresholdSkipsTheRule(string type, string? value)
    {
        SetColumn(0, 50, 100);
        var threshold = new System.Xml.Linq.XElement("cfvo", new System.Xml.Linq.XAttribute("type", type), value is null ? null : new System.Xml.Linq.XAttribute("val", value)).ToString();
        Add(
            Rule("colorScale", Scale(threshold + "<cfvo type=\"max\"/>", TwoColours)),
            Rule("dataBar", DataBar(threshold + "<cfvo type=\"max\"/>"), 2),
            Rule("iconSet", Icons("3Arrows", threshold + "<cfvo type=\"num\" val=\"1\"/><cfvo type=\"num\" val=\"2\"/>"), 3));

        var shown = Show();

        Assert.Equal((3, null, null), (shown.Rules.SkippedRules, shown.Fill(1), shown.Decoration(1)));
    }

    [Fact]
    public void AConstantFormulaIsAThreshold()
    {
        SetColumn(0, 50, 100);
        Add(Rule("colorScale", Scale("<cfvo type=\"formula\" val=\"=50\"/><cfvo type=\"num\" val=\"=100\"/>", TwoColours)));

        var shown = Show(prepared: false);

        Assert.Equal((Red, Green, 0), (shown.Fill(1), shown.Fill(2), shown.Rules.SkippedRules));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("text")]
    [InlineData("<colorScale>")]
    [InlineData("</rule><rule>")]
    [InlineData("<!DOCTYPE a [<!ENTITY b \"c\">]><colorScale>&b;</colorScale>")]
    [InlineData("<colorScale><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FFFF0000\"/></colorScale>")]
    [InlineData("<colorScale><cfvo type=\"min\"/><color rgb=\"FFFF0000\"/></colorScale>")]
    [InlineData("<colorScale><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FFFF0000\"/><color rgb=\"no\"/></colorScale>")]
    [InlineData("<dataBar><cfvo type=\"min\"/><cfvo type=\"max\"/></dataBar>")]
    [InlineData("<dataBar><cfvo type=\"min\"/><color rgb=\"FFFF0000\"/></dataBar>")]
    [InlineData("<dataBar minLength=\"60\" maxLength=\"30\"><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FFFF0000\"/></dataBar>")]
    [InlineData("<dataBar maxLength=\"101\"><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FFFF0000\"/></dataBar>")]
    [InlineData("<dataBar maxLength=\"x\"><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FFFF0000\"/></dataBar>")]
    [InlineData("<iconSet iconSet=\"3Arrows\"/>")]
    public void BrokenChildXmlSkipsTheRule(string? xml)
    {
        SetColumn(0, 50, 100);
        var type = xml?.Contains("<dataBar", StringComparison.Ordinal) == true ? "dataBar" : xml?.Contains("<iconSet", StringComparison.Ordinal) == true ? "iconSet" : "colorScale";
        Add(Rule(type, xml), Highlight(2));

        var shown = Show();

        Assert.Equal((1, null, Blue), (shown.Rules.SkippedRules, shown.Decoration(1), shown.Fill(1)));
    }

    [Fact]
    public void ARuleThatCannotBeToldAndStopsHoldsBack()
    {
        SetColumn(0, 50, 100);
        Add(Rule("iconSet", Icons("3Signs"), stop: true), Highlight(2));

        Assert.Null(Show().Fill(1));
    }

    [Fact]
    public void AScaleStopsTheRulesBelowItOnlyWhereANumberStands()
    {
        SetColumn(0, 50, "a");
        Add(Rule("dataBar", DataBar(), stop: true), Highlight(2));

        var waiting = Show(prepared: false);
        var shown = Show();

        // Until the numbers are known nothing is said about the rules behind.
        Assert.Equal((null, null), (waiting.Fill(1), waiting.Decoration(1)));
        Assert.Equal((null, Blue), (shown.Fill(1), shown.Fill(2)));
        Assert.NotNull(shown.Decoration(1));
    }

    [Fact]
    public void PriorityDecidesBetweenAScaleAndAFill()
    {
        SetColumn(0, 50, 100);
        Add(Rule("colorScale", Scale(MinMax, TwoColours), 1), Highlight(2));
        var above = Show();
        Assert.Equal((0xFF805828, true), (above.Fill(1), above.Look(1).Font.Bold));

        _sheet.ConditionalFormats.Clear();
        Add(Rule("colorScale", Scale(MinMax, TwoColours), 3), Highlight(2));
        var below = Show();
        Assert.Equal((Red, Blue), (below.Fill(0), below.Fill(1)));

        _sheet.ConditionalFormats.Clear();
        Add(Rule("colorScale", Scale(MinMax, TwoColours), 1), Rule("colorScale", Scale(MinMax, "<color rgb=\"FF0000FF\"/><color rgb=\"FF000000\"/>"), 2));
        Assert.Equal((Red, Green), (Show().Fill(0), Show().Fill(2)));
    }

    [Fact]
    public void ABarAndAnIconShowTogether()
    {
        SetColumn(0, 50, 100);
        Add(
            Rule("dataBar", DataBar(), 1),
            Rule("iconSet", Icons("3Arrows"), 2),
            Rule("dataBar", "<dataBar><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FFFF0000\"/></dataBar>", 3),
            Rule("iconSet", Icons("3Flags"), 4));

        var decoration = Show().Decoration(1)!;

        Assert.Equal((0.0, 0.5, Bar, IconKind.ArrowRight, false), (decoration.BarFrom, decoration.BarTo, decoration.Color, decoration.Icon, decoration.HidesValue));
        Assert.Equal(0xFFEAC282, decoration.IconColor);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void TheFirstBarOrIconSetDecidesWhetherTheValueShows(bool barHides, bool iconsHide, bool expected)
    {
        SetColumn(0, 50, 100, "a");
        Add(
            Rule("dataBar", DataBar(attributes: barHides ? "showValue=\"0\"" : ""), 1),
            Rule("iconSet", Icons("3Arrows", attributes: iconsHide ? "showValue=\"0\"" : ""), 2));

        Assert.Equal(expected, Show().Decoration(1)!.HidesValue);
        Assert.Null(Show().Decoration(3));
    }

    [Fact]
    public void AHiddenValueLeavesTheCellWithoutText()
    {
        SetColumn(0, 50, "a", 100);
        Add(Rule("iconSet", Icons("3Arrows", Numbers("40", "60", "80"), "showValue=\"0\"")));

        var cells = BodyOf(Show());

        // The value goes also where the number has reached no icon.
        Assert.Equal(["", "", "a", ""], cells.Select(c => c.Text));
        Assert.Equal([null, IconKind.ArrowDown, null, IconKind.ArrowUp], cells.Select(c => c.Decoration?.Icon));
        Assert.All(cells, c => Assert.False(c.HasTinyText));
        Assert.Equal([true, true, false, true], cells.Select(c => c.Shaped is null));
    }

    [Fact]
    public void ManyDifferentNumbersMakeFewLooks()
    {
        SetColumn([.. Enumerable.Range(0, 1000).Select(i => (object?)(i * 1.001))]);
        Add(Rule("colorScale", Scale(MinMax, TwoColours)));
        var shown = Show();

        var looks = Enumerable.Range(0, 1000).Select(shown.Look).ToHashSet(ReferenceEqualityComparer.Instance);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var again = 0;
        for (var row = 0; row < 1000; row++)
        {
            again += looks.Contains(shown.Look(row)) ? 1 : 0;
        }

        Assert.InRange(looks.Count, 200, 600);
        Assert.Equal(1000, again);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 10_000);
    }

    [Fact]
    public void ScalesOverTheSameCellsShareTheWorkOfPrepare()
    {
        for (var row = 0; row < 100_000; row++)
        {
            _sheet.SetValue(new CellRef(row, 0), CellValue.Num(row * 7919 % 100_003));
        }

        _sheet.ConditionalFormats.Add(new ConditionalFormat(
            [Range("A1:A1048576")],
            [.. Enumerable.Range(1, 250).Select(i => Rule("colorScale", Scale("<cfvo type=\"min\"/><cfvo type=\"percentile\" val=\"30\"/><cfvo type=\"max\"/>", "<color rgb=\"FFFF0000\"/><color rgb=\"FFFFFF00\"/><color rgb=\"FF00B050\"/>"), i))]));
        var watch = Stopwatch.StartNew();

        var shown = Show();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"{watch.Elapsed}");
        Assert.Equal(100_000, shown.Rules.PreparedCells);
        Assert.Equal(0, shown.Rules.SkippedRules);
    }

    [Theory]
    [InlineData("generated-conditions", 1)]
    [InlineData("generated-extensions", 0)]
    public void TheRulesOfAReadFileAreUnderstood(string id, int skipped)
    {
        using var file = XlsxFile.Open(Path.Combine(TestData.Root, "testdata", "sheets-corpus", id, id + ".xlsx"));
        file.ReadAll(TestContext.Current.CancellationToken);
        var sheet = file.Workbook.Sheets.First(s => s.ConditionalFormats.Count > 0);
        var rules = new ConditionalRules(GridSheet.Capture(file.Workbook, sheet, int.MaxValue), new CellStyles(file.Workbook.Styles, null, s_english), new DateOnly(2026, 12, 24));
        rules.Prepare(CancellationToken.None);

        // What is left is a rule with a formula.
        Assert.Equal(skipped, rules.SkippedRules);
    }
}
