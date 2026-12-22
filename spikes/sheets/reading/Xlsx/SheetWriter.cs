using System.Globalization;
using System.IO.Compression;
using System.Text;
using Engine.Common;

namespace ReadBench.Xlsx;

/// <summary>One changed cell: zero-based row and column, the new value (Empty removes the cell).</summary>
public readonly record struct CellEdit(int Row, int Col, CellValue Value);

/// <summary>
/// The round trip's save: a new package whose zip entries are those of the original in the original order, each copied from
/// its decompressed bytes (same name, same time stamp), except the one sheet part, which is the original sheet XML with the
/// changed cells spliced in. Nothing goes through a model or the SDK: every other part (content types, relationships, shared
/// strings, styles, the other sheets) is the original's bytes, and inside the changed sheet every byte outside the changed
/// cells is kept too (row and cell elements are found by a byte scan of sheetData).
///
/// A changed cell keeps its style (<c>s</c>); a number is written as <c>&lt;v&gt;</c> in its shortest round-trip form, a text as an
/// inline string (<c>t="inlineStr"</c>, so the shared strings part stays untouched), a logical as <c>t="b"</c>. A cell that did
/// not exist is inserted in column order, a row that did not exist in row order. Overwriting the master cell of a shared
/// formula is refused (its followers would lose their formula). The dimension and the calculation chain are not updated (call:
/// the spike changes input cells inside the used range of a sheet without formulas that read them).
/// </summary>
public static class SheetWriter
{
    public static void Save(string source, string target, string sheetPart, IReadOnlyList<CellEdit> edits)
    {
        string entryName = sheetPart.TrimStart('/');
        using var src = ZipFile.OpenRead(source);
        var sheetEntry = src.GetEntry(entryName) ?? throw new InvalidDataException("no part " + sheetPart);
        byte[] sheet;
        using (var s = sheetEntry.Open())
        {
            sheet = new byte[sheetEntry.Length];
            s.ReadExactly(sheet);
        }
        byte[] changed = Splice(sheet, edits);

        var tmp = target + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var dst = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            foreach (var e in src.Entries)
            {
                var n = dst.CreateEntry(e.FullName, CompressionLevel.Optimal);
                n.LastWriteTime = e.LastWriteTime;
                using var w = n.Open();
                if (e.FullName == entryName) w.Write(changed);
                else
                {
                    using var r = e.Open();
                    r.CopyTo(w);
                }
            }
        }
        File.Move(tmp, target, true);
    }

    /// <summary>The sheet XML with the edits applied (edits in any order, at most one per cell).</summary>
    public static byte[] Splice(byte[] xml, IReadOnlyList<CellEdit> edits)
    {
        var todo = edits.OrderBy(e => e.Row).ThenBy(e => e.Col).ToList();
        for (int i = 1; i < todo.Count; i++)
            if (todo[i].Row == todo[i - 1].Row && todo[i].Col == todo[i - 1].Col) throw new ArgumentException("two edits of one cell");
        var outp = new MemoryStream(xml.Length + 256 * todo.Count);
        int copied = 0;
        void CopyTo(int pos) { outp.Write(xml, copied, pos - copied); copied = pos; }
        void Emit(string s) => outp.Write(Encoding.UTF8.GetBytes(s));

        var data = xml.AsSpan();
        int sd = Find(data, "<sheetData"u8, 0);
        if (sd < 0) throw new InvalidDataException("no sheetData");
        var sdTag = Tag.Parse(data, sd);
        int ei = 0;
        if (sdTag.SelfClosing)
        {
            // <sheetData/>: becomes <sheetData>rows</sheetData>
            CopyTo(sdTag.End - 2);
            Emit(">");
            while (ei < todo.Count) Emit(NewRow(todo, ref ei));
            Emit("</sheetData");
            copied = sdTag.End - 1;   // keeps the original '>'
            CopyTo(xml.Length);
            return outp.ToArray();
        }

        int p = sdTag.End;
        int lastRow = -1;
        while (true)
        {
            int lt = data[p..].IndexOf((byte)'<');
            if (lt < 0) throw new InvalidDataException("sheetData does not end");
            lt += p;
            if (data[lt..].StartsWith("</sheetData"u8))
            {
                CopyTo(lt);
                while (ei < todo.Count) Emit(NewRow(todo, ref ei));
                break;
            }
            var tag = Tag.Parse(data, lt);
            if (!tag.Is(data, "row"u8)) { p = tag.End; continue; }
            int row = tag.Attr(data, "r"u8) is { } rv && int.TryParse(rv, NumberStyles.None, CultureInfo.InvariantCulture, out int r1) ? r1 - 1 : lastRow + 1;
            lastRow = row;
            int rowEnd = tag.SelfClosing ? tag.End : EndOf(data, tag.End, "</row>"u8);
            // rows that do not exist yet go before this one
            if (ei < todo.Count && todo[ei].Row < row)
            {
                CopyTo(lt);
                while (ei < todo.Count && todo[ei].Row < row) Emit(NewRow(todo, ref ei));
            }
            if (ei < todo.Count && todo[ei].Row == row)
            {
                if (tag.SelfClosing)
                {
                    CopyTo(tag.End - 2);
                    Emit(">");
                    while (ei < todo.Count && todo[ei].Row == row) { if (!todo[ei].Value.IsEmpty) Emit(CellXml(todo[ei], null)); ei++; }
                    Emit("</row>");
                    copied = tag.End;
                }
                else SpliceRow(data, tag.End, rowEnd - "</row>".Length, row, todo, ref ei, CopyTo, Emit, ref copied);
            }
            p = rowEnd;
            if (ei == todo.Count) break;
        }
        CopyTo(xml.Length);
        return outp.ToArray();
    }

    static void SpliceRow(ReadOnlySpan<byte> data, int from, int closeTag, int row, List<CellEdit> todo, ref int ei,
        Action<int> copyTo, Action<string> emit, ref int copied)
    {
        int p = from, lastCol = -1;
        while (true)
        {
            int lt = data[p..closeTag].IndexOf("<c"u8);
            int at = lt < 0 ? -1 : p + lt;
            if (at >= 0 && !(data[at + 2] is (byte)' ' or (byte)'>' or (byte)'/' or (byte)'\t' or (byte)'\r' or (byte)'\n')) { p = at + 2; continue; }
            if (at < 0)
            {
                // after the last cell: the rest of the row's edits
                if (ei < todo.Count && todo[ei].Row == row)
                {
                    copyTo(closeTag);
                    while (ei < todo.Count && todo[ei].Row == row) { if (!todo[ei].Value.IsEmpty) emit(CellXml(todo[ei], null)); ei++; }
                }
                return;
            }
            var tag = Tag.Parse(data, at);
            int col = lastCol + 1;
            if (tag.Attr(data, "r"u8) is { } rv && A1.TryParse(Encoding.ASCII.GetString(rv), out _, out int pc)) col = pc;
            lastCol = col;
            int end = tag.SelfClosing ? tag.End : EndOf(data, tag.End, "</c>"u8);
            while (ei < todo.Count && todo[ei].Row == row && todo[ei].Col < col)
            {
                copyTo(at);
                if (!todo[ei].Value.IsEmpty) emit(CellXml(todo[ei], null));
                ei++;
            }
            if (ei < todo.Count && todo[ei].Row == row && todo[ei].Col == col)
            {
                if (!tag.SelfClosing && data[tag.End..end].IndexOf("t=\"shared\""u8) >= 0 && data[tag.End..end].IndexOf("ref=\""u8) >= 0)
                    throw new InvalidOperationException("the cell is the master of a shared formula");
                copyTo(at);
                if (!todo[ei].Value.IsEmpty) emit(CellXml(todo[ei], tag.Attr(data, "s"u8) is { } s ? Encoding.ASCII.GetString(s) : null));
                copied = end;
                ei++;
            }
            if (ei == todo.Count || todo[ei].Row != row) return;
            p = end;
        }
    }

    static string NewRow(List<CellEdit> todo, ref int ei)
    {
        int row = todo[ei].Row;
        var sb = new StringBuilder();
        sb.Append("<row r=\"").Append((row + 1).ToString(CultureInfo.InvariantCulture)).Append("\">");
        while (ei < todo.Count && todo[ei].Row == row) { if (!todo[ei].Value.IsEmpty) sb.Append(CellXml(todo[ei], null)); ei++; }
        return sb.Append("</row>").ToString();
    }

    static string CellXml(CellEdit e, string? style)
    {
        var sb = new StringBuilder();
        sb.Append("<c r=\"").Append(A1.Format(e.Row, e.Col)).Append('"');
        if (style is not null) sb.Append(" s=\"").Append(style).Append('"');
        var v = e.Value;
        switch (v.Kind)
        {
            case CellKind.Number:
                sb.Append("><v>").Append(v.Number.ToString("R", CultureInfo.InvariantCulture)).Append("</v></c>");
                break;
            case CellKind.Bool:
                sb.Append(" t=\"b\"><v>").Append(v.Number != 0 ? '1' : '0').Append("</v></c>");
                break;
            case CellKind.Error:
                sb.Append(" t=\"e\"><v>").Append(ErrorText.Of(v.Error)).Append("</v></c>");
                break;
            default:
                {
                    var t = v.Text ?? "";
                    bool preserve = t.Length > 0 && (char.IsWhiteSpace(t[0]) || char.IsWhiteSpace(t[^1]) || t.Contains('\n'));
                    sb.Append(" t=\"inlineStr\"><is><t").Append(preserve ? " xml:space=\"preserve\"" : "").Append('>');
                    foreach (char ch in t)
                        sb.Append(ch switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", _ => ch.ToString() });
                    sb.Append("</t></is></c>");
                    break;
                }
        }
        return sb.ToString();
    }

    static int Find(ReadOnlySpan<byte> d, ReadOnlySpan<byte> what, int from)
    {
        int k = d[from..].IndexOf(what);
        return k < 0 ? -1 : from + k;
    }

    static int EndOf(ReadOnlySpan<byte> d, int from, ReadOnlySpan<byte> close)
    {
        int k = Find(d, close, from);
        if (k < 0) throw new InvalidDataException("an element does not end");
        return k + close.Length;
    }

    /// <summary>A start tag: its name, its attributes (quotes respected), where it ends and whether it closes itself.</summary>
    readonly struct Tag
    {
        public readonly int Start, End, NameStart, NameEnd;
        public readonly bool SelfClosing;
        readonly List<(int NameStart, int NameEnd, int ValueStart, int ValueEnd)> _attrs;

        Tag(int start, int end, int nameStart, int nameEnd, bool selfClosing, List<(int, int, int, int)> attrs)
        {
            Start = start; End = end; NameStart = nameStart; NameEnd = nameEnd; SelfClosing = selfClosing; _attrs = attrs;
        }

        public static Tag Parse(ReadOnlySpan<byte> d, int lt)
        {
            int i = lt + 1, ns = i;
            while (i < d.Length && !IsSpace(d[i]) && d[i] != '>' && d[i] != '/') i++;
            int ne = i;
            var attrs = new List<(int, int, int, int)>();
            while (i < d.Length)
            {
                while (i < d.Length && IsSpace(d[i])) i++;
                if (d[i] == '>') return new Tag(lt, i + 1, ns, ne, false, attrs);
                if (d[i] == '/' && i + 1 < d.Length && d[i + 1] == '>') return new Tag(lt, i + 2, ns, ne, true, attrs);
                int an = i;
                while (i < d.Length && d[i] != '=' && !IsSpace(d[i])) i++;
                int ane = i;
                while (i < d.Length && d[i] != '"' && d[i] != '\'') i++;
                byte q = d[i++];
                int vs = i;
                while (i < d.Length && d[i] != q) i++;
                attrs.Add((an, ane, vs, i));
                i++;
            }
            throw new InvalidDataException("a tag does not end");
        }

        public bool Is(ReadOnlySpan<byte> d, ReadOnlySpan<byte> name) => d[NameStart..NameEnd].SequenceEqual(name);

        public byte[]? Attr(ReadOnlySpan<byte> d, ReadOnlySpan<byte> name)
        {
            foreach (var (an, ane, vs, ve) in _attrs)
                if (d[an..ane].SequenceEqual(name)) return d[vs..ve].ToArray();
            return null;
        }

        static bool IsSpace(byte b) => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';
    }
}
