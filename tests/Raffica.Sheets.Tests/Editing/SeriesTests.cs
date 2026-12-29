using System.Globalization;
using Raffica.Sheets.Editing.Fill;
using Raffica.Sheets.Model;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>What the fill handle continues, held against the answers of Excel in testdata/sheets-series.</summary>
public sealed class SeriesTests
{
    private static readonly string s_folder = Path.Combine(TestData.Root, "testdata", "sheets-series");

    /// <summary>Where Sheets does something else, on purpose.</summary>
    private static readonly HashSet<string> s_others = new(StringComparer.Ordinal)
    {
        // The numbers get larger than a cell can hold: Excel writes one of them again and again, or 0. Sheets copies the cells from there on.
        "n:1E+300|n:1E+308", "n:1E+308|n:1.5E+308", "n:1E+308|n:0", "n:-1E+308|n:-1.7E+308", "n:1E+308|n:1.5E+308|n:5",

        // Digits of other scripts go on in Excel. Sheets copies the text.
        "t:Item １", "t:Item ١",

        // A year of two digits and one of four: Excel goes on with the years 4026, 6026, 8027 and 1002.
        "t:1. Quartal 26|t:2. Quartal 2026",

        // Excel gets some thousandths of a second away from the times here.
        "n:46380.9@yyyy-mm-dd hh:mm|n:46381.1@yyyy-mm-dd hh:mm",
    };

    [Fact]
    public void EveryProbedSeriesIsExcels()
    {
        var (problems, compared, others) = (new List<string>(), 0, new HashSet<string>(StringComparer.Ordinal));
        foreach (var line in File.ReadAllLines(Path.Combine(s_folder, "excel.tsv")).Where(line => line.Length > 0).Select(line => line.Split('\t')))
        {
            var (isUp, count, answer) = (line[0] is "up" or "left", int.Parse(line[1], CultureInfo.InvariantCulture), line[3]);
            if (answer == "refused")
            {
                continue;
            }

            var styles = new StyleTable();
            styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
            var lanes = line[2].Split("||").Select(lane => lane.Split('|').Select(cell => Read(cell, styles)).ToList()).ToList();
            var expected = answer.Split("||").Select(lane => lane.Split('|')).ToList();
            var (actual, isSame) = (new List<string>(), true);
            var across = Enumerable.Range(0, lanes[0].Count).Select(i => SeriesFill.Together([.. lanes.Select(lane => lane[i].Cell)], germanFirst: true).ToHashSet()).ToList();
            for (var lane = 0; lane < lanes.Count; lane++)
            {
                var (cells, at) = (lanes[lane], lane);
                var series = new SeriesFill([.. cells.Select(cell => cell.Cell)], germanFirst: true, date1904: false, isOnly: lanes.Count == 1, i => across[i].Contains(at));
                Assert.Equal(count, expected[lane].Length);
                for (var i = 0; i < count; i++)
                {
                    var (source, value) = series.At(isUp ? -1 - i : cells.Count + i);
                    var wanted = Read(expected[lane][i], styles);
                    var now = value ?? cells[source].Cell.Value;
                    actual.Add(ShownAs(now) + "@" + cells[source].Format);
                    isSame &= AreSame(wanted.Cell.Value, now) && (wanted.Format == cells[source].Format || wanted.Cell.Value.Kind == CellKind.Empty || cells[source].Cell.Value.Kind == CellKind.Empty)
                        && wanted.Cell.HasFormula == cells[source].Cell.HasFormula;
                }
            }

            compared += count * lanes.Count;
            if (!isSame)
            {
                if (s_others.Contains(line[2]))
                {
                    others.Add(line[2]);
                }
                else
                {
                    problems.Add($"{line[0]} {line[2]}\n  Excel  {answer}\n  Sheets {string.Join('|', actual)}");
                }
            }
        }

        Assert.True(problems.Count == 0, problems.Count + " series\n" + string.Join('\n', problems.Take(60)));
        Assert.Equal(s_others.Order(StringComparer.Ordinal), others.Order(StringComparer.Ordinal));
        Assert.True(compared > 5_000, "Too little was compared to prove anything.");
    }

    // The last digits of a number that is calculated in another order can differ.
    private static bool AreSame(in CellValue expected, in CellValue actual) => expected.Kind == CellKind.Number && actual.Kind == CellKind.Number
        ? Math.Abs(expected.Number - actual.Number) <= Math.Max(Math.Abs(expected.Number), 1) * 2e-14
        : expected.Kind == actual.Kind && ShownAs(expected) == ShownAs(actual);

    private static string ShownAs(in CellValue value) => value.Kind switch
    {
        CellKind.Number => value.Number.ToString("R", CultureInfo.InvariantCulture),
        CellKind.Text => "t:" + value.Text,
        CellKind.Bool => "b:" + (value.Number != 0),
        CellKind.Error => "x:" + value.Error,
        _ => "e:",
    };

    private static (SeriesCell Cell, string Format) Read(string text, StyleTable styles)
    {
        var (kind, content) = (text[0], text[2..]);
        var split = kind == 'n' ? content.IndexOf('@', StringComparison.Ordinal) : -1;
        var format = split < 0 ? string.Empty : content[(split + 1)..];
        var style = format.Length == 0 ? 0 : styles.AddCellFormat(new CellFormat(styles.AddNumberFormat(format), 0, 0, 0, 0, "<xf/>"));
        var value = kind switch
        {
            'n' => CellValue.Num(double.Parse(split < 0 ? content : content[..split], CultureInfo.InvariantCulture)),
            't' => CellValue.Str(content),
            'b' => CellValue.Bool(content == "TRUE"),
            'x' => CellValue.Err(CellError.NA),
            _ => default,
        };
        return (new SeriesCell(value, kind == 'f', SeriesCell.FormatOf(styles, style, CultureInfo.GetCultureInfo("de-DE"))), format);
    }
}
