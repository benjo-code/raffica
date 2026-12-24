using System.Diagnostics;
using System.Globalization;
using System.Text;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Xunit;

namespace Raffica.Write.Tests.Hostile;

/// <summary>
/// Numbers in a hostile file reach the layout as they stand: a start of 2147483647 in a lettered list, a font size of 30000 points, a hundred thousand tab stops, every extreme in every length. None of them may cost memory or time
/// in proportion to the number (a label of 82 million letters) or throw.
/// </summary>
public sealed class HostileLayoutTests
{
    private static readonly string[] s_formats =
    [
        "decimal", "decimalZero", "lowerLetter", "upperLetter", "lowerRoman", "upperRoman", "bullet", "none", "ordinal", "cardinalText", "chineseCounting",
    ];

    private static string Level(string format, string start) =>
        $"<w:lvl w:ilvl=\"0\"><w:start w:val=\"{start}\"/><w:numFmt w:val=\"{format}\"/><w:lvlText w:val=\"%1.\"/></w:lvl>";

    private static NumberingLabel?[] Labels(string abstractNum, string numInstance, int count, out long allocated)
    {
        var item = "<w:p><w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr></w:pPr></w:p>";
        var document = LayoutModel.Document(
            string.Concat(Enumerable.Repeat(item, count)),
            LayoutModel.StylesPart("<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"/>"),
            LayoutModel.NumberingPart($"<w:abstractNum w:abstractNumId=\"0\">{abstractNum}</w:abstractNum>{numInstance}"));
        var resolver = new StyleResolver(document.Styles, document.Settings, document.Numbering);
        var paragraphs = Enumerable.Range(0, count).Select(i => resolver.ForParagraph(LayoutModel.Para(document, i))).ToArray();
        var counter = new NumberingCounter(document.Numbering);
        var labels = new NumberingLabel?[count];
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < count; i++)
        {
            labels[i] = counter.Next(paragraphs[i]);
        }

        allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        return labels;
    }

    [Theory]
    [InlineData("2147483647")]
    [InlineData("2147483646")]
    [InlineData("-2147483648")]
    [InlineData("-1")]
    public void AStartNearIntMaxValueLabelsInBoundedMemoryAndTime(string start)
    {
        const string instance = "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num>";
        var watch = Stopwatch.StartNew();
        foreach (var format in s_formats)
        {
            var labels = Labels(Level(format, start), instance, 4, out var allocated);
            Assert.True(allocated < 1_000_000, $"{format} with start {start} allocated {allocated} bytes");
            foreach (var label in labels)
            {
                Assert.NotNull(label);
                Assert.True(label.Text.Length <= 80, $"{format} with start {start} gave a label of {label.Text.Length} characters");
            }
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
    }

    [Theory]
    [InlineData("2147483647")]
    [InlineData("-2147483648")]
    public void AStartOverrideNearTheLimitsLabelsInBoundedMemoryAndTime(string value)
    {
        var instance = $"<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/><w:lvlOverride w:ilvl=\"0\"><w:startOverride w:val=\"{value}\"/></w:lvlOverride></w:num>";
        foreach (var format in s_formats)
        {
            var labels = Labels(Level(format, "1"), instance, 4, out var allocated);
            Assert.True(allocated < 1_000_000, $"{format} with override {value} allocated {allocated} bytes");
            Assert.All(labels, label => Assert.True(label!.Text.Length <= 80));
        }
    }

    [Fact]
    public void ALetterLabelStaysTheSameBelowTheCap()
    {
        const string instance = "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num>";
        var labels = Labels(Level("lowerLetter", "26"), instance, 3, out _);
        Assert.Equal(["z.", "aa.", "bb."], labels.Select(l => l!.Text));
        var capped = Labels(Level("upperLetter", (26 * 64).ToString(CultureInfo.InvariantCulture)), instance, 2, out _);
        Assert.Equal(new string('Z', 64) + ".", capped[0]!.Text);
        Assert.Equal((26 * 64 + 1).ToString(CultureInfo.InvariantCulture) + ".", capped[1]!.Text);
    }

    [Fact]
    public void AFontSizeOutsideWordsRangeIsClamped()
    {
        var expected = new Dictionary<string, float> { ["0"] = 10f, ["1"] = 1f, ["3276"] = 1638f, ["60000"] = 1638f, ["2147483647"] = 1638f };
        foreach (var (halfPoints, points) in expected)
        {
            var body = $"<w:p><w:r><w:rPr><w:sz w:val=\"{halfPoints}\"/></w:rPr><w:t>hello hostile size</w:t></w:r></w:p>" + PageTestKit.Sect();
            var document = LayoutModel.Document(body);
            var resolver = new StyleResolver(document.Styles, document.Settings, document.Numbering);
            var paragraph = LayoutModel.Para(document, 0);
            var run = resolver.ForRun(resolver.ForParagraph(paragraph), paragraph.Inlines.OfType<Run>().First());
            Assert.Equal(points, run.SizePoints);

            var layout = PageTestKit.Complete(body);
            Assert.True(layout.LaidOutPages >= 1);
            _ = layout.Page(0);
        }
    }

    [Fact]
    public void ATabStopFloodIsCappedAt256AndLinear()
    {
        var tabs = new StringBuilder();
        for (var i = 1; i <= 100_000; i++)
        {
            tabs.Append(CultureInfo.InvariantCulture, $"<w:tab w:val=\"left\" w:pos=\"{i}\"/>");
        }

        var body = $"<w:p><w:pPr><w:tabs>{tabs}</w:tabs></w:pPr><w:r><w:t>x</w:t></w:r></w:p>";
        var document = LayoutModel.Document(body);
        var resolver = new StyleResolver(document.Styles, document.Settings, document.Numbering);
        var watch = Stopwatch.StartNew();
        var resolved = resolver.ForParagraph(LayoutModel.Para(document, 0));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"took {watch.Elapsed}");
        Assert.Equal(256, resolved.TabStops.Count);
        Assert.Equal(1f / 20f, resolved.TabStops[0].Position);
    }

