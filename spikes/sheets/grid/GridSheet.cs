using System.Globalization;
using Engine.Common;
using Engine.CSharp.Store;
using ReadBench.Csv;
using ReadBench.Xlsx;

namespace GridSpike;

public enum CellAlign : byte { Left, Right, Center }

/// <summary>A merged area in source cells (0-based, inclusive); its top-left cell holds the value.</summary>
public readonly record struct Merge(int Row1, int Col1, int Row2, int Col2)
{
    public bool Contains(int row, int col) => row >= Row1 && row <= Row2 && col >= Col1 && col <= Col2;
}

/// <summary>How a sheet's cells read as text: the CSV's column types or the XLSX styles.</summary>
public interface ICellFormat
{
    /// <summary>The text of a non-empty cell and how it aligns (General: numbers right, text left, logicals and errors centred).</summary>
    string Shown(int row, int col, in CellValue v, out CellAlign align);
    /// <summary>The font of a cell: 0 regular, 1 bold.</summary>
    int Font(int row, int col);
}

/// <summary>
/// What the grid shows of one sheet: the cells (the column store of spike 1, filled by the readers of spike 2), the column widths and
/// custom row heights in DIPs, the frozen rows and columns, the merged areas, the colour rules and the cell format. The UI thread reads
/// it while it builds a snapshot; the render thread never does.
/// </summary>
public sealed class GridSheet
{
    public const double DefaultRowHeight = 20;     // 15 pt at 96 dpi, Excel's default for Calibri 11
    public const double DefaultColumnWidth = 64;   // 8.43 characters, Excel's default

    public required string Name { get; init; }
    public required ColumnStore Store { get; init; }
    public int Sheet { get; init; }
    public required ICellFormat Format { get; init; }
    /// <summary>One past the last used row and column.</summary>
    public int Rows { get; init; }
    public int Cols { get; init; }
    public double[] ColumnWidths { get; init; } = [];
    public Dictionary<int, double> RowHeights { get; init; } = new();
    public int FrozenRows { get; init; } = 1;
    public int FrozenCols { get; init; } = 1;
    /// <summary>Sorted by first row.</summary>
    public List<Merge> Merges { get; init; } = [];
    public ColourRules Rules { get; init; } = ColourRules.None;

    public double ColumnWidth(int col) => col < ColumnWidths.Length && ColumnWidths[col] > 0 ? ColumnWidths[col] : DefaultColumnWidth;

    /// <summary>Excel's column width (characters of the maximum digit width, padding included) in pixels at 96 dpi for Calibri 11 (digit width 7).</summary>
    public static double ExcelWidthToDip(double width) => Math.Truncate((256 * width + Math.Truncate(128.0 / 7)) / 256 * 7);

    /// <summary>The widths of the generator's rules workbook (columns A to P), used for the firewall CSV too, which carries none.</summary>
    public static readonly double[] FirewallWidths = [12, 30, 9, 9, 12, 24, 12, 24, 14, 12, 10, 14, 10, 12, 12, 40];

