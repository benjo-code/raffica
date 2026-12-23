using Microsoft.Win32.SafeHandles;

namespace Raffica.Sheets.Csv;

/// <summary>
/// Reads a file piece by piece from its first record on, so that only a few pieces are in memory. As long as it goes well it cuts several pieces by counting
/// quotes and parses them at the same time. A quote inside a plain field misleads the count; the parser notices, because the piece then does not end with a
/// record, and from that record on the file is parsed one piece after the other.
/// </summary>
internal sealed class CsvSegmentReader(SafeFileHandle file, CsvFormat format, int chunkBytes)
{
    private const int DefaultChunkBytes = 1024 * 1024;
    private const int MaxSegments = 16;

    private readonly CsvSegment[] _segments = new CsvSegment[Math.Min(MaxSegments, Environment.ProcessorCount * 2)];
    private long _next = format.BomLength;
    private int _size = Math.Min(chunkBytes == 0 ? DefaultChunkBytes : chunkBytes, CsvSegment.MaxBytes);
    private bool _isAtEnd;

    public bool IsSequential { get; private set; }

    /// <summary>The next pieces in the order of the file; they may hold no record. False at the end of the file. They are valid until the next call.</summary>
    public bool TryRead(out ArraySegment<CsvSegment> segments, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var isMore = !_isAtEnd;
        segments = !isMore ? [] : new ArraySegment<CsvSegment>(_segments, 0, IsSequential ? ReadOne() : ReadSeveral(token));
        return isMore;
    }

    private int ReadSeveral(CancellationToken token)
    {
        var count = 0;
        while (count < _segments.Length && !_isAtEnd)
        {
            var segment = ReadInto(count);
            if (!segment.IsLast && !segment.CutAtRecordEnd((byte)format.Quote))
            {
                IsSequential = true;
                break;
            }

            _next += segment.Data.Length;
            _isAtEnd = segment.IsLast;
            count++;
        }

        CsvParallel.For(count, i => _segments[i].Parse(format), token);
        for (var i = 0; i < count; i++)
        {
            var segment = _segments[i];
            segment.ThrowProblem();
            if (segment.Consumed < segment.Data.Length)
            {
                // The pieces behind this one do not start with a record.
                (IsSequential, _isAtEnd, _next) = (true, false, segment.Offset + segment.Consumed);
                return i + 1;
            }
        }

        return count;
    }

    private int ReadOne()
    {
        while (true)
        {
            var segment = ReadInto(0);
            segment.Parse(format);
            segment.ThrowProblem();
            if (segment.Consumed > 0 || segment.IsLast)
            {
                _next += segment.Consumed;
                _isAtEnd = segment.IsLast;
                return 1;
            }

            _size = Longer(_size);
        }
    }

    /// <summary>The next size to try for a record that is longer than a piece.</summary>
    public static int Longer(int size) =>
        size < CsvSegment.MaxBytes ? Math.Min(size * 2, CsvSegment.MaxBytes) : throw new CsvFormatException(CsvProblem.RecordTooLong);

    private CsvSegment ReadInto(int index)
    {
        var segment = _segments[index] ??= new CsvSegment();
        segment.Read(file, _next, _size);
        return segment;
    }
}
