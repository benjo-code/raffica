using System.Globalization;
using System.Text;
using System.Xml;
using Engine.Common;

namespace ReadBench.Xlsx;

/// <summary>The surface the timed runs drive: the first screen of the active sheet, then the rest.</summary>
public interface IXlsxReader : IDisposable
{
    string Name { get; }
    /// <summary>Reads the active sheet up to (not including) row index <paramref name="rows"/> (0-based), with every string and style those rows need.</summary>
    void FirstScreen(int rows);
    /// <summary>Reads the rest of the active sheet and the rest of the shared strings.</summary>
    void Rest();
}

/// <summary>
/// The hand-written reader: <c>System.IO.Packaging</c> for the parts, one <c>XmlReader</c> per part with an atomized name table
/// (element and attribute names are compared by reference), numbers, cell references and style indices parsed from the span
/// of the reader's value (no <c>double</c>, <c>int</c> or reference object goes through a parser that wants a string of its
/// own), shared strings read lazily (only as far as the rows read need them), cells written straight into the column store's
/// blocks. The active sheet is read first; <see cref="LoadSheet"/> reads another one when it is asked for.
///
/// The first version copied attribute and cell values into a reused char buffer with <c>ReadAttributeValue</c> and
/// <c>ReadValueChunk</c> to avoid a string per value; inside <c>XmlTextReaderImpl</c> that made the string anyway and added a
/// node and a mode switch per value, and the whole sheet took 2.24 times the raw pass. The optimisation round reads
/// <c>XmlReader.Value</c> instead (README, "Optimisation round").
/// </summary>
public sealed class SpanXlsxReader : IXlsxReader
{
    readonly PackageIndex _pkg;
    readonly XmlReaderSettings _settings;
    readonly NameTable _names = new();
    readonly object _main, _row, _c, _r, _t, _s, _v, _f, _is, _si, _rPh, _si2, _ref, _numFmt, _numFmtId, _formatCode, _xf, _cellXfs;
    readonly LazySharedStrings _sst;
    XmlReader? _sstReader;
    readonly Cursor?[] _cursors;

    public string Name => "span";
    public XlsxBook Book { get; } = new();

    SpanXlsxReader(string path)
    {
        _main = _names.Add("http://schemas.openxmlformats.org/spreadsheetml/2006/main");
        _row = _names.Add("row"); _c = _names.Add("c"); _r = _names.Add("r"); _t = _names.Add("t"); _s = _names.Add("s");
        _v = _names.Add("v"); _f = _names.Add("f"); _is = _names.Add("is"); _si = _names.Add("si"); _rPh = _names.Add("rPh");
        _si2 = _si; _ref = _names.Add("ref"); _numFmt = _names.Add("numFmt"); _numFmtId = _names.Add("numFmtId");
        _formatCode = _names.Add("formatCode"); _xf = _names.Add("xf"); _cellXfs = _names.Add("cellXfs");
        _settings = PackageIndex.Settings(_names);
        _pkg = PackageIndex.Open(path, _settings);
        foreach (var (name, part) in _pkg.Sheets) Book.Add(name, part.OriginalString);
        Book.ActiveSheet = _pkg.ActiveTab;
        Book.SharedStringsPart = _pkg.SharedStrings?.OriginalString;
        Book.Styles = _pkg.Styles is null ? new XlsxStyles([], []) : ReadStyles(_pkg.Styles);
        _sst = new LazySharedStrings(Book.Store, _pkg.SharedStrings is null ? null : NextSharedString);
        _cursors = new Cursor?[Book.Sheets.Count];
    }

    public static SpanXlsxReader Open(string path) => new(path);

    public void Dispose()
    {
        _sstReader?.Dispose();
        foreach (var c in _cursors) c?.Reader.Dispose();
        _pkg.Dispose();
    }

    public void FirstScreen(int rows) => ReadTo(Book.ActiveSheet, rows);

    public void Rest()
    {
        ReadTo(Book.ActiveSheet, int.MaxValue);
        _sst.ReadAll();
    }

    /// <summary>Reads a whole sheet (the active one or another, on demand).</summary>
    public void LoadSheet(int sheet) => ReadTo(sheet, int.MaxValue);

    public void LoadAll()
    {
        for (int i = 0; i < Book.Sheets.Count; i++) LoadSheet(i);
        _sst.ReadAll();
    }

