using System.Buffers;
using System.Text;
using System.Text.Unicode;
using Engine.Common;
using Engine.CSharp.Store;
using ReadBench.Shared;

namespace ReadBench.Csv;

/// <summary>A CSV import in the column store: the cells, each column's type and the detected format.</summary>
public sealed class CsvTable
{
    public required ColumnStore Store { get; init; }
    public int Sheet { get; init; }
    public required CsvFormat Format { get; init; }
    public required ColumnType[] Types { get; init; }
    public required DateStyle[] DateStyles { get; init; }
    /// <summary>Records read, the header included.</summary>
    public int Rows { get; init; }
    /// <summary>The largest field count of a record.</summary>
    public int Cols { get; init; }
    /// <summary>False for the first screen: the types are those of the rows read so far.</summary>
    public bool Complete { get; init; }
    /// <summary>A pure ASCII head was read as UTF-8 and a later byte showed the file is Windows-1252.</summary>
    public bool FellBackTo1252 { get; init; }
    /// <summary>The file is UTF-8 by its head (or BOM) and a later chunk held an invalid sequence (shown as U+FFFD).</summary>
    public bool InvalidUtf8 { get; init; }
    /// <summary>The parallel chunks did not end where records end (a stray quote): the rest was read sequentially.</summary>
    public bool ReadSequentially { get; init; }
    public int Chunks { get; init; }

    public ColumnType TypeOf(int col) => col < Types.Length ? Types[col] : ColumnType.Empty;

    /// <summary>The text a cell shows. Row 0 is the header.</summary>
    public string Shown(int row, int col)
    {
        var v = Store.Get(Sheet, row, col);
        return v.Kind switch
        {
            CellKind.Empty => "",
            CellKind.Text => v.Text ?? "",
            CellKind.Number when col < Types.Length => ColumnTyper.Show(Types[col], DateStyles[col], v.Number, Format.DecimalMark),
            CellKind.Bool => v.Number != 0 ? "TRUE" : "FALSE",
            _ => v.ToString(),
        };
    }
}

public sealed record CsvReadOptions
{
    /// <summary>Data records of the first screen (the header comes in addition).</summary>
    public int FirstRows { get; init; } = 100;
    /// <summary>Bytes per parallel chunk; 0 picks the rest's size over twice the processor count, within 256 KiB and 16 MiB.</summary>
    public int ChunkBytes { get; init; }
}

/// <summary>
/// The streaming CSV import. <see cref="ReadFirstScreen"/> reads a pooled head buffer, sniffs the format, parses the header and
/// the first 100 records and types them (types of those rows only; the shown text cannot change later, since typing keeps the
/// file's characters). <see cref="ReadRest"/> reads the rest in pooled segments that end at a record boundary found by a
/// quote-aware scan (a line feed with an even number of quotes before it), parses the segments in parallel (fields as slices of
/// the segment, the candidate types per column, UTF-8 validation), decides each column's type over every record, and writes the
/// columns in parallel into a new column store (numbers as doubles, texts deduplicated per column, then put into the store's
/// string pool once each). The first screen's store stays readable until the new one is complete.
/// </summary>
public sealed class CsvReader : IDisposable
{
    readonly Stream _stream;
    readonly long _length;
    readonly CsvReadOptions _o;
    byte[] _head;
    int _headLen;          // bytes of the file in _head (from the file start, the BOM included)
    int _firstEnd;         // the end of the first screen's records in _head
    CsvFormat? _format;
    readonly FieldList _firstFields = new();
    readonly List<int> _firstRecordStarts = [];   // index into _firstFields per record, plus one at the end
    CsvTable? _first;

    CsvReader(Stream stream, long length, CsvReadOptions o)
    {
        _stream = stream;
        _length = length;
        _o = o;
        _head = ArrayPool<byte>.Shared.Rent(CsvSniffer.HeadBytes);
    }

    public static CsvReader Open(string path, CsvReadOptions? options = null)
    {
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        return new CsvReader(fs, fs.Length, options ?? new CsvReadOptions());
    }

    public CsvFormat Format => _format ?? throw new InvalidOperationException("read the first screen first");

    public void Dispose()
    {
        _stream.Dispose();
        if (_head.Length > 0) ArrayPool<byte>.Shared.Return(_head);
        _head = [];
    }

