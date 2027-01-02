using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.Sheets.Xlsx.Writing;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>What the lists of docProps/app.xml cost in a file that is made to be slow. What they say is in <see cref="SheetSaveTests"/>.</summary>
[Collection(WallClockGroup.Name)]
public sealed class AppPropertiesTests
{
    private static readonly XNamespace s_variants = Names.VariantTypes;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ManyKindsOfSheetsAndManyHeadingsAreNotComparedEachWithEach()
    {
        // Every sheet is of a kind of its own, and most headings are of no kind. Compared each with each that is hours.
        const int Sheets = 5_000;
        const int Strangers = 15_000;
        var numbers = Enumerable.Range(0, Sheets).ToList();
        var headings = numbers.Select(i => $"H{i}").Concat(Enumerable.Repeat("None", Strangers)).ToList();
        var titles = numbers.Select(i => $"S{i}").Concat(Enumerable.Repeat("x", Strangers));
        var builder = new XlsxBuilder().Sheet().Part(
            "docProps/app.xml",
            $"<Properties xmlns=\"{Names.AppProperties}\" xmlns:vt=\"{Names.VariantTypes}\"><HeadingPairs><vt:vector>{string.Concat(headings.Select(each => $"<vt:variant><vt:lpstr>{each}</vt:lpstr></vt:variant><vt:variant><vt:i4>1</vt:i4></vt:variant>"))}</vt:vector></HeadingPairs>"
                + $"<TitlesOfParts><vt:vector>{string.Concat(titles.Select(each => $"<vt:lpstr>{each}</vt:lpstr>"))}</vt:vector></TitlesOfParts></Properties>",
            "application/vnd.openxmlformats-officedocument.extended-properties+xml",
            string.Empty,
            Names.AppPropertiesType);
        var list = new StringBuilder();
        foreach (var i in numbers)
        {
            // The first relationship is that of the sheet of the builder.
            builder.Part($"xl/kinds/sheet{i}.xml", "<sheet/>", null, "xl/workbook.xml", $"urn:raffica:kind{i}");
            list.Append(CultureInfo.InvariantCulture, $"<sheet name=\"S{i}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 2}\"/>");
        }

        builder.Part("xl/workbook.xml", $"<workbook xmlns=\"{XlsxBuilder.Main}\" xmlns:r=\"{XlsxBuilder.Rel}\"><sheets>{list}</sheets></workbook>", XlsxBuilder.WorkbookType);
        using var image = new FileImage(builder.Build());
        using var package = PackageIndex.Open(image, XlsxLimits.Default);
        var source = new SaveSource(image, package, XlsxLimits.Default, [.. numbers.Select(i => new SheetId(i))]);

        // Takes less than a second. What takes longer than this goes on beside the next tests until the process ends.
        var properties = await Task.Run(() => AppProperties.Of(source, [.. package.Sheets.Skip(1).Reverse()], new Workbook()), Token).WaitAsync(TimeSpan.FromSeconds(30), Token);

        Assert.NotNull(properties);
        byte[] written;
        using (var target = new MemoryStream())
        {
            properties.Write(target);
            written = target.ToArray();
        }

        Assert.True(properties.Matches(new MemoryStream(written), "/docProps/app.xml", XlsxLimits.Default));
        var texts = XDocument.Load(new MemoryStream(written)).Descendants(s_variants + "lpstr").Select(each => each.Value).ToList();
        Assert.Equal(numbers.Skip(1).Select(i => $"H{i}").Concat(numbers.Skip(1).Select(i => $"S{i}")), texts);
    }
}
