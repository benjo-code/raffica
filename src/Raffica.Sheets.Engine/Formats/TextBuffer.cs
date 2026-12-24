using System.Buffers;

namespace Raffica.Sheets.Engine.Formats;

/// <summary>Collects a text in memory of the caller and rents more when that is full, so that only the finished text is allocated.</summary>
internal ref struct TextBuffer(Span<char> initial)
{
    private Span<char> _span = initial;
    private char[]? _rented;

    public int Length { get; private set; }

    public void Append(char c)
    {
        if (Length == _span.Length)
        {
            Grow(1);
        }

        _span[Length++] = c;
    }

    public void Append(scoped ReadOnlySpan<char> text)
    {
        if (text.Length > _span.Length - Length)
        {
            Grow(text.Length);
        }

        text.CopyTo(_span[Length..]);
        Length += text.Length;
    }

    public override readonly string ToString() => new(_span[..Length]);

    public void Dispose()
    {
        if (_rented is { } rented)
        {
            _rented = null;
            _span = default;
            ArrayPool<char>.Shared.Return(rented);
        }
    }

    private void Grow(int more)
    {
        var larger = ArrayPool<char>.Shared.Rent(Math.Max(_span.Length * 2, Length + more));
        _span[..Length].CopyTo(larger);
        if (_rented is { } rented)
        {
            ArrayPool<char>.Shared.Return(rented);
        }

        _span = _rented = larger;
    }
}