    int Fill(byte[] buffer, int offset, int count)
    {
        int total = 0;
        while (total < count)
        {
            int n = _stream.Read(buffer, offset + total, count - total);
            if (n == 0) break;
            total += n;
        }
        return total;
    }

    // ---- the first screen -------------------------------------------------------------------------------------------

    public CsvTable ReadFirstScreen()
    {
        _headLen = Fill(_head, 0, _head.Length);
        _format = CsvSniffer.Detect(_head.AsSpan(0, _headLen));
        if (_format.Kind is CsvEncodingKind.Utf16LE or CsvEncodingKind.Utf16BE)
            throw new CsvFormatException("UTF-16 text is detected but this spike reads UTF-8 and Windows-1252 only (transcoding is the follow-up)");
        byte sep = (byte)_format.Separator, quote = (byte)_format.Quote;
        int want = 1 + _o.FirstRows;
        while (true)
        {
            bool final = _headLen == _length;
            _firstFields.Clear();
            _firstRecordStarts.Clear();
            var parser = new CsvRecordParser(_head.AsSpan(0, _headLen), sep, quote, final) { Position = _format.BomLength };
            bool needMore = false;
            while (_firstRecordStarts.Count < want)
            {
                int before = _firstFields.Count;
                if (!parser.Next(_firstFields, out bool complete)) break;
                if (!complete) { needMore = true; break; }
                _firstRecordStarts.Add(before);
            }
            if (!needMore || final)
            {
                _firstEnd = parser.Position;
                _firstRecordStarts.Add(_firstFields.Count);
                break;
            }
            // a record longer than the head: read more
            var bigger = ArrayPool<byte>.Shared.Rent(_head.Length * 2);
            Buffer.BlockCopy(_head, 0, bigger, 0, _headLen);
            ArrayPool<byte>.Shared.Return(_head);
            _head = bigger;
            _headLen += Fill(_head, _headLen, _head.Length - _headLen);
        }

        int records = _firstRecordStarts.Count - 1;
        int cols = 0;
        for (int r = 0; r < records; r++) cols = Math.Max(cols, _firstRecordStarts[r + 1] - _firstRecordStarts[r]);
        var flags = new byte[cols];
        Array.Fill(flags, ColumnTyper.AllFlags);
        var data = _head.AsSpan(0, _headLen);
        byte mark = (byte)_format.DecimalMark;
        for (int r = 1; r < records; r++)
            for (int k = _firstRecordStarts[r], c = 0; k < _firstRecordStarts[r + 1]; k++, c++)
            {
                var f = _firstFields.Items[k];
                if (!f.Escaped && !f.Raw) flags[c] = ColumnTyper.Observe(flags[c], data.Slice(f.Start, f.Length), mark);
                else if (f.Length > 0) flags[c] = (byte)((flags[c] | ColumnTyper.SeenFlag) & ~ColumnTyper.AllFlags);
            }
        var types = new ColumnType[cols];
        var styles = new DateStyle[cols];
        for (int c = 0; c < cols; c++) (types[c], styles[c]) = ColumnTyper.Decide(flags[c]);

        var store = new ColumnStore();
        int sheet = store.AddSheet("csv");
        var enc = _format.Encoding;
        for (int r = 0; r < records; r++)
            for (int k = _firstRecordStarts[r], c = 0; k < _firstRecordStarts[r + 1]; k++, c++)
            {
                var f = _firstFields.Items[k];
                if (f.Length == 0 && !f.Quoted) continue;
                var value = r == 0 ? default : Typed(data, f, types[c], styles[c], mark);
                if (value.IsEmpty) value = CellValue.Str(CsvRecordParser.Decode(data, f, enc, quote));
                if (value.Kind == CellKind.Text && value.Text!.Length == 0) continue;
                store.Set(sheet, r, c, value);
            }
        _first = new CsvTable
        {
            Store = store, Sheet = sheet, Format = _format, Types = types, DateStyles = styles,
            Rows = records, Cols = cols, Complete = _firstEnd >= _length, Chunks = 0,
        };
        return _first;
    }

