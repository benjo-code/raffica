using XType = ReadBench.Xlsx.CellType;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Engine.Common;

namespace ReadBench.Xlsx;

/// <summary>
/// The control: the Open XML SDK's own streaming reader (<c>OpenXmlReader</c>) over the sheet and the shared strings, each cell
/// and each string item loaded as an SDK element (<c>LoadCurrentElement</c>), the usual way to read a large sheet with the SDK.
/// The small parts (workbook, styles) are read through the SDK's typed DOM. Fills the same column store through the same
/// sink as <see cref="SpanXlsxReader"/>, so the two differ only in how they read the XML.
/// </summary>
public sealed class SdkXlsxReader : IXlsxReader
{
    readonly SpreadsheetDocument _doc;
    readonly List<WorksheetPart> _parts = [];
    readonly LazySharedStrings _sst;
    OpenXmlReader? _sstReader;
    readonly Cursor?[] _cursors;

    public string Name => "sdk";
    public XlsxBook Book { get; } = new();

    SdkXlsxReader(string path)
    {
        _doc = SpreadsheetDocument.Open(path, false);
        var wb = _doc.WorkbookPart ?? throw new InvalidDataException("no workbook part");
        var workbook = wb.Workbook;
        foreach (var sheet in workbook?.Sheets?.Elements<Sheet>() ?? [])
        {
            var part = (WorksheetPart)wb.GetPartById(sheet.Id!.Value!);
            _parts.Add(part);
            Book.Add(sheet.Name?.Value ?? "", part.Uri.OriginalString);
        }
        int active = (int)(workbook?.BookViews?.GetFirstChild<WorkbookView>()?.ActiveTab?.Value ?? 0);
        Book.ActiveSheet = active < Book.Sheets.Count ? active : 0;
        Book.SharedStringsPart = wb.SharedStringTablePart?.Uri.OriginalString;
        Book.Styles = ReadStyles(wb.WorkbookStylesPart);
        _sst = new LazySharedStrings(Book.Store, wb.SharedStringTablePart is null ? null : NextSharedString);
        _cursors = new Cursor?[Book.Sheets.Count];
    }

    public static SdkXlsxReader Open(string path) => new(path);

    public void Dispose()
    {
        _sstReader?.Dispose();
        foreach (var c in _cursors) c?.Reader.Dispose();
        _doc.Dispose();
    }

    public void FirstScreen(int rows) => ReadTo(Book.ActiveSheet, rows);

    public void Rest()
    {
        ReadTo(Book.ActiveSheet, int.MaxValue);
        _sst.ReadAll();
    }

    public void LoadSheet(int sheet) => ReadTo(sheet, int.MaxValue);

    public void LoadAll()
    {
        for (int i = 0; i < Book.Sheets.Count; i++) LoadSheet(i);
        _sst.ReadAll();
    }

    static XlsxStyles ReadStyles(WorkbookStylesPart? part)
    {
        var xfs = new List<int>();
        var custom = new Dictionary<int, string>();
        var sheet = part?.Stylesheet;
        if (sheet is null) return new XlsxStyles([], []);
        foreach (var f in sheet.NumberingFormats?.Elements<NumberingFormat>() ?? [])
            if (f.NumberFormatId?.Value is { } id) custom[(int)id] = f.FormatCode?.Value ?? "";
        foreach (var xf in sheet.CellFormats?.Elements<CellFormat>() ?? []) xfs.Add((int)(xf.NumberFormatId?.Value ?? 0));
        return XlsxStyles.From(xfs, custom);
    }

    string? NextSharedString()
    {
        _sstReader ??= OpenXmlReader.Create(_doc.WorkbookPart!.SharedStringTablePart!);
        var r = _sstReader;
        while (r.Read())
        {
            if (r.ElementType == typeof(SharedStringItem) && r.IsStartElement)
                return ItemText((SharedStringItem)r.LoadCurrentElement()!);
        }
        return null;
    }

    /// <summary>The text of a string item: its t, or the t of each run; phonetic runs (rPh) are left out.</summary>
    static string ItemText(OpenXmlCompositeElement item)
    {
        string? single = null;
        System.Text.StringBuilder? sb = null;
        foreach (var child in item.ChildElements)
        {
            string? t = child switch
            {
                Text text => text.Text,
                Run run => run.Text?.Text,
                _ => null,
            };
            if (t is null) continue;
            if (single is null && sb is null) single = t;
            else { sb ??= new System.Text.StringBuilder(single); single = null; sb.Append(t); }
        }
        return sb?.ToString() ?? single ?? "";
    }

    sealed class Cursor(OpenXmlReader reader, CellSink sink)
    {
        public readonly OpenXmlReader Reader = reader;
        public readonly CellSink Sink = sink;
        public bool Pending, Done;
        public int Row = -1, Col = -1;
    }

    void ReadTo(int sheet, int stopRow)
    {
        var cur = _cursors[sheet] ??= new Cursor(OpenXmlReader.Create(_parts[sheet]), new CellSink(Book, Book.Sheets[sheet], _sst));
        if (cur.Done) return;
        var r = cur.Reader;
        while (cur.Pending || r.Read())
        {
            cur.Pending = false;
            if (!r.IsStartElement) continue;
            var type = r.ElementType;
            if (type == typeof(Row))
            {
                int row = cur.Row + 1;
                foreach (var a in r.Attributes)
                    if (a.LocalName == "r" && uint.TryParse(a.Value, out uint rr) && rr >= 1) row = (int)rr - 1;
                if (row >= stopRow) { cur.Pending = true; cur.Sink.Finish(); return; }
                cur.Row = row;
                cur.Col = -1;
            }
            else if (type == typeof(Cell)) ReadCell(cur, (Cell)r.LoadCurrentElement()!);
        }
        cur.Done = true;
        cur.Sink.Finish();
        Book.Sheets[sheet].Loaded = true;
    }

    static void ReadCell(Cursor cur, Cell c)
    {
        int row = cur.Row, col = cur.Col + 1;
        if (c.CellReference?.Value is { } reference && A1.TryParse(reference, out int pr, out int pc)) { row = pr; col = pc; }
        cur.Row = row;
        cur.Col = col;
        var sink = cur.Sink;
        sink.Style(row, col, (int)(c.StyleIndex?.Value ?? 0));

        XType type = XType.Number;
        if (c.DataType?.Value is { } dt)
        {
            if (dt == CellValues.SharedString) type = XType.Shared;
            else if (dt == CellValues.String) type = XType.Str;
            else if (dt == CellValues.InlineString) type = XType.InlineStr;
            else if (dt == CellValues.Boolean) type = XType.Bool;
            else if (dt == CellValues.Error) type = XType.Error;
            else if (dt == CellValues.Date) type = XType.Date;
        }
        if (c.CellFormula is { } f)
        {
            var text = f.Text ?? "";
            bool shared = f.FormulaType?.Value == CellFormulaValues.Shared;
            int si = f.SharedIndex?.Value is { } s ? (int)s : -1;
            var formulas = sink.Sheet.Formulas;
            int id = shared && si >= 0
                ? (text.Length > 0 ? formulas.AddMaster(si, text, row, col) : formulas.Follower(si))
                : (text.Length > 0 ? formulas.AddPlain(text, row, col) : -1);
            sink.Formula(row, col, id);
        }
        if (c.CellValue is { } v) sink.Value(row, col, type, (v.Text ?? "").AsSpan());
        else if (c.InlineString is { } inline) sink.Text(row, col, ItemText(inline));
    }
}
