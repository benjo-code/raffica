using System.Text;
using System.Xml;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// The beginning of the part of a sheet up to its views, for a copy in which only <see cref="SelectedSheet.Attribute"/> differs: every other byte is the one of the
/// file, and nothing behind the views is parsed.
/// </summary>
internal sealed class SheetHead
{
    private readonly byte[] _bytes;
    private readonly Encoding _encoding;

    // What is replaced: the value of the attribute, or nothing behind the name of the element.
    private readonly int _start;
    private readonly int _end;
    private readonly bool _hasAttribute;

    private SheetHead(byte[] bytes, Encoding encoding, int start, int end, bool hasAttribute) =>
        (_bytes, _encoding, _start, _end, _hasAttribute) = (bytes, encoding, start, end, hasAttribute);

    public bool IsSelected { get; private init; }

    /// <summary>What the view of the first window has besides the selection.</summary>
    public IReadOnlyList<RawAttr> OtherAttributes { get; private init; } = [];

    /// <summary>Reads the beginning of a part. Null when it has no view of the first window, or is no XML that can be read: such a part stays as it is.</summary>
    /// <param name="content">The part, which is closed.</param>
    /// <param name="partName">For a failure.</param>
    /// <param name="limits">For reading it.</param>
    public static SheetHead? Read(Stream content, string partName, XlsxLimits limits)
    {
        using var stream = new Recorder(content);
        try
        {
            using var reader = LimitedReader.CreateReader(stream, partName, new NameTable(), limits);
            if (!FindView(reader))
            {
                return null;
            }

            var isSelected = ElementAttributes.IsTrue(reader.GetAttribute(SelectedSheet.Attribute));
            var others = new List<RawAttr>();
            for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
            {
                if (reader.Name != SelectedSheet.Attribute)
                {
                    others.Add(ElementAttributes.Raw(reader));
                }
            }

            reader.MoveToElement();
            var hasAttribute = reader.MoveToAttribute(SelectedSheet.Attribute);
            var place = (IXmlLineInfo)reader;
            return Locate(stream.Recorded(), place.LineNumber, place.LinePosition, reader.Name, hasAttribute) is var (start, end, bytes, encoding)
                ? new SheetHead(bytes, encoding, start, end, hasAttribute) { IsSelected = isSelected, OtherAttributes = others }
                : null;
        }
        catch (XlsxFormatException)
        {
            return null;
        }
    }

    /// <summary>Writes the part with the sheet selected or not, which must be another state than the one it has.</summary>
    public void Write(Stream target, Stream part, bool isSelected, CancellationToken token)
    {
        target.Write(_bytes, 0, _start);
        var value = isSelected ? "1" : "0";
        target.Write(_encoding.GetBytes(_hasAttribute ? value : $" {SelectedSheet.Attribute}=\"{value}\""));
        target.Write(_bytes, _end, _bytes.Length - _end);

        // The rest of the part, behind what was read of it.
        var buffer = new byte[81920];
        for (var left = _bytes.Length; left > 0;)
        {
            var read = part.Read(buffer, 0, Math.Min(left, buffer.Length));
            left = read > 0 ? left - read : throw new InvalidDataException();
        }

        for (int read; (read = part.Read(buffer)) > 0;)
        {
            token.ThrowIfCancellationRequested();
            target.Write(buffer, 0, read);
        }
    }

    // The views stand in front of the rows, so the search ends there.
    private static bool FindView(XmlReader reader)
    {
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == 1 && reader.IsMain("sheetViews"))
                {
                    return false;
                }

                continue;
            }

            if (reader.Depth == 1 && reader.IsMain("sheetData"))
            {
                return false;
            }

            if (reader.Depth == 1 && reader.IsMain("sheetViews"))
            {
                continue;
            }

            if (reader.Depth == 2 && reader.IsMain("sheetView") && SelectedSheet.IsFirstWindow(reader.GetAttribute("workbookViewId")))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The place of what is to be replaced, null when it cannot be found.</summary>
    private static (int Start, int End, byte[] Bytes, Encoding Encoding)? Locate(byte[] bytes, int line, int position, string name, bool hasAttribute)
    {
        var (encoding, at) = EncodingOf(bytes);
        var unit = encoding is UnicodeEncoding ? 2 : 1;
        for (var (l, p) = (1, 1); (l, p) != (line, position); at += unit)
        {
            if (at + unit > bytes.Length || l > line)
            {
                return null;
            }

            switch (Unit(at))
            {
                case '\n' when at >= unit && Unit(at - unit) == '\r':
                    // The second half of a line break.
                    break;
                case '\n' or '\r':
                    (l, p) = (l + 1, 1);
                    break;
                default:
                    // The position counts UTF-16 characters: none for the second byte of a character on, two for one of four bytes.
                    p += unit == 2 ? 1 : bytes[at] switch { >= 0x80 and < 0xC0 => 0, >= 0xF0 => 2, _ => 1 };
                    break;
            }
        }

        // In an encoding that is neither UTF-8 nor UTF-16, which Open XML does not allow, the place can be a wrong one.
        var expected = encoding.GetBytes(name);
        if (!bytes.AsSpan(at).StartsWith(expected))
        {
            return null;
        }

        at += expected.Length;
        if (!hasAttribute)
        {
            return (at, at, bytes, encoding);
        }

        while (Unit(at) is not ('"' or '\''))
        {
            at += unit;
        }

        var (quote, start) = (Unit(at), at + unit);
        for (at = start; Unit(at) != quote;)
        {
            at += unit;
        }

        return (start, at, bytes, encoding);

        char Unit(int i) => unit == 1 ? (char)bytes[i] : encoding.GetString(bytes, i, 2)[0];
    }

    private static (Encoding Encoding, int Start) EncodingOf(ReadOnlySpan<byte> bytes) => bytes switch
    {
        [0xEF, 0xBB, 0xBF, ..] => (Encoding.UTF8, 3),
        [0xFF, 0xFE, ..] => (Encoding.Unicode, 2),
        [0xFE, 0xFF, ..] => (Encoding.BigEndianUnicode, 2),
        [(byte)'<', 0, ..] => (Encoding.Unicode, 0),
        [0, (byte)'<', ..] => (Encoding.BigEndianUnicode, 0),
        _ => (Encoding.UTF8, 0),
    };

    /// <summary>Keeps what is read through it.</summary>
    private sealed class Recorder(Stream inner) : Stream
    {
        private readonly MemoryStream _recorded = new();

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public byte[] Recorded() => _recorded.ToArray();

        public override int Read(Span<byte> buffer)
        {
            var read = inner.Read(buffer);
            _recorded.Write(buffer[..read]);
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                _recorded.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