    [Fact]
    public void TabStopsKeepTheirMeaningWhenAnotherTabNamesTheSamePlaceOrClearsIt()
    {
        var body = "<w:p><w:pPr><w:tabs><w:tab w:val=\"left\" w:pos=\"1000\"/><w:tab w:val=\"right\" w:pos=\"2000\"/><w:tab w:val=\"center\" w:pos=\"1000\"/><w:tab w:val=\"clear\" w:pos=\"2000\"/><w:tab w:val=\"decimal\" w:pos=\"3000\"/></w:tabs></w:pPr><w:r><w:t>x</w:t></w:r></w:p>";
        var document = LayoutModel.Document(body);
        var resolver = new StyleResolver(document.Styles, document.Settings, document.Numbering);
        var stops = resolver.ForParagraph(LayoutModel.Para(document, 0)).TabStops;
        Assert.Equal([(50f, TabAlignment.Center), (150f, TabAlignment.DecimalPoint)], stops.Select(s => (s.Position, s.Alignment)));
    }

    private static string SweepBody(string v, string page)
    {
        var body = new StringBuilder();
        body.Append(CultureInfo.InvariantCulture, $"<w:p><w:pPr><w:ind w:left=\"{v}\" w:right=\"{v}\" w:firstLine=\"{v}\" w:hanging=\"{v}\" w:start=\"{v}\" w:end=\"{v}\"/><w:spacing w:before=\"{v}\" w:after=\"{v}\" w:line=\"{v}\" w:lineRule=\"auto\"/></w:pPr><w:r><w:t>alpha beta gamma delta epsilon zeta eta theta iota kappa lambda mu</w:t></w:r></w:p>");
        body.Append(CultureInfo.InvariantCulture, $"<w:p><w:pPr><w:spacing w:before=\"{v}\" w:after=\"{v}\" w:line=\"{v}\" w:lineRule=\"exact\"/></w:pPr><w:r><w:t>exact lines of hostile height</w:t></w:r></w:p>");
        body.Append(CultureInfo.InvariantCulture, $"<w:p><w:pPr><w:spacing w:line=\"{v}\" w:lineRule=\"atLeast\"/><w:tabs><w:tab w:val=\"left\" w:pos=\"{v}\"/><w:tab w:val=\"right\" w:leader=\"dot\" w:pos=\"{v}\"/></w:tabs><w:numPr><w:ilvl w:val=\"{v}\"/><w:numId w:val=\"{v}\"/></w:numPr></w:pPr><w:r><w:tab/><w:t>tabbed</w:t><w:tab/><w:t>text</w:t></w:r></w:p>");
        body.Append(CultureInfo.InvariantCulture, $"<w:p><w:pPr><w:outlineLvl w:val=\"{v}\"/></w:pPr><w:r><w:rPr><w:sz w:val=\"{v}\"/><w:szCs w:val=\"{v}\"/><w:spacing w:val=\"{v}\"/><w:position w:val=\"{v}\"/><w:w w:val=\"{v}\"/></w:rPr><w:t>hostile run properties</w:t></w:r></w:p>");
        body.Append(CultureInfo.InvariantCulture, $"<w:p><w:r><w:drawing xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><wp:inline distT=\"{v}\" distB=\"{v}\" distL=\"{v}\" distR=\"{v}\"><wp:extent cx=\"{v}\" cy=\"{v}\"/><wp:docPr id=\"1\" name=\"p\"/><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:pic><pic:nvPicPr><pic:cNvPr id=\"0\" name=\"x\"/><pic:cNvPicPr/></pic:nvPicPr><pic:blipFill><a:blip/></pic:blipFill><pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{v}\" cy=\"{v}\"/></a:xfrm></pic:spPr></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>");
        body.Append(CultureInfo.InvariantCulture, $"<w:p><w:r><w:drawing xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><wp:anchor distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\" simplePos=\"0\" relativeHeight=\"{v}\" behindDoc=\"0\" locked=\"0\" layoutInCell=\"1\" allowOverlap=\"1\"><wp:simplePos x=\"{v}\" y=\"{v}\"/><wp:positionH relativeFrom=\"page\"><wp:posOffset>{v}</wp:posOffset></wp:positionH><wp:positionV relativeFrom=\"paragraph\"><wp:posOffset>{v}</wp:posOffset></wp:positionV><wp:extent cx=\"{v}\" cy=\"{v}\"/><wp:wrapSquare wrapText=\"bothSides\"/><wp:docPr id=\"2\" name=\"q\"/><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:pic><pic:nvPicPr><pic:cNvPr id=\"0\" name=\"x\"/><pic:cNvPicPr/></pic:nvPicPr><pic:blipFill><a:blip/></pic:blipFill><pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{v}\" cy=\"{v}\"/></a:xfrm></pic:spPr></pic:pic></a:graphicData></a:graphic></wp:anchor></w:drawing></w:r><w:r><w:t>text beside an anchored picture of hostile size, long enough to wrap around it and carry on</w:t></w:r></w:p>");
        body.Append(CultureInfo.InvariantCulture, $"<w:tbl><w:tblPr><w:tblW w:w=\"{v}\" w:type=\"dxa\"/><w:tblInd w:w=\"{v}\" w:type=\"dxa\"/><w:tblCellSpacing w:w=\"{v}\" w:type=\"dxa\"/></w:tblPr><w:tblGrid><w:gridCol w:w=\"{v}\"/><w:gridCol w:w=\"{v}\"/><w:gridCol w:w=\"{v}\"/></w:tblGrid>");
        body.Append(CultureInfo.InvariantCulture, $"<w:tr><w:trPr><w:trHeight w:val=\"{v}\" w:hRule=\"exact\"/></w:trPr><w:tc><w:tcPr><w:tcW w:w=\"{v}\" w:type=\"dxa\"/><w:gridSpan w:val=\"{v}\"/><w:vMerge w:val=\"restart\"/></w:tcPr><w:p><w:r><w:t>one</w:t></w:r></w:p></w:tc><w:tc><w:tcPr><w:tcW w:w=\"{v}\" w:type=\"pct\"/><w:vMerge/></w:tcPr><w:p><w:r><w:t>two</w:t></w:r></w:p></w:tc></w:tr>");
        body.Append(CultureInfo.InvariantCulture, $"<w:tr><w:trPr><w:gridBefore w:val=\"{v}\"/><w:gridAfter w:val=\"{v}\"/><w:trHeight w:val=\"{v}\"/></w:trPr><w:tc><w:tcPr><w:tcW w:w=\"{v}\" w:type=\"dxa\"/><w:vMerge/></w:tcPr><w:p><w:r><w:t>three</w:t></w:r></w:p></w:tc><w:tc><w:tcPr><w:gridSpan w:val=\"2\"/></w:tcPr><w:p><w:r><w:t>four</w:t></w:r></w:p></w:tc></w:tr></w:tbl>");
        body.Append("<w:p><w:r><w:t>after the table</w:t></w:r></w:p>");
        body.Append(CultureInfo.InvariantCulture, $"<w:p><w:pPr><w:sectPr>{page}</w:sectPr></w:pPr><w:r><w:t>end of the first section</w:t></w:r></w:p>");
        body.Append("<w:p><w:r><w:t>second section</w:t></w:r></w:p>");
        body.Append(CultureInfo.InvariantCulture, $"<w:sectPr><w:cols w:num=\"{v}\" w:space=\"{v}\"/><w:pgSz w:w=\"{v}\" w:h=\"{v}\"/><w:pgMar w:top=\"{v}\" w:right=\"{v}\" w:bottom=\"{v}\" w:left=\"{v}\" w:header=\"{v}\" w:footer=\"{v}\" w:gutter=\"{v}\"/></w:sectPr>");
        return body.ToString();
    }

