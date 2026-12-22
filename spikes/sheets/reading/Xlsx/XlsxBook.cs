using System.Globalization;
using Engine.Common;
using Engine.CSharp.Store;
using ReadBench.Shared;

namespace ReadBench.Xlsx;

/// <summary>A workbook as the XLSX readers fill it: the cells in one column store, per sheet its styles and formulas.</summary>
public sealed class XlsxBook
{
    public ColumnStore Store { get; } = new();
    public List<XlsxSheet> Sheets { get; } = [];
    /// <summary>The sheet shown first (workbookView activeTab, 0 when absent).</summary>
    public int ActiveSheet { get; set; }
    public XlsxStyles Styles { get; set; } = new([], []);
    /// <summary>The package part of the shared strings, null when the file has none.</summary>
    public string? SharedStringsPart { get; set; }

    public XlsxSheet Add(string name, string part)
    {
        var s = new XlsxSheet(name, part, Store.AddSheet(name));
        Sheets.Add(s);
        return s;
    }

    /// <summary>The cell as the checks compare it: value, style index and formula text (shared formulas expanded).</summary>
    public (CellValue Value, int Style, string? Formula) Cell(int sheet, int row, int col)
    {
        var s = Sheets[sheet];
        var v = Store.Get(s.StoreSheet, row, col);
        int f = Store.FormulaAt(s.StoreSheet, row, col);
        return (v, s.Styles.Get(row, col), f < 0 ? null : s.Formulas.TextOf(f, row, col));
    }
}

public sealed class XlsxSheet(string name, string part, int storeSheet)
{
    public string Name { get; } = name;
    /// <summary>The part name in the package, e.g. "/xl/worksheets/sheet1.xml".</summary>
    public string Part { get; } = part;
    public int StoreSheet { get; } = storeSheet;
    public StyleColumns Styles { get; } = new();
    public FormulaTable Formulas { get; } = new();
    public bool Loaded { get; set; }
    /// <summary>One past the last row and column holding a cell.</summary>
    public int Rows { get; set; }
    public int Cols { get; set; }
}

/// <summary>
/// The formulas of a sheet: one entry per written formula. A shared formula (<c>t="shared"</c>) is one entry for the whole
/// group, written on its master cell; every cell of the group holds the group's id, and <see cref="TextOf"/> expands its own
/// text by moving the relative references (<c>FormulaShift</c> of spike 1). So the reader keeps one entry per group, as the
/// engine keeps one parsed tree per group, and a cell's text is made when it is asked for.
/// </summary>
public sealed class FormulaTable
{
    readonly List<(string Text, int Row, int Col, bool Shared)> _entries = [];
    readonly Dictionary<int, int> _sharedBySi = [];

    public int Count => _entries.Count;

    public int AddPlain(string text, int row, int col)
    {
        _entries.Add((text, row, col, false));
        return _entries.Count - 1;
    }

    public int AddMaster(int si, string text, int row, int col)
    {
        _entries.Add((text, row, col, true));
        _sharedBySi[si] = _entries.Count - 1;
        return _entries.Count - 1;
    }

    /// <summary>The group of a follower cell, -1 when its master was not read (a broken file: the cell keeps its value only).</summary>
    public int Follower(int si) => _sharedBySi.TryGetValue(si, out int id) ? id : -1;

    public string TextOf(int id, int row, int col)
    {
        var e = _entries[id];
        return e.Shared ? FormulaShift.Shift(e.Text, row - e.Row, col - e.Col) : e.Text;
    }
}

/// <summary>Enough of the styles part to tell a date: per cell format (cellXfs) whether its number format shows a date or time.</summary>
public sealed class XlsxStyles(bool[] dateXf, int[] numFmtIds)
{
    public bool[] DateXf { get; } = dateXf;
    public int[] NumFmtIds { get; } = numFmtIds;

    public bool IsDate(int style) => style >= 0 && style < DateXf.Length && DateXf[style];

    public static XlsxStyles From(List<int> xfNumFmt, Dictionary<int, string> customFormats)
    {
        var date = new bool[xfNumFmt.Count];
        for (int i = 0; i < date.Length; i++)
        {
            int id = xfNumFmt[i];
            date[i] = customFormats.TryGetValue(id, out var code) ? IsDateCode(code) : IsBuiltInDate(id);
        }
        return new XlsxStyles(date, [.. xfNumFmt]);
    }

    /// <summary>Excel's built-in date and time formats: 14 to 22 and 45 to 47.</summary>
    public static bool IsBuiltInDate(int id) => id is >= 14 and <= 22 or >= 45 and <= 47;

    /// <summary>A custom code shows a date or time when it has d, m, y, h or s outside quotes, brackets and escapes.</summary>
    public static bool IsDateCode(string code)
    {
        bool quoted = false;
        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            if (quoted) { if (c == '"') quoted = false; continue; }
            if (c == '"') { quoted = true; continue; }
            if (c == '\\' || c == '_' || c == '*') { i++; continue; }
            if (c == '[') { int e = code.IndexOf(']', i); if (e < 0) break; i = e; continue; }
            if (c == ';') break;   // the first section decides
            if ("dDmMyYhHsS".Contains(c)) return true;
        }
        return false;
    }
}

