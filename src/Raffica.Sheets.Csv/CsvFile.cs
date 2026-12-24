using Microsoft.Win32.SafeHandles;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Csv;

/// <summary>
/// An open delimited text file. <see cref="ReadFirstScreen"/> gives its first rows at once and <see cref="ReadRest"/> the whole file as another workbook, so the
/// first one can be shown meanwhile. A file that cannot be read is a <see cref="CsvFormatException"/>. One thread at a time uses the file.
/// </summary>
public sealed class CsvFile : IDisposable
{
    /// <summary>As many blocks of cells as an XLSX file may fill.</summary>
    private const int DefaultMaxCellBlocks = 250_000;

    private readonly SafeFileHandle _file;
    private readonly CsvOptions _options;
    private readonly int _maxCellBlocks;

    private CsvFormat? _format;
    private bool _fellBack;
    private CsvImport? _first;
    private CsvImport? _all;

    private CsvFile(SafeFileHandle file, CsvOptions options, int maxCellBlocks) => (_file, _options, _maxCellBlocks) = (file, options, maxCellBlocks);

    /// <summary>Opens a file and reads nothing yet; another program may have it open. Options outside their range throw an <see cref="ArgumentException"/>. An <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> goes to the caller, here and when reading.</summary>
    public static CsvFile Open(string path, CsvOptions? options = null) => Open(path, options, DefaultMaxCellBlocks);

    /// <summary>The header and the first rows, on the calling thread.</summary>
    public CsvImport ReadFirstScreen()
    {
        ObjectDisposedException.ThrowIf(_file.IsClosed, this);
        return _first ??= ImportFirstScreen();
    }

    /// <summary>The whole file, on several threads. A cancelled read starts again with the next call.</summary>
    public CsvImport ReadRest(CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(_file.IsClosed, this);
        if (_all is null && _first is { Complete: true })
        {
            _all = _first;
        }

        while (_all is null)
        {
            // Null: what was taken for UTF-8 is not, and it has to be read again.
            _all = Import(_format ??= DetectFormat(), token);
        }

        return _all;
    }

    public void Dispose() => _file.Dispose();

    internal static CsvFile Open(string path, CsvOptions? options, int maxCellBlocks)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        options ??= new CsvOptions();
        ArgumentOutOfRangeException.ThrowIfNegative(options.FirstRows, nameof(options));
        ArgumentOutOfRangeException.ThrowIfNegative(options.ChunkBytes, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxRows, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.MaxRows, CellRef.MaxRows, nameof(options));
        if (options.Separator is not (null or ';' or ',' or '\t' or '|'))
        {
            throw new ArgumentException("The separator is a semicolon, a comma, a tab or a vertical bar.", nameof(options));
        }

        if (options.DecimalMark is not (null or '.' or ','))
        {
            throw new ArgumentException("The decimal mark is a point or a comma.", nameof(options));
        }

        if (options.Separator is { } separator && separator == options.DecimalMark)
        {
            throw new ArgumentException("The separator and the decimal mark are the same.", nameof(options));
        }

        return new CsvFile(File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan), options, maxCellBlocks);
    }

    private CsvFormat DetectFormat()
    {
        var head = new CsvSegment();
        head.Read(_file, 0, CsvSniffer.HeadBytes);
        return CsvSniffer.Detect(head.Data, head.IsLast, _options);
    }

    private CsvImport ImportFirstScreen()
    {
        var format = _format ??= DetectFormat();
        var wanted = (int)Math.Min(_options.FirstRows + 1L, _options.MaxRows);
        var segment = new CsvSegment();
        for (var size = CsvSniffer.HeadBytes; ; size = CsvSegmentReader.Longer(size))
        {
            segment.Read(_file, format.BomLength, size);
            segment.Parse(format, wanted);
            segment.ThrowProblem();

            // At the largest size fewer rows have to do.
            if (segment.Records == wanted || segment.IsLast || (size == CsvSegment.MaxBytes && segment.Records > 0))
            {
                break;
            }
        }

        if (IsNoUtf8(format, segment))
        {
            // Encodings that are read have the same separators, so the records stay.
            format = FallBack(format);
        }

        var filler = new SheetFiller(format, _options.MaxRows, _maxCellBlocks, threads: 1);
        filler.Add(new ArraySegment<CsvSegment>([segment]), CancellationToken.None);
        var isComplete = segment.IsLast && segment.Consumed == segment.Data.Length;
        return Result(filler, format, isComplete, HasInvalidBytes(format, segment), isSequential: true, CancellationToken.None);
    }

    private CsvImport? Import(CsvFormat format, CancellationToken token)
    {
        var reader = new CsvSegmentReader(_file, format, _options.ChunkBytes);
        var filler = new SheetFiller(format, _options.MaxRows, _maxCellBlocks, Environment.ProcessorCount);
        var hasInvalidBytes = false;
        while (reader.TryRead(out var segments, token))
        {
            foreach (var segment in segments)
            {
                if (IsNoUtf8(format, segment))
                {
                    FallBack(format);
                    return null;
                }

                hasInvalidBytes |= HasInvalidBytes(format, segment);
            }

            filler.Add(segments, token);
        }

        return Result(filler, format, isComplete: true, hasInvalidBytes, reader.IsSequential, token);
    }

    private CsvImport Result(SheetFiller filler, CsvFormat format, bool isComplete, bool hasInvalidBytes, bool isSequential, CancellationToken token)
    {
        var workbook = filler.Finish(isComplete, token);
        return new(workbook, format with { Provisional = format.Provisional && !isComplete }, filler.Columns, isComplete, filler.RowsNotLoaded, _fellBack)
        {
            HasInvalidBytes = hasInvalidBytes,
            CellsRevision = workbook.Sheets[0].Cells.Revision,
            IsSequential = isSequential,
        };
    }

    private static bool IsNoUtf8(CsvFormat format, CsvSegment segment) => format.Provisional && !segment.IsUtf8;

    private static bool HasInvalidBytes(CsvFormat format, CsvSegment segment) => format.Kind != CsvEncodingKind.Windows1252 && !segment.IsUtf8;

    private CsvFormat FallBack(CsvFormat format)
    {
        _fellBack = true;
        return _format = CsvSniffer.AsWindows1252(format);
    }
}