    public static GridSheet Load(string path, bool demoMerges = true, bool duplicates = true)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".csv" or ".txt" => LoadCsv(path, demoMerges, duplicates),
            ".xlsx" => LoadXlsx(path),
            _ => throw new ArgumentException("not a CSV or XLSX file: " + Path.GetFileName(path)),
        };
    }

    static bool IsFirewallLayout(ColumnStore store, int sheet) =>
        store.Get(sheet, 0, 3).Text == "action" && store.Get(sheet, 0, 5).Text == "source address" && store.Get(sheet, 0, 12).Text == "hit count";

    public static GridSheet LoadCsv(string path, bool demoMerges = true, bool duplicates = true)
    {
        using var reader = CsvReader.Open(path);
        reader.ReadFirstScreen();
        var t = reader.ReadRest();
        bool firewall = IsFirewallLayout(t.Store, t.Sheet);
        return new GridSheet
        {
            Name = Path.GetFileName(path),
            Store = t.Store,
            Sheet = t.Sheet,
            Format = new CsvFormat(t),
            Rows = t.Rows,
            Cols = t.Cols,
            ColumnWidths = firewall ? [.. FirewallWidths.Select(ExcelWidthToDip)] : [],
            Rules = firewall ? ColourRules.Firewall(t.Rows - 1, duplicates) : ColourRules.None,
            Merges = demoMerges && firewall ? DemoMerges(t.Rows) : [],
        };
    }

    /// <summary>
    /// The spike's merged areas (the test files have none): B3:D3 and O5:P7 on the first screen, then every 1,000th row the last-hit and
    /// created columns N:O, so scrolling the large file meets merges all the way down.
    /// </summary>
    public static List<Merge> DemoMerges(int rows)
    {
        var list = new List<Merge> { new(2, 1, 2, 3), new(4, 14, 6, 15) };
        for (int r = 1000; r + 1 < rows; r += 1000) list.Add(new(r, 13, r + 1, 14));
        return list;
    }

    public static GridSheet LoadXlsx(string path)
    {
        using var reader = SpanXlsxReader.Open(path);
        var book = reader.Book;
        reader.LoadSheet(book.ActiveSheet);
        reader.Rest();
        var sheet = book.Sheets[book.ActiveSheet];
        var extras = XlsxExtras.Read(path, sheet.Part);
        int rows = book.Store.RowCount(sheet.StoreSheet), cols = book.Store.ColCount(sheet.StoreSheet);
        return new GridSheet
        {
            Name = Path.GetFileName(path),
            Store = book.Store,
            Sheet = sheet.StoreSheet,
            Format = new XlsxFormat(sheet, extras),
            Rows = rows,
            Cols = cols,
            ColumnWidths = extras.ColumnWidths,
            RowHeights = extras.RowHeights,
            FrozenRows = extras.FrozenRows,
            FrozenCols = extras.FrozenCols,
            Merges = [.. extras.Merges.OrderBy(m => m.Row1)],
            Rules = extras.Rules,
        };
    }

    /// <summary>Excel's General format, as far as the spike goes: integers up to 11 digits as they are, else 10 significant digits, scientific outside 1e-9 to 1e11.</summary>
    public static string General(double v)
    {
        if (v == 0) return "0";
        double a = Math.Abs(v);
        if (a >= 1e11 || a < 1e-9) return v.ToString("0.#####E+00", CultureInfo.InvariantCulture);
        if (v == Math.Floor(v)) return v.ToString("0", CultureInfo.InvariantCulture);
        return v.ToString("G10", CultureInfo.InvariantCulture);
    }

    public static string ShowText(string t) => t.Contains('\n') || t.Contains('\r') ? t.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ') : t;

    public static string ShowError(ErrorKind e) => e switch
    {
        ErrorKind.Null => "#NULL!", ErrorKind.Div0 => "#DIV/0!", ErrorKind.Value => "#VALUE!", ErrorKind.Ref => "#REF!",
        ErrorKind.Name => "#NAME?", ErrorKind.Num => "#NUM!", ErrorKind.NA => "#N/A", ErrorKind.Spill => "#SPILL!", ErrorKind.Calc => "#CALC!",
        _ => "#ERROR",
    };
}

/// <summary>A CSV's cells: the reader's column types (number, date, logical) give the shown text; the header row is bold.</summary>
public sealed class CsvFormat(CsvTable table) : ICellFormat
{
    public string Shown(int row, int col, in CellValue v, out CellAlign align)
    {
        switch (v.Kind)
        {
            case CellKind.Text: align = CellAlign.Left; return GridSheet.ShowText(v.Text ?? "");
            case CellKind.Number:
                align = CellAlign.Right;
                var type = table.TypeOf(col);
                return type is ColumnType.Number or ColumnType.Date
                    ? ColumnTyper.Show(type, table.DateStyles[col], v.Number, table.Format.DecimalMark)
                    : GridSheet.General(v.Number);
            case CellKind.Bool: align = CellAlign.Center; return v.Number != 0 ? "TRUE" : "FALSE";
            case CellKind.Error: align = CellAlign.Center; return GridSheet.ShowError(v.Error);
            default: align = CellAlign.Left; return "";
        }
    }

    public int Font(int row, int col) => row == 0 ? 1 : 0;
}

/// <summary>An XLSX sheet's cells: General, the date formats 14 to 22 (shown as ISO dates, a call) and the bold font of a cell format.</summary>
public sealed class XlsxFormat(XlsxSheet sheet, XlsxExtras extras) : ICellFormat
{
    public string Shown(int row, int col, in CellValue v, out CellAlign align)
    {
        switch (v.Kind)
        {
            case CellKind.Text: align = CellAlign.Left; return GridSheet.ShowText(v.Text ?? "");
            case CellKind.Number:
                {
                    align = CellAlign.Right;
                    int style = sheet.Styles.Get(row, col);
                    int fmt = style < extras.NumFmtIds.Length ? extras.NumFmtIds[style] : 0;
                    if (fmt is >= 14 and <= 17 && v.Number >= 1) return Date(v.Number).ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture);
                    if (fmt == 22 && v.Number >= 1) return Date(v.Number).ToString("yyyy'-'MM'-'dd HH':'mm", CultureInfo.InvariantCulture);
                    return GridSheet.General(v.Number);
                }
            case CellKind.Bool: align = CellAlign.Center; return v.Number != 0 ? "TRUE" : "FALSE";
            case CellKind.Error: align = CellAlign.Center; return GridSheet.ShowError(v.Error);
            default: align = CellAlign.Left; return "";
        }
    }

    static DateTime Date(double serial) => new DateTime(1899, 12, 30).AddDays(serial);

    public int Font(int row, int col)
    {
        int style = sheet.Styles.Get(row, col);
        return style < extras.BoldXf.Length && extras.BoldXf[style] ? 1 : 0;
    }
}