    [Theory]
    [InlineData("-2147483648")]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("2147483647")]
    [InlineData("1073741824")]
    [InlineData("65536")]
    public async Task EveryNumericPropertyAtItsExtremesLaysOutInBoundedTime(string value)
    {
        var page = $"<w:cols w:num=\"{value}\"/><w:pgSz w:w=\"{value}\" w:h=\"{value}\"/><w:pgMar w:top=\"{value}\" w:right=\"{value}\" w:bottom=\"{value}\" w:left=\"{value}\" w:header=\"{value}\" w:footer=\"{value}\" w:gutter=\"{value}\"/>";
        var body = SweepBody(value, page);
        var numbering = LayoutModel.NumberingPart($"<w:abstractNum w:abstractNumId=\"0\"><w:lvl w:ilvl=\"0\"><w:start w:val=\"{value}\"/><w:numFmt w:val=\"lowerLetter\"/><w:lvlText w:val=\"%1\"/><w:pPr><w:ind w:left=\"{value}\" w:hanging=\"{value}\"/></w:pPr></w:lvl></w:abstractNum><w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num>");

        var watch = Stopwatch.StartNew();
        var done = Task.Run(() => LayOutAll(body, numbering), TestContext.Current.CancellationToken);
        Assert.Same(done, await Task.WhenAny(done, Task.Delay(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken)));
        await done;
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed} for {value}");
    }

    private static void LayOutAll(string body, string numbering)
    {
        var document = LayoutModel.Document(body, null, numbering);
        var layout = DocumentLayout.Create(document, PageTestKit.ShippedFonts, new LayoutOptions());
        layout.LayOutFirstPage();
        _ = layout.Page(0);
        layout.LayOutRestAsync(null, CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(layout.IsComplete && layout.LaidOutPages >= 1);
        for (var i = 0; i < Math.Min(layout.LaidOutPages, 50); i++)
        {
            _ = layout.Page(i);
        }

        var flow = DocumentLayout.Create(LayoutModel.Document(body, null, numbering), PageTestKit.ShippedFonts, new LayoutOptions(Mode: LayoutMode.Flow));
        flow.LayOutRestAsync(null, CancellationToken.None).GetAwaiter().GetResult();
    }
}