    static CellValue Typed(ReadOnlySpan<byte> data, FieldSlice f, ColumnType type, DateStyle style, byte mark)
    {
        if (f.Escaped || f.Raw || f.Length == 0) return default;
        var s = data.Slice(f.Start, f.Length);
        switch (type)
        {
            case ColumnType.Number: return ColumnTyper.TryNumber(s, mark, out double d) ? CellValue.Num(d) : default;
            case ColumnType.Date: return ColumnTyper.TryDate(s, style, out double serial) ? CellValue.Num(serial) : default;
            case ColumnType.Bool: return ColumnTyper.TryBool(s, out bool b) ? CellValue.Bool(b) : default;
            default: return default;
        }
    }

    // ---- the rest ---------------------------------------------------------------------------------------------------

    /// <summary>One parsed segment: its bytes, its fields and records, the candidate types per column.</summary>
    sealed class Segment
    {
        public byte[] Data = [];
        public int Length;
        public bool Pooled;
        public FieldList Fields = new();
        public int[] RecordStarts = [];   // per record its first field, plus one entry at the end
        public int Records;
        public byte[] Flags = [];
        public int Cols;
        public bool Utf8Valid = true;
        public bool Broken;               // a non-final segment did not end at a record end
        public int FirstRow;
    }

    public CsvTable ReadRest()
    {
        if (_first is null) ReadFirstScreen();
        var format = _format!;
        byte sep = (byte)format.Separator, quote = (byte)format.Quote, mark = (byte)format.DecimalMark;
        bool utf8 = format.Kind is CsvEncodingKind.Utf8 or CsvEncodingKind.Utf8Bom;

        // the first screen's records are segment 0 (their bytes are in the head buffer)
        var head = new Segment { Data = _head, Length = _firstEnd, Pooled = false, Fields = _firstFields };
        head.Records = _firstRecordStarts.Count - 1;
        head.RecordStarts = [.. _firstRecordStarts];
        head.Cols = _first!.Cols;
        head.Flags = new byte[head.Cols];
        Array.Fill(head.Flags, ColumnTyper.AllFlags);
        ObserveRows(head, 1, mark);
        if (utf8 && format.Provisional) head.Utf8Valid = System.Text.Ascii.IsValid(head.Data.AsSpan(format.BomLength, head.Length - format.BomLength));
        var segments = new List<Segment> { head };

        long restStart = _firstEnd;
        long rest = _length - restStart;
        int chunk = _o.ChunkBytes > 0 ? _o.ChunkBytes
            : (int)Math.Clamp(rest / (Environment.ProcessorCount * 2), 256 * 1024, 16 * 1024 * 1024);
        var tasks = new List<Task>();
        bool sequential = false;
        if (rest > 0)
        {
            // the bytes of the head after the first screen are the start of the rest
            byte[] carry = ArrayPool<byte>.Shared.Rent(Math.Max(chunk, _headLen - _firstEnd));
            int carryLen = _headLen - _firstEnd;
            Buffer.BlockCopy(_head, _firstEnd, carry, 0, carryLen);
            bool eof = _headLen == _length;
            int size = chunk;
            while (true)
            {
                byte[] buf = carry;
                int len = carryLen;
                if (buf.Length < size) { buf = ArrayPool<byte>.Shared.Rent(size); Buffer.BlockCopy(carry, 0, buf, 0, carryLen); ArrayPool<byte>.Shared.Return(carry); }
                if (!eof)
                {
                    int got = Fill(buf, len, buf.Length - len);
                    len += got;
                    if (got == 0 || _stream.Position == _length) eof = true;
                }
                int boundary = eof ? len : LastRecordEnd(buf.AsSpan(0, len), quote);
                if (boundary <= 0 && !eof) { carry = buf; carryLen = len; size = buf.Length * 2; continue; }   // one record longer than a segment
                var seg = new Segment { Data = buf, Length = boundary, Pooled = true };
                segments.Add(seg);
                bool final = eof;
                tasks.Add(Task.Run(() => Parse(seg, sep, quote, mark, final, utf8)));
                if (eof) break;
                carryLen = len - boundary;
                carry = ArrayPool<byte>.Shared.Rent(Math.Max(chunk, carryLen));
                Buffer.BlockCopy(buf, boundary, carry, 0, carryLen);
                size = chunk;
            }
            Task.WaitAll(tasks);
            foreach (var s in segments) sequential |= s.Broken;
            if (sequential)
            {
                // the quote scan was misled (a quote inside an unquoted field): read the rest again in one piece, in order
                foreach (var s in segments) if (s.Pooled) ArrayPool<byte>.Shared.Return(s.Data);
                segments.RemoveRange(1, segments.Count - 1);
                var all = new byte[rest];
                _stream.Position = restStart;
                Fill(all, 0, all.Length);
                var seg = new Segment { Data = all, Length = all.Length };
                Parse(seg, sep, quote, mark, true, utf8);
                segments.Add(seg);
            }
        }

        // the encoding: a provisional UTF-8 falls back to Windows-1252 at the first invalid byte
        bool allValid = segments.All(s => s.Utf8Valid);
        bool fellBack = utf8 && format.Provisional && !allValid;
        Encoding enc = fellBack ? CsvSniffer.Windows1252 : format.Encoding;
        var finalFormat = fellBack ? format with { Encoding = enc, Kind = CsvEncodingKind.Windows1252, Provisional = false } : format with { Provisional = false };

        // rows and columns, then the type of each column over every record
        int rows = 0, cols = 0;
        foreach (var s in segments) { s.FirstRow = rows; rows += s.Records; cols = Math.Max(cols, s.Cols); }
        var types = new ColumnType[cols];
        var styles = new DateStyle[cols];
        for (int c = 0; c < cols; c++)
        {
            byte f = ColumnTyper.AllFlags;
            foreach (var s in segments) if (c < s.Cols) f = (byte)((f & s.Flags[c] & ColumnTyper.AllFlags) | ((f | s.Flags[c]) & ColumnTyper.SeenFlag));
            (types[c], styles[c]) = ColumnTyper.Decide(f);
        }

        // the cells, one column per task, into a new store
        var store = new ColumnStore();
        int sheet = store.AddSheet("csv");
        var bulk = new BulkSheet(store, sheet);
        bulk.Prepare(cols);
        var locals = new List<string>?[cols];
        Parallel.For(0, cols, c => locals[c] = WriteColumn(bulk, segments, c, types[c], styles[c], enc, quote, mark));
        // texts into the store's string pool, once per distinct text and column, then the local ids replaced
        var maps = new int[]?[cols];
        for (int c = 0; c < cols; c++)
        {
            var list = locals[c];
            if (list is null || list.Count == 0) continue;
            var map = new int[list.Count];
            for (int i = 0; i < map.Length; i++) map[i] = store.Strings.Intern(list[i]);
            maps[c] = map;
        }
        Parallel.For(0, cols, c =>
        {
            var map = maps[c];
            if (map is null) return;
            foreach (var b in bulk.Column(c).Blocks)
            {
                if (b?.Ints is not { } ints) continue;
                var kinds = b.Kinds;
                for (int i = 0; i < kinds.Length; i++) if (kinds[i] == (byte)CellKind.Text) ints[i] = map[ints[i]];
            }
        });
        bulk.Finish(rows, cols);

        foreach (var s in segments) if (s.Pooled) ArrayPool<byte>.Shared.Return(s.Data);
        return new CsvTable
        {
            Store = store, Sheet = sheet, Format = finalFormat, Types = types, DateStyles = styles, Rows = rows, Cols = cols,
            Complete = true, FellBackTo1252 = fellBack, InvalidUtf8 = utf8 && !format.Provisional && !allValid,
            ReadSequentially = sequential, Chunks = segments.Count - 1,
        };
    }

