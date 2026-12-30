using System.Globalization;
using Raffica.Fonts;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.SheetsApp.Tests.Grid;

/// <summary>A sheet made in code, and what a session would publish of it. Without widths of its own a column is 64 wide and a row 20 high.</summary>
internal sealed class SheetKit
{
    public const int Row = 20;
    public const int Column = 64;

    /// <summary>The height of the column headers, and the width of row numbers of three digits.</summary>
    public const int Top = 20;
    public const int Left = 31;

    private readonly Workbook _workbook = new();
    private CellStyles? _styles;

    public SheetKit() => Sheet = _workbook.AddSheet("S");

    public Worksheet Sheet { get; }

    public static TextShaper Shaper() => new(FontCatalog.CreateShipped(new NoFonts()));

    public static CellRef Cell(string text) => CellRef.TryParse(text, out var cell) ? cell : throw new ArgumentException("Not a cell.", nameof(text));

    public static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("Not a range.", nameof(text));

    /// <summary>A number in each row of the first column.</summary>
    public SheetKit Fill(int rows)
    {
        for (var row = 0; row < rows; row++)
        {
            Sheet.SetValue(new CellRef(row, 0), CellValue.Num(row + 1));
        }

        return this;
    }

    public SheetKit Set(string at, double number)
    {
        Sheet.SetValue(Cell(at), CellValue.Num(number));
        return this;
    }

    public SheetKit Set(string at, CellValue value)
    {
        Sheet.SetValue(Cell(at), value);
        return this;
    }

    /// <summary>Gives a cell one of the built-in number formats.</summary>
    public SheetKit Format(string at, int numberFormat)
    {
        if (_workbook.Styles.CellFormats.Count == 0)
        {
            _workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        }

        Sheet.SetStyle(Cell(at), _workbook.Styles.AddCellFormat(new CellFormat(numberFormat, 0, 0, 0, 0, "<xf/>")));
        return this;
    }

    public SheetKit Format(string at, string code) => Format(at, _workbook.Styles.AddNumberFormat(code));

    public SheetKit Link(string range, string? target = null, string? location = null)
    {
        Sheet.Hyperlinks.Add(new Hyperlink(Range(range), target, location, null, null));
        return this;
    }

    public SheetKit Height(int row, double points, bool isHidden = false)
    {
        Sheet.SetRow(row, new RowInfo(points, true, isHidden, null, 0, false, []));
        return this;
    }

    public SheetScene Scene(int loadedRows = int.MaxValue)
    {
        var sheet = GridSheet.Capture(_workbook, Sheet, loadedRows);
        _styles ??= new CellStyles(_workbook.Styles, null, CultureInfo.InvariantCulture);
        _styles.Take();
        var rules = new ConditionalRules(sheet, _styles, new DateOnly(2026, 12, 25));
        rules.Prepare(CancellationToken.None);

        // As a session does it: the links come with the end of the sheet.
        return new SheetScene(sheet, _styles, rules, sheet.IsComplete ? [.. Sheet.Hyperlinks] : [], Sheet.Formulas.Snapshot(), ViewFacts.None, 0);
    }

    /// <summary>A frame without a view.</summary>
    public GridFrame Frame(GridViewport viewport, GridSelection? selection = null, double zoom = 1)
    {
        var scene = Scene();
        return new FrameBuilder(scene.Sheet, scene.Styles, GridGeometry.Of(scene.Sheet, zoom, 7), Shaper(), scene.Rules).Build(viewport, selection ?? GridSelection.At(default));
    }

    private sealed class NoFonts : ISystemFonts
    {
        public FontFace? Match(string family, bool bold, bool italic) => null;
    }
}
