namespace Raffica.Sheets.Xlsx;

/// <summary>
/// The content of a part. All parts of a package are read through one stream underneath, so every read holds the gate of the package. A part that
/// <paramref name="readsAhead"/> is inflated on a pool thread once its first megabyte was read: one buffer is filled while the reader takes the other, so inflating a
/// large sheet costs the reader no time. A read that is not wanted any more leaves at most one full buffer behind and no thread that waits.
/// Once <paramref name="stop"/> is cancelled every read fails, so a reader on another thread ends wherever it stands.
/// </summary>
internal sealed class PartStream(Stream inner, Lock gate, bool readsAhead, CancellationToken stop = default) : Stream
{
    /// <summary>What is read on the thread of the reader: small parts, and the first screen of large ones.</summary>
    internal const int DirectBytes = 1024 * 1024;

    internal const int BufferBytes = 256 * 1024;

    private long _direct;
    private byte[] _current = [];
    private byte[] _filled = [];
    private int _at;
    private int _length;
    private bool _isLast;
    private Task<int>? _next;
    private bool _isDisposed;

    public override bool CanRead => !_isDisposed;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        stop.ThrowIfCancellationRequested();
        if (!readsAhead || _direct < DirectBytes)
        {
            lock (gate)
            {
                var read = inner.Read(buffer);
                _direct += read;
                return read;
            }
        }

        if (_at == _length && !NextBuffer())
        {
            return 0;
        }

        var count = Math.Min(buffer.Length, _length - _at);
        _current.AsSpan(_at, count).CopyTo(buffer);
        _at += count;
        return count;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_isDisposed)
        {
            _isDisposed = true;
            if (_next is { } next)
            {
                // The data it reads must stay until it is done. A failure of it was for a read that does not come any more.
                Task.WaitAny(next);
                _ = next.Exception;
            }

            lock (gate)
            {
                inner.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    /// <summary>Takes the buffer that was filled meanwhile and has the other one filled. False at the end of the part.</summary>
    private bool NextBuffer()
    {
        if (_isLast)
        {
            return false;
        }

        _next ??= FillNext();

        // Throws what the read threw, and does so again when it is asked again.
        _length = _next.GetAwaiter().GetResult();
        _at = 0;
        (_current, _filled) = (_filled, _current);
        _isLast = _length < BufferBytes;
        _next = _isLast ? null : FillNext();
        return _length > 0;
    }

    private Task<int> FillNext()
    {
        if (_filled.Length == 0)
        {
            _filled = new byte[BufferBytes];
        }

        var buffer = _filled;
        return Task.Run(() =>
        {
            lock (gate)
            {
                return inner.ReadAtLeast(buffer, BufferBytes, throwOnEndOfStream: false);
            }
        });
    }
}
