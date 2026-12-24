using System.Globalization;
using System.IO.Compression;
using Raffica.Fonts;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using SheetsCorpus;
using SkiaSharp;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

/// <summary>Every sheet of the corpus goes through the whole way from the file to the picture.</summary>
public sealed class CorpusFrameTests
{
    private const int Width = 960;
    private const int Height = 540;

    // A colour that no sheet of the corpus has.
    private static readonly SKColor s_unpainted = new(0xFF010203);

    private static readonly string s_root = Path.Combine(TestData.Root, "testdata", "sheets-corpus");

    private static IEnumerable<(CorpusEntry Entry, string Path)> Files() =>
        CorpusManifest.Load(s_root).Files.Select(f => (f, CorpusCheck.Resolve(s_root, f.Path)!));

    [Fact]
    public void EveryCorpusSheetBuildsAndPaints()
    {
        var shaper = new TextShaper(FontCatalog.CreateShipped());
        using var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);
        var painter = new GridPainter(GridPalette.Light);
        var painted = 0;
        foreach (var (entry, path) in Files())
        {
            var at = entry.Id;
            try
            {
                var isPainted = false;
                using var file = Open(path, out var workbook);
                for (var i = 0; i < workbook.Sheets.Count; i++)
                {
                    at = $"{entry.Id}, sheet {i + 1}";
                    PaintSheet(workbook, workbook.Sheets[i], shaper, painter, bitmap, canvas);
                    isPainted = true;
                }

                painted += isPainted ? 1 : 0;
            }
            catch (Exception e)
            {
                throw new InvalidOperationException(at, e);
            }
        }

        Assert.InRange(painted, 40, int.MaxValue);
    }

    [Fact]
    public void EveryThemeOfTheCorpusIsRead()
    {
        var themes = 0;
        foreach (var (entry, path) in Files().Where(f => !CorpusEntry.IsCsv(f.Path)))
        {
            using var package = ZipFile.OpenRead(path);
            if (!package.Entries.Any(e => e.FullName.StartsWith("xl/theme/theme", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            using var file = XlsxFile.Open(path);
            Assert.True(file.Workbook.Theme is { Colors.Count: 12, MinorFont.Length: > 0 }, entry.Id);
            themes++;
        }

        Assert.InRange(themes, 20, int.MaxValue);
    }

    private static IDisposable Open(string path, out Workbook workbook)
    {
        if (CorpusEntry.IsCsv(path))
        {
            var csv = CsvFile.Open(path);
            workbook = csv.ReadRest(TestContext.Current.CancellationToken).Workbook;
            return csv;
        }

        var book = XlsxFile.Open(path);
        book.ReadAll(TestContext.Current.CancellationToken);
        workbook = book.Workbook;
        return book;
    }

    private static void PaintSheet(Workbook workbook, Worksheet worksheet, TextShaper shaper, GridPainter painter, SKBitmap bitmap, SKCanvas canvas)
    {
        var sheet = GridSheet.Capture(workbook, worksheet, int.MaxValue);
        var styles = new CellStyles(workbook.Styles, workbook.Theme, CultureInfo.GetCultureInfo("en-US"));
        var rules = new ConditionalRules(sheet, styles, new DateOnly(2026, 12, 24));
        rules.Prepare(TestContext.Current.CancellationToken);
        var font = styles.Default.Font;
        var digit = shaper.MaxDigitWidth(font, (float)(font.SizePt * 96 / 72));
        var first = new CellRef(0, 0);
        var last = new CellRef(Math.Max(0, sheet.UsedRows - 1), Math.Max(0, sheet.UsedColumns - 1));
        foreach (var zoom in (double[])[1, 0.5, 2])
        {
            var geometry = GridGeometry.Of(sheet, zoom, digit);
            var builder = new FrameBuilder(sheet, styles, geometry, shaper, rules);
            foreach (var cell in (CellRef[])[first, last])
            {
                var view = new GridViewport(Width, Height, 0, 0);
                var (x, y) = GridScroll.Reveal(geometry, sheet, view, cell);
                var frame = builder.Build(view with { ScrollX = x, ScrollY = y }, GridSelection.At(cell));
                canvas.Clear(s_unpainted);
                painter.Paint(canvas, frame, 1);

                // Every pixel is painted, and something stands on the ground of the cells and headers: numbers and letters of the headers at least.
                var colors = Colors(bitmap);
                Assert.DoesNotContain(s_unpainted, colors);
                Assert.InRange(colors.Count, 10, int.MaxValue);

                // The view did go to the cell, unless it is hidden.
                var isShown = geometry.Rows.Size(cell.Row) > 0 && geometry.Columns.Size(cell.Col) > 0;
                Assert.Equal(isShown, HasHeader(frame, RegionKind.RowHeaders, cell with { Col = 0 }) && HasHeader(frame, RegionKind.ColumnHeaders, cell with { Row = 0 }));
            }
        }
    }

    private static HashSet<SKColor> Colors(SKBitmap bitmap)
    {
        var colors = new HashSet<SKColor>();
        var last = default(SKColor);
        foreach (var color in bitmap.Pixels)
        {
            if (color != last)
            {
                colors.Add(last = color);
            }
        }

        return colors;
    }

    private static bool HasHeader(GridFrame frame, RegionKind kind, CellRef cell) =>
        frame.Regions.Any(r => r.Kind == kind && r.Cells.Any(c => c.Cell == cell));
}
