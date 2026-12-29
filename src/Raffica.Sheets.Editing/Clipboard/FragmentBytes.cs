using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Unicode;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Clipboard;

/// <summary>Writes the parts of a fragment. Whole numbers take 7 bits a byte, the lowest first.</summary>
internal sealed class FragmentWriter
{
    private readonly ArrayBufferWriter<byte> _bytes = new();

    public int Length => _bytes.WrittenCount;

    public ReadOnlySpan<byte> Written => _bytes.WrittenSpan;

    public void Byte(byte value) => Raw([value]);

    public void Raw(ReadOnlySpan<byte> bytes) => _bytes.Write(bytes);

    public void Number(long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        for (; value > 0x7F; value >>= 7)
        {
            Byte((byte)(value | 0x80));
        }

        Byte((byte)value);
    }

    public void Double(double value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(double)];
        BinaryPrimitives.WriteDoubleLittleEndian(bytes, value);
        Raw(bytes);
    }

    public void Cell(CellRef cell)
    {
        Number(cell.Row);
        Number(cell.Col);
    }

    public void Range(CellRange range)
    {
        Cell(range.First);
        Number(range.Last.Row - range.First.Row);
        Number(range.Last.Col - range.First.Col);
    }

    /// <summary>A text as UTF-8, or character by character when it has half of a character that has two.</summary>
    public void Text(string text)
    {
        var bytes = new byte[Encoding.UTF8.GetMaxByteCount(text.Length)];
        var isWhole = Utf8.FromUtf16(text, bytes, out _, out var count, replaceInvalidSequences: false) == OperationStatus.Done;
        var content = isWhole ? bytes.AsSpan(0, count) : MemoryMarshal.AsBytes(text.AsSpan());
        Number(((long)content.Length << 1) | (isWhole ? 0L : 1L));
        Raw(content);
    }
}

/// <summary>
/// Reads the parts of a fragment, which may come from anywhere. What is not there, or more than the caller allows, makes <see cref="IsBad"/> true, and everything after it is
/// 0 or empty. No count is believed before the bytes for it were seen to be there.
/// </summary>
internal ref struct FragmentReader(ReadOnlySpan<byte> bytes)
{
    private ReadOnlySpan<byte> _rest = bytes;

    public bool IsBad { get; private set; }

    /// <summary>Whether everything was read and nothing was bad.</summary>
    public readonly bool IsAtEnd => !IsBad && _rest.IsEmpty;

    /// <summary>Notes that something that was read cannot be.</summary>
    public void Fail()
    {
        IsBad = true;
        _rest = default;
    }

    /// <summary>Notes that something that was read cannot be unless it is so. Gives whether all is well up to here.</summary>
    public bool Expect(bool isSo)
    {
        if (!isSo)
        {
            Fail();
        }

        return !IsBad;
    }

    public ReadOnlySpan<byte> Raw(int count)
    {
        if (!Expect(count <= _rest.Length))
        {
            return default;
        }

        var bytes = _rest[..count];
        _rest = _rest[count..];
        return bytes;
    }

    public byte Byte() => Raw(1) is [var value] ? value : (byte)0;

    public long Number(long max)
    {
        var value = 0L;
        for (var shift = 0; shift < 63; shift += 7)
        {
            var next = Byte();
            value |= (next & 0x7FL) << shift;
            if (next <= 0x7F)
            {
                return Expect(value <= max) ? value : 0;
            }
        }

        Fail();
        return 0;
    }

    public int Number(int max) => (int)Number((long)max);

    /// <summary>How many of something follow, each of which takes at least so many bytes.</summary>
    public int Count(int max, int bytesOfEach) => Number(Math.Min(max, _rest.Length / bytesOfEach));

    public double Double()
    {
        var value = Raw(sizeof(double)) is { Length: sizeof(double) } bytes ? BinaryPrimitives.ReadDoubleLittleEndian(bytes) : 0;
        return Expect(double.IsFinite(value)) ? value : 0;
    }

    public CellRef Cell() => new(Number(CellRef.MaxRows - 1), Number(CellRef.MaxColumns - 1));

    public CellRange Range()
    {
        var first = Cell();
        return new CellRange(first, new CellRef(first.Row + Number(CellRef.MaxRows - 1 - first.Row), first.Col + Number(CellRef.MaxColumns - 1 - first.Col)));
    }

    /// <summary>A text of at most so many characters.</summary>
    public string Text(int max)
    {
        var length = Number(((3L * max) << 1) | 1);
        var bytes = Raw((int)(length >> 1));
        if ((length & 1) != 0)
        {
            return Expect(bytes.Length % 2 == 0 && bytes.Length / 2 <= max) ? new string(MemoryMarshal.Cast<byte, char>(bytes)) : string.Empty;
        }

        return Expect(Utf8.IsValid(bytes) && Encoding.UTF8.GetCharCount(bytes) <= max) ? Encoding.UTF8.GetString(bytes) : string.Empty;
    }

    /// <summary>A text that an attribute of a file can hold.</summary>
    public string Word(int max)
    {
        var text = Text(max);
        return Expect(IsWord(text)) ? text : string.Empty;
    }

    public static bool IsWord(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (!XmlConvert.IsXmlChar(text[i]) && (i + 1 == text.Length || !XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i++])))
            {
                return false;
            }
        }

        return true;
    }
}
