using System.Globalization;
using Raffica.Fonts;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;
using SkiaSharp;

namespace SheetsBench;

/// <summary>A sheet of a file, read whole and captured, with what builds and paints its frames at the zoom of the file.</summary>
internal sealed class OpenSheet : IDisposable
{
    /// <summary>The view in device independent pixels: 1920 by 1080 pixels at a scale of 1.25.</summary>
    public const int Width = 1536;
    public const int Height = 864;

    private readonly IDisposable _file;
    private readonly FrameBuilder _builder;
    private readonly GridPainter _painter = new(GridPalette.Light);

    private OpenSheet(IDisposable file, Workbook workbook, Worksheet sheet)
    {
        _file = file;
        Sheet = GridSheet.Capture(workbook, sheet, int.MaxValue);
        var styles = new CellStyles(workbook.Styles, workbook.Theme, CultureInfo.GetCultureInfo("en-US"));
        var shaper = new TextShaper(FontCatalog.CreateShipped());
        var font = styles.Default.Font;
        Geometry = GridGeometry.Of(Sheet, Sheet.ZoomPercent / 100.0, shaper.MaxDigitWidth(font, (float)(font.SizePt * 96 / 72)));
        var rules = new ConditionalRules(Sheet, styles, DateOnly.FromDateTime(DateTime.Now));
        rules.Prepare(CancellationToken.None);
        _builder = new FrameBuilder(Sheet, styles, Geometry, shaper, rules);
    }

    public GridSheet Sheet { get; }

    public GridGeometry Geometry { get; }

    /// <param name="file">A workbook or a CSV file.</param>
    /// <param name="number">The sheet, counted from 0; null for the active one.</param>
    public static OpenSheet Read(string file, int? number)
    {
        if (Samples.IsCsv(file))
        {
            var csv = CsvFile.Open(file);
            var workbook = csv.ReadRest().Workbook;
            return new OpenSheet(csv, workbook, workbook.Sheets[number ?? 0]);
        }

        var book = XlsxFile.Open(file);
        book.ReadAll();
        return new OpenSheet(book, book.Workbook, number is { } position ? book.Workbook.Sheets[position] : book.Workbook.Sheet(book.Workbook.ActiveSheet));
    }

    public void Draw(SKCanvas canvas, double x, double y, CellRef selected, float scale) =>
        _painter.Paint(canvas, _builder.Build(new GridViewport(Width, Height, x, y), GridSelection.At(selected)), scale);

    public void Dispose() => _file.Dispose();
}