    /// <summary>The end of the last complete record: after the last line feed with an even number of quotes before it (from the segment start, which is a record start).</summary>
    static int LastRecordEnd(ReadOnlySpan<byte> d, byte quote)
    {
        int parity = d.Count(quote) & 1;
        for (int i = d.Length - 1; i >= 0; i--)
        {
            byte b = d[i];
            if (b == quote) parity ^= 1;
            else if (b == '\n' && parity == 0) return i + 1;
        }
        return 0;
    }

    static void Parse(Segment s, byte sep, byte quote, byte mark, bool final, bool utf8)
    {
        var data = s.Data.AsSpan(0, s.Length);
        if (utf8) s.Utf8Valid = Utf8.IsValid(data);
        // final only for the last segment: every other one must end exactly where a record ends, or the quote scan that chose
        // its end was misled (a quote inside an unquoted field) and the caller reads the rest sequentially
        var parser = new CsvRecordParser(data, sep, quote, final);
        if (s.Fields.Items.Length < s.Length / 8) s.Fields.Items = new FieldSlice[Math.Max(64, s.Length / 8)];
        var starts = new List<int>(Math.Max(16, s.Length / 120));
        int cols = 0;
        while (true)
        {
            int before = s.Fields.Count;
            if (!parser.Next(s.Fields, out bool complete)) break;
            if (!complete) { s.Broken = true; break; }
            starts.Add(before);
            cols = Math.Max(cols, s.Fields.Count - before);
        }
        starts.Add(s.Fields.Count);
        s.RecordStarts = [.. starts];
        s.Records = starts.Count - 1;
        s.Cols = cols;
        s.Flags = new byte[cols];
        Array.Fill(s.Flags, ColumnTyper.AllFlags);
        ObserveRows(s, 0, mark);
    }

