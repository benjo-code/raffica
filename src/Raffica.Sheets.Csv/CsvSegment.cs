using System.Text.Unicode;
using Microsoft.Win32.SafeHandles;

namespace Raffica.Sheets.Csv;

/// <summary>A piece of the file that starts where a record starts, and the records found in it. Its buffers are used again for the next piece.</summary>
internal sealed class CsvSegment
{
    /// <summary>The most bytes of a piece and so of a record.</summary>
    public const int MaxBytes = 16 * 1024 * 1024;

    private const byte EndMark = 0x1A;

    private readonly List<int> _recordStarts = [];
    private byte[] _buffer = [];
    private int _length;

    /// <summary>Where in the file the piece starts.</summary>
    public long Offset { get; private set; }

    /// <summary>Whether the file ends with this piece.</summary>
    public bool IsLast { get; private set; }

    public ReadOnlySpan<byte> Data => _buffer.AsSpan(0, _length);

    public CsvFieldList Fields { get; } = new();

    /// <summary>The first field of each record, and one past the last field of all.</summary>
    public List<int> RecordStarts => _recordStarts;

    public int Records => Math.Max(0, _recordStarts.Count - 1);

    /// <summary>The bytes of the records.</summary>
    public int Consumed { get; private set; }

    public bool IsUtf8 { get; private set; }

    /// <summary>Why the records could not be read. It counts only when the piece really starts with a record, which shows when all pieces before it are parsed.</summary>
    public CsvProblem? Problem { get; private set; }

    /// <summary>Reads up to <paramref name="size"/> bytes; fewer mean that the file ends there. The end mark of DOS (0x1A) behind the text is left out.</summary>
    public void Read(SafeFileHandle file, long offset, int size)
    {
        // No more than the file has left, and one byte that shows that nothing follows.
        var wanted = (int)Math.Min(size, Math.Max(0, RandomAccess.GetLength(file) - offset) + 1);
        if (_buffer.Length < wanted)
        {
            _buffer = new byte[wanted];
        }

        (Offset, _length, IsLast) = (offset, 0, false);
        while (_length < wanted && !IsLast)
        {
            var read = RandomAccess.Read(file, _buffer.AsSpan(_length, wanted - _length), offset + _length);
            _length += read;
            IsLast = read == 0;
        }

        _length -= IsLast && _length > 0 && _buffer[_length - 1] == EndMark ? 1 : 0;
    }

    /// <summary>Ends the piece behind the last line feed with an even number of quotes in front of it, which is the end of a record unless a quote stands inside a plain field. False when there is none.</summary>
    public bool CutAtRecordEnd(byte quote)
    {
        var isEven = Data.Count(quote) % 2 == 0;
        var end = _length;
        while (true)
        {
            var at = Data[..end].LastIndexOfAny(quote, (byte)'\n');
            if (at < 0)
            {
                return false;
            }

            if (_buffer[at] == quote)
            {
                isEven = !isEven;
            }
            else if (isEven)
            {
                _length = at + 1;
                return true;
            }

            end = at;
        }
    }

    public void ThrowProblem()
    {
        if (Problem is { } problem)
        {
            throw new CsvFormatException(problem);
        }
    }

    /// <summary>Finds the records, at most <paramref name="maxRecords"/>. The bytes behind <see cref="Consumed"/> are a record that goes on behind the piece, or were not looked at.</summary>
    public void Parse(CsvFormat format, int maxRecords = int.MaxValue)
    {
        Fields.Clear();
        _recordStarts.Clear();
        _recordStarts.Add(0);
        var parser = new CsvRecordParser(Data, (byte)format.Separator, (byte)format.Quote, IsLast);
        Problem = null;
        try
        {
            while (Records < maxRecords && parser.TryRead(Fields))
            {
                _recordStarts.Add(Fields.Count);
            }
        }
        catch (CsvFormatException e)
        {
            Problem = e.Problem;
        }

        Consumed = parser.Position;
        IsUtf8 = format.Kind != CsvEncodingKind.Windows1252 && Utf8.IsValid(Data[..Consumed]);
    }
}