    // ---- styles -----------------------------------------------------------------------------------------------------

    XlsxStyles ReadStyles(Uri part)
    {
        var xfs = new List<int>();
        var custom = new Dictionary<int, string>();
        using var r = XmlReader.Create(_pkg.Open(part), _settings);
        int cellXfsDepth = -1;
        while (r.Read())
        {
            if (r.NodeType == XmlNodeType.EndElement && (object)r.LocalName == _cellXfs) { cellXfsDepth = -1; continue; }
            if (r.NodeType != XmlNodeType.Element) continue;
            object n = r.LocalName;
            if (n == _cellXfs) { if (!r.IsEmptyElement) cellXfsDepth = r.Depth; }
            else if (n == _xf && cellXfsDepth >= 0 && r.Depth == cellXfsDepth + 1)
                xfs.Add(int.TryParse(r.GetAttribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) ? id : 0);
            else if (n == _numFmt && int.TryParse(r.GetAttribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fid))
                custom[fid] = r.GetAttribute("formatCode") ?? "";
        }
        return XlsxStyles.From(xfs, custom);
    }

    // ---- shared strings ---------------------------------------------------------------------------------------------

    string? NextSharedString()
    {
        var r = _sstReader ??= XmlReader.Create(_pkg.Open(_pkg.SharedStrings!), _settings);
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element || (object)r.LocalName != _si) continue;
            return ReadStringItem(r);
        }
        return null;
    }

    /// <summary>The text of an si or is element: every t not inside rPh (phonetic runs), concatenated. The reader ends on its end tag.</summary>
    string ReadStringItem(XmlReader r)
    {
        if (r.IsEmptyElement) return "";
        int depth = r.Depth;
        string? single = null;
        StringBuilder? sb = null;
        bool inT = false;
        int rph = -1;
        while (r.Read())
        {
            var type = r.NodeType;
            if (type == XmlNodeType.EndElement)
            {
                if (r.Depth == depth) break;
                object n = r.LocalName;
                if (n == _t) inT = false;
                else if (n == _rPh && r.Depth == rph) rph = -1;
                continue;
            }
            if (type == XmlNodeType.Element)
            {
                object n = r.LocalName;
                if (n == _rPh && !r.IsEmptyElement) rph = r.Depth;
                else if (n == _t && !r.IsEmptyElement) inT = rph < 0;
                continue;
            }
            if (inT && type is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                var value = r.Value;
                if (single is null && sb is null) single = value;
                else { sb ??= new StringBuilder(single); single = null; sb.Append(value); }
            }
        }
        return sb?.ToString() ?? single ?? "";
    }

    // ---- sheets -----------------------------------------------------------------------------------------------------

    sealed class Cursor(XmlReader reader, CellSink sink)
    {
        public readonly XmlReader Reader = reader;
        public readonly CellSink Sink = sink;
        public bool Pending, Done;
        public int Row = -1, Col = -1;
    }

    void ReadTo(int sheet, int stopRow)
    {
        var s = Book.Sheets[sheet];
        var cur = _cursors[sheet];
        if (cur is null)
        {
            var reader = XmlReader.Create(_pkg.Open(new Uri(s.Part, UriKind.Relative)), _settings);
            cur = _cursors[sheet] = new Cursor(reader, new CellSink(Book, s, _sst));
        }
        if (cur.Done) return;
        ReadRows(cur, stopRow);
        cur.Sink.Finish();
        if (cur.Done) s.Loaded = true;
    }

    /// <summary>Reads cells until a row with index &gt;= <paramref name="stopRow"/> starts (it stays pending) or the part ends.</summary>
    void ReadRows(Cursor cur, int stopRow)
    {
        var r = cur.Reader;
        while (cur.Pending || r.Read())
        {
            cur.Pending = false;
            if (r.NodeType != XmlNodeType.Element || (object)r.NamespaceURI != _main) continue;
            object n = r.LocalName;
            if (n == _c) { ReadCell(cur); continue; }
            if (n != _row) continue;
            int row = cur.Row + 1;
            if (r.MoveToFirstAttribute())
            {
                do
                {
                    if ((object)r.LocalName == _r && r.NamespaceURI.Length == 0)
                    {
                        var span = AttributeChars(r);
                        if (int.TryParse(span, NumberStyles.None, CultureInfo.InvariantCulture, out int rr) && rr >= 1) row = rr - 1;
                    }
                } while (r.MoveToNextAttribute());
                r.MoveToElement();
            }
            if (row >= stopRow) { cur.Pending = true; return; }
            cur.Row = row;
            cur.Col = -1;
        }
        cur.Done = true;
    }

    /// <summary>
    /// The value of the attribute the reader is on. Its string: <c>XmlReader.ReadAttributeValue</c> (followed by
    /// <c>ReadValueChunk</c>, the first version) builds the same string inside <c>XmlTextReaderImpl</c> and adds a value node
    /// on top, so copying the characters out saved nothing and cost a node per attribute (optimisation round, see README).
    /// </summary>
    static ReadOnlySpan<char> AttributeChars(XmlReader r) => r.Value;

    /// <summary>
    /// The text of the current text node (and of the text nodes right after it); the reader ends on the node after them. A
    /// string per value: <c>ReadValueChunk</c> into a reused buffer (the first version) switched the reader into its chunked
    /// mode for every value and was slower than the short string (optimisation round, see README).
    /// </summary>
    static string TextString(XmlReader r)
    {
        string? single = null;
        StringBuilder? sb = null;
        while (r.NodeType is XmlNodeType.Text or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace or XmlNodeType.CDATA)
        {
            var value = r.Value;
            if (single is null && sb is null) single = value;
            else { sb ??= new StringBuilder(single); single = null; sb.Append(value); }
            if (!r.Read()) break;
        }
        return sb?.ToString() ?? single ?? "";
    }

    void ReadCell(Cursor cur)
    {
        var r = cur.Reader;
        int row = cur.Row, col = cur.Col + 1, style = 0;
        CellType type = CellType.Number;
        if (r.MoveToFirstAttribute())
        {
            do
            {
                object n = r.LocalName;
                if (r.NamespaceURI.Length != 0) continue;
                if (n == _r)
                {
                    if (A1.TryParse(AttributeChars(r), out int pr, out int pc)) { row = pr; col = pc; }
                }
                else if (n == _t) type = CellTypes.Parse(AttributeChars(r));
                else if (n == _s) style = int.TryParse(AttributeChars(r), NumberStyles.None, CultureInfo.InvariantCulture, out int st) ? st : 0;
            } while (r.MoveToNextAttribute());
            r.MoveToElement();
        }
        cur.Row = row;
        cur.Col = col;
        var sink = cur.Sink;
        sink.Style(row, col, style);
        if (r.IsEmptyElement) return;

        int depth = r.Depth;
        bool read = true;
        while (!read || r.Read())
        {
            read = true;
            var nt = r.NodeType;
            if (nt == XmlNodeType.EndElement && r.Depth == depth) break;
            if (nt != XmlNodeType.Element) continue;
            object n = r.LocalName;
            if (n == _v)
            {
                // <v/>: an empty cached value (a formula that gives "" in Excel's own files)
                if (r.IsEmptyElement) { sink.Value(row, col, type, []); continue; }
                r.Read();
                sink.Value(row, col, type, TextString(r));
                // the reader is now on v's end tag
            }
            else if (n == _f) sink.Formula(row, col, ReadFormula(r, row, col, sink.Sheet.Formulas));
            else if (n == _is) sink.Text(row, col, ReadStringItem(r));
        }
    }

    int ReadFormula(XmlReader r, int row, int col, FormulaTable formulas)
    {
        bool shared = false;
        int si = -1;
        if (r.MoveToFirstAttribute())
        {
            do
            {
                object n = r.LocalName;
                if (n == _t) shared = AttributeChars(r).SequenceEqual("shared");
                else if (n == _si2) si = int.TryParse(AttributeChars(r), NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : -1;
            } while (r.MoveToNextAttribute());
            r.MoveToElement();
        }
        string text = "";
        if (!r.IsEmptyElement)
        {
            r.Read();
            if (r.NodeType != XmlNodeType.EndElement) text = TextString(r);
        }
        if (shared && si >= 0) return text.Length > 0 ? formulas.AddMaster(si, text, row, col) : formulas.Follower(si);
        return text.Length > 0 ? formulas.AddPlain(text, row, col) : -1;
    }
}
