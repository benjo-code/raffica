using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Raffica.Sheets.Xlsx;

/// <summary>
/// A file held in memory. A large one is read in pieces by a pool thread while its first users already work: who needs a piece that nobody has begun reads it himself, so
/// the first screen waits for the few pieces it uses and not for a file of 160 MB. A piece that cannot be read, or that was read after another program had cut off or
/// changed the file, is a <see cref="FileReadException"/> for everyone who needs it: what is given comes from one state of the file as far as its time and length tell.
/// </summary>
internal sealed class FileImage : IDisposable
{
    internal const int PieceBytes = 4 * 1024 * 1024;

    // Giving up takes no longer than one step.
    private const int StepBytes = 512 * 1024;

    private readonly ReadOnlyMemory<byte> _bytes;

    // Null when everything is there.
    private readonly SafeFileHandle? _file;
    private readonly byte[] _target = [];
    private readonly TaskCompletionSource[] _pieces = [];
    private readonly int[] _isBegun = [];
    private readonly Action<int>? _beforePiece;
    private readonly DateTime _lastWrite;
    private int _left;
    private volatile bool _isDisposed;

    /// <summary>Bytes that are there already and must not change while this is used.</summary>
    public FileImage(ReadOnlyMemory<byte> bytes)
    {
        _bytes = bytes;
        Length = bytes.Length;
    }

    private FileImage(SafeFileHandle file, int length, Action<int>? beforePiece)
    {
        _beforePiece = beforePiece;
        _lastWrite = File.GetLastWriteTimeUtc(file);
        _target = new byte[length];
        _bytes = _target;
        Length = length;
        var count = (int)(((long)length + PieceBytes - 1) / PieceBytes);
        if (count <= 2)
        {
            using (file)
            {
                for (var i = 0; i < count; i++)
                {
                    ReadPiece(file, i);
                }
            }

            return;
        }

        _file = file;
        _left = count;
        _isBegun = new int[count];
        _pieces = [.. Enumerable.Range(0, count).Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))];

        // One thread: more of them only slow down who reads the first screen meanwhile, and one is far ahead of who parses the file.
        _ = Task.Run(() =>
        {
            for (var i = 0; i < count; i++)
            {
                TryReadPiece(i);
            }
        });
    }

    public int Length { get; }

    /// <summary>Starts to read a file; another program may have it open. An <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> goes to the caller.</summary>
    /// <param name="path">The file.</param>
    /// <param name="beforePiece">For tests: called with the index of a piece on the thread that reads it, right before it does.</param>
    public static FileImage Read(string path, Action<int>? beforePiece = null)
    {
        var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try
        {
            var length = RandomAccess.GetLength(file);
            return length > Array.MaxLength ? throw new XlsxLimitException(XlsxLimitKind.TotalSize, string.Empty) : new FileImage(file, (int)length, beforePiece);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>All bytes, once they are there.</summary>
    public ReadOnlyMemory<byte> All()
    {
        Need(0, Length);
        return _bytes;
    }

    /// <summary>The whole file, of which only what <see cref="Need"/> was asked for is sure to be there.</summary>
    public ReadOnlySpan<byte> Partial => _bytes.Span;

    /// <summary>Waits until these bytes are there. What lies outside the file is nobody's need.</summary>
    public void Need(int start, int count)
    {
        if (_pieces.Length == 0 || count <= 0 || start >= Length)
        {
            return;
        }

        var last = (int)((Math.Min((long)start + count, Length) - 1) / PieceBytes);
        for (var i = start / PieceBytes; i <= last; i++)
        {
            TryReadPiece(i);
            _pieces[i].Task.GetAwaiter().GetResult();
        }
    }

    /// <summary>A stream of its own over the file, which waits for what is read from it.</summary>
    public Stream OpenStream()
    {
        if (_pieces.Length > 0)
        {
            return new ImageStream(this);
        }

        return MemoryMarshal.TryGetArray(_bytes, out var segment)
            ? new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false)
            : new MemoryStream(_bytes.ToArray(), writable: false);
    }

    /// <summary>Gives up what was not read yet; the file is closed afterwards.</summary>
    public void Dispose()
    {
        _isDisposed = true;
        for (var i = 0; i < _pieces.Length; i++)
        {
            // One that was not begun fails here at once.
            TryReadPiece(i);
            Task.WaitAny(_pieces[i].Task);
            _ = _pieces[i].Task.Exception;
        }
    }

    /// <summary>Reads a piece unless somebody has begun to. Its outcome is that of its task.</summary>
    private void TryReadPiece(int index)
    {
        if (Interlocked.Exchange(ref _isBegun[index], 1) != 0)
        {
            return;
        }

        Exception? failure = null;
        try
        {
            ReadPiece(_file!, index);
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        // Before the last piece is told, so the file is closed when all of them are done.
        if (Interlocked.Decrement(ref _left) == 0)
        {
            _file!.Dispose();
        }

        if (failure is null)
        {
            _pieces[index].SetResult();
        }
        else
        {
            _pieces[index].SetException(failure);
        }
    }

    private void ReadPiece(SafeFileHandle file, int index)
    {
        var start = (long)index * PieceBytes;
        var piece = _target.AsSpan((int)start, (int)Math.Min(PieceBytes, Length - start));
        try
        {
            _beforePiece?.Invoke(index);
            for (var done = 0; done < piece.Length;)
            {
                ObjectDisposedException.ThrowIf(_isDisposed, this);
                var read = RandomAccess.Read(file, piece.Slice(done, Math.Min(StepBytes, piece.Length - done)), start + done);
                done += read > 0 ? read : throw Changed();
            }

            // Another program may write into the file. The pieces that were read before are of the old state, and none of the new one may come beside them.
            if (File.GetLastWriteTimeUtc(file) != _lastWrite || RandomAccess.GetLength(file) != Length)
            {
                throw Changed();
            }
        }
        catch (Exception ex) when (ex is IOException and not FileReadException or UnauthorizedAccessException)
        {
            throw new FileReadException("The file could not be read.", ex);
        }

        static FileReadException Changed() => new("The file was changed while it was read.");
    }

    private sealed class ImageStream(FileImage image) : Stream
    {
        private long _position;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => image.Length;

        public override long Position
        {
            get => _position;
            set => _position = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var count = (int)Math.Min(buffer.Length, image.Length - _position);
            if (count <= 0)
            {
                return 0;
            }

            image.Need((int)_position, count);
            image.Partial.Slice((int)_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            var target = offset + origin switch { SeekOrigin.Current => _position, SeekOrigin.End => Length, _ => 0 };
            return _position = target >= 0 ? target : throw new IOException("Before the start of the file.");
        }

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
