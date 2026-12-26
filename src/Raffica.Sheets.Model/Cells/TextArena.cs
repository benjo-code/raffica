using System.Numerics;

namespace Raffica.Sheets.Model;

/// <summary>Where a text lies in a <see cref="TextArena"/>: 8 bytes for each text of a workbook.</summary>
internal readonly record struct TextPlace(int Page, ushort Start, ushort Length);

/// <summary>
/// The characters of many texts in a few large buffers. A page never moves and what is in it never changes, so a text can be read while others are added, by any
/// thread that got its place after it was written (the owner publishes the places). One thread writes.
/// </summary>
internal sealed class TextArena
{
    // 64 KB, below the large object heap. The first page is small, because a file may have thousands of columns with a few texts each.
    private const int MaxPage = 32 * 1024;
    private const int MinPage = 512;

    /// <summary>The length of a text that is longer than a page and has one of its own.</summary>
    private const ushort WholePage = ushort.MaxValue;

    // Only this list of pages is replaced by a longer copy, so a reader with the older list reads the same pages.
    private char[]?[] _pages = new char[]?[4];
    private int _pageCount;

    /// <summary>The page that is being filled, -1 before the first one.</summary>
    private int _open = -1;
    private int _used;

    public ReadOnlySpan<char> this[TextPlace place]
    {
        get
        {
            var page = _pages[place.Page];
            return place.Length == WholePage ? page : page.AsSpan(place.Start, place.Length);
        }
    }

    public TextPlace Add(ReadOnlySpan<char> text)
    {
        if (text.Length > MaxPage)
        {
            return new TextPlace(AddPage(text.ToArray()), 0, WholePage);
        }

        if (_open < 0 || text.Length > _pages[_open]!.Length - _used)
        {
            var size = _open < 0 ? MinPage : Math.Min(_pages[_open]!.Length * 2, MaxPage);
            _open = AddPage(new char[Math.Max(size, (int)BitOperations.RoundUpToPowerOf2((uint)text.Length))]);
            _used = 0;
        }

        text.CopyTo(_pages[_open].AsSpan(_used));
        var place = new TextPlace(_open, (ushort)_used, (ushort)text.Length);
        _used += text.Length;
        return place;
    }

    /// <summary>Takes over the pages of another arena, which must not be written any more. Gives what is to be added to <see cref="TextPlace.Page"/> of its places.</summary>
    public int TakeOver(TextArena other)
    {
        var first = _pageCount;
        foreach (var page in other._pages.AsSpan(0, other._pageCount))
        {
            AddPage(page!);
        }

        return first;
    }

    private int AddPage(char[] page)
    {
        if (_pageCount == _pages.Length)
        {
            var longer = new char[]?[_pages.Length * 2];
            _pages.CopyTo(longer, 0);
            _pages = longer;
        }

        _pages[_pageCount] = page;
        return _pageCount++;
    }
}