/// <summary>
/// The shared strings, read lazily: an index asked for pulls items from the source until it is there. The first screen asks
/// only for the strings of its rows; a writer like Excel numbers strings in the order they first appear, so that is the head of
/// the part. Each item is put into the store's string pool once; cells hold the pool id.
/// </summary>
public sealed class LazySharedStrings(ColumnStore store, Func<string?>? next)
{
    int[] _ids = new int[1024];
    int _count;
    bool _done = next is null;

    public int Count => _count;
    public bool Done => _done;

    public int PoolId(int index)
    {
        while (index >= _count && !_done) Pull();
        return index >= 0 && index < _count ? _ids[index] : -1;
    }

    public void ReadAll()
    {
        while (!_done) Pull();
    }

    void Pull()
    {
#if PROFILE
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        var s = next!();
#if PROFILE
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        Prof.SstReadTicks += t1 - t0;
#endif
        if (s is null) { _done = true; return; }
        if (_count == _ids.Length) Array.Resize(ref _ids, _ids.Length * 2);
        _ids[_count++] = store.Strings.Intern(s);
#if PROFILE
        Prof.SstInternTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t1;
        Prof.SstItems++;
#endif
    }
}

/// <summary>Where both readers put a cell: straight into the store's blocks (one cached block per column), the style beside it.</summary>
sealed class CellSink(XlsxBook book, XlsxSheet sheet, LazySharedStrings sst)
{
    readonly BulkSheet _bulk = new(book.Store, sheet.StoreSheet);
    ColumnStore.Block?[] _block = new ColumnStore.Block?[32];
    int[] _blockIndex = Fill(32);
    public readonly XlsxSheet Sheet = sheet;
    public readonly LazySharedStrings Strings = sst;
    int _maxRow = -1, _maxCol = -1;

    static int[] Fill(int n) { var a = new int[n]; Array.Fill(a, -1); return a; }

    ColumnStore.Block Block(int row, int col)
    {
        if (col >= _block.Length)
        {
            int n = Math.Max(col + 1, _block.Length * 2);
            Array.Resize(ref _block, n);
            int old = _blockIndex.Length;
            Array.Resize(ref _blockIndex, n);
            for (int i = old; i < n; i++) _blockIndex[i] = -1;
        }
        int bi = row >> ColumnStore.Shift;
        if (_blockIndex[col] != bi) { _block[col] = _bulk.Block(row, col); _blockIndex[col] = bi; }
        if (row > _maxRow) _maxRow = row;
        if (col > _maxCol) _maxCol = col;
        return _block[col]!;
    }

    public void Number(int row, int col, double v) => BulkSheet.Number(Block(row, col), row & ColumnStore.Mask, v);
    public void Bool(int row, int col, bool v) => BulkSheet.Bool(Block(row, col), row & ColumnStore.Mask, v);
    public void Error(int row, int col, ErrorKind e) => BulkSheet.Error(Block(row, col), row & ColumnStore.Mask, e);
    public void Text(int row, int col, string s) => BulkSheet.Text(Block(row, col), row & ColumnStore.Mask, book.Store.Strings.Intern(s));

    public void Shared(int row, int col, int index)
    {
        int id = Strings.PoolId(index);
        if (id < 0) Error(row, col, ErrorKind.Ref);   // an index past the table: a broken file, shown as #REF!
        else BulkSheet.Text(Block(row, col), row & ColumnStore.Mask, id);
    }

    public void Style(int row, int col, int style)
    {
        if (style == 0) return;
        Sheet.Styles.Set(row, col, style);
        Block(row, col);   // a styled empty cell still counts for the extent
    }

    public void Formula(int row, int col, int id)
    {
        if (id >= 0) BulkSheet.Formula(Block(row, col), row & ColumnStore.Mask, id);
    }

    public void Finish()
    {
        Sheet.Rows = _maxRow + 1;
        Sheet.Cols = _maxCol + 1;
        _bulk.Finish(Sheet.Rows, Sheet.Cols);
    }

    public static ErrorKind ErrorOf(ReadOnlySpan<char> s) => ErrorText.Parse(s);

    public static bool TryNumber(ReadOnlySpan<char> s, out double d) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d);

    /// <summary>A cell's value from its type attribute and the text of its v element (numbers parsed from the span).</summary>
    public void Value(int row, int col, CellType type, ReadOnlySpan<char> v)
    {
        switch (type)
        {
            case CellType.Number:
                if (v.Length == 0) return;
                if (TryNumber(v, out double d)) Number(row, col, d); else Text(row, col, new string(v));
                return;
            case CellType.Shared:
                if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx)) Shared(row, col, idx);
                return;
            case CellType.Str: Text(row, col, new string(v)); return;
            case CellType.Bool: Bool(row, col, v.Length == 1 ? v[0] == '1' : v.Equals("true", StringComparison.OrdinalIgnoreCase)); return;
            case CellType.Error: Error(row, col, ErrorOf(v)); return;
            case CellType.Date:
                // ISO 8601 date in a cell (t="d", rare): kept as its text
                Text(row, col, new string(v));
                return;
        }
    }
}

/// <summary>The t attribute of a cell.</summary>
public enum CellType : byte { Number, Shared, Str, InlineStr, Bool, Error, Date }

static class CellTypes
{
    public static CellType Parse(ReadOnlySpan<char> t) => t switch
    {
        "s" => CellType.Shared,
        "str" => CellType.Str,
        "inlineStr" => CellType.InlineStr,
        "b" => CellType.Bool,
        "e" => CellType.Error,
        "d" => CellType.Date,
        _ => CellType.Number,
    };
}