    static void ObserveRows(Segment s, int fromRecord, byte mark)
    {
        var data = s.Data.AsSpan();
        if (s.Flags.Length < s.Cols) { var f = new byte[s.Cols]; Array.Fill(f, ColumnTyper.AllFlags); s.Flags = f; }
        for (int r = fromRecord; r < s.Records; r++)
            for (int k = s.RecordStarts[r], c = 0; k < s.RecordStarts[r + 1]; k++, c++)
            {
                var f = s.Fields.Items[k];
                if (f.Length == 0) continue;
                if (f.Escaped || f.Raw) { s.Flags[c] = (byte)((s.Flags[c] | ColumnTyper.SeenFlag) & ~ColumnTyper.AllFlags); continue; }
                s.Flags[c] = ColumnTyper.Observe(s.Flags[c], data.Slice(f.Start, f.Length), mark);
            }
    }

    /// <summary>Writes one column of every segment; texts get column-local ids (returned in order) that the caller maps to the pool.</summary>
    static List<string>? WriteColumn(BulkSheet bulk, List<Segment> segments, int c, ColumnType type, DateStyle style, Encoding enc, byte quote, byte mark)
    {
        var column = bulk.Column(c);
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var lookup = ids.GetAlternateLookup<ReadOnlySpan<char>>();
        var list = new List<string>();
        char[] chars = new char[256];
        ColumnStore.Block? block = null;
        int blockIndex = -1;
        foreach (var s in segments)
        {
            var data = s.Data.AsSpan(0, s.Length);
            var items = s.Fields.Items;
            for (int r = 0; r < s.Records; r++)
            {
                int k = s.RecordStarts[r] + c;
                int row = s.FirstRow + r;
                int bi = row >> ColumnStore.Shift, i = row & ColumnStore.Mask;
                if (k >= s.RecordStarts[r + 1])
                {
                    // a short record: the cell is empty (clear what an earlier write may have left)
                    var existing = column.BlockAt(bi);
                    if (existing is not null) existing.Kinds[i] = 0;
                    continue;
                }
                var f = items[k];
                if (bi != blockIndex) { block = column.Ensure(bi); blockIndex = bi; }
                if (f.Length == 0) { block!.Kinds[i] = 0; continue; }
                bool header = row == 0;
                if (!header && !f.Escaped && !f.Raw)
                {
                    var bytes = data.Slice(f.Start, f.Length);
                    switch (type)
                    {
                        case ColumnType.Number when ColumnTyper.TryNumber(bytes, mark, out double d): BulkSheet.Number(block!, i, d); continue;
                        case ColumnType.Date when ColumnTyper.TryDate(bytes, style, out double serial): BulkSheet.Number(block!, i, serial); continue;
                        case ColumnType.Bool when ColumnTyper.TryBool(bytes, out bool b): BulkSheet.Bool(block!, i, b); continue;
                    }
                }
                var text = CsvRecordParser.DecodeInto(data, f, enc, quote, ref chars);
                if (text.Length == 0) { block!.Kinds[i] = 0; continue; }
                if (!lookup.TryGetValue(text, out int id))
                {
                    var str = new string(text);
                    id = list.Count;
                    list.Add(str);
                    ids.Add(str, id);
                }
                BulkSheet.Text(block!, i, id);
            }
        }
        return list;
    }
}
