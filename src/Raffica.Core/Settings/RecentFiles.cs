using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using Raffica.Core.Saving;
using Raffica.Core.Viewing;

namespace Raffica.Core.Settings;

/// <summary>Where a document was last read: position, zoom and layout.</summary>
/// <param name="View">The scroll position.</param>
/// <param name="Zoom">The zoom factor, 1 is 100 %.</param>
/// <param name="ZoomMode">How the zoom is derived.</param>
/// <param name="Layout">The page layout.</param>
public sealed record RememberedView(ViewState View, double Zoom, ZoomMode ZoomMode, PageLayoutMode Layout)
{
    /// <summary>The smallest zoom a stored view may have.</summary>
    public const double MinZoom = 0.1;

    /// <summary>The largest zoom a stored view may have.</summary>
    public const double MaxZoom = 8;

    /// <summary>
    /// Whether every value is usable. A file edited by hand or written by another version may hold others. It does not
    /// know the document: the page may lie beyond its end and the fraction beyond its page; whoever restores the view
    /// limits both.
    /// </summary>
    public bool IsValid() =>
        View is not null
        && double.IsFinite(Zoom) && Zoom is >= MinZoom and <= MaxZoom
        && Enum.IsDefined(ZoomMode)
        && Enum.IsDefined(Layout)
        && View.Anchor.Page >= 0
        && double.IsFinite(View.Anchor.Fraction)
        && double.IsFinite(View.HorizontalFromCentre);
}

/// <summary>An entry of the list of recently opened files.</summary>
/// <param name="Path">The full path of the file.</param>
/// <param name="LastOpened">When it was last opened.</param>
/// <param name="View">Where it was last read, or <c>null</c> if that is not known.</param>
/// <param name="Pinned">Whether the user pinned it: a pinned entry never falls away and does not count against <see cref="RecentFiles.MaxEntries"/>.</param>
public sealed record RecentFile(string Path, DateTimeOffset LastOpened, RememberedView? View, [property: JsonPropertyName("pinned")] bool Pinned = false);

/// <summary>
/// The list of recently opened files, newest first: at most <see cref="MaxEntries"/> unpinned entries and at most <see cref="MaxPinned"/> pinned
/// ones (a pinned entry never falls away and is not counted against <see cref="MaxEntries"/>). Paths are compared by the rule
/// of <see cref="PathRules"/> (case-insensitive on Windows, by case on Linux, on macOS the Unicode-normalized form). Not thread-safe: use it from the UI thread only.
/// </summary>
public sealed class RecentFiles
{
    /// <summary>The most unpinned entries the list holds; the oldest fall away.</summary>
    public const int MaxEntries = 30;

    /// <summary>The most entries that can be pinned.</summary>
    public const int MaxPinned = 20;

    private static readonly StringComparer PathComparer = PathRules.Comparer;

    private readonly List<RecentFile> _items = [];

    /// <summary>
    /// Creates the list from entries ordered newest first. Entries with an empty path and later duplicates of a
    /// path are left out, the first <see cref="MaxEntries"/> unpinned entries are kept, and so are the first <see cref="MaxPinned"/> pinned ones
    /// (a pin beyond that count is dropped, the entry itself stays as an unpinned one).
    /// </summary>
    public RecentFiles(IEnumerable<RecentFile>? items = null)
    {
        Items = new ReadOnlyCollection<RecentFile>(_items);
        if (items is null)
        {
            return;
        }

        var pinned = 0;
        var unpinned = 0;
        foreach (var item in items)
        {
            if (item is null || IsEmpty(item.Path) || IndexOf(item.Path) >= 0)
            {
                continue;
            }

            var entry = item;
            if (entry.Pinned && pinned >= MaxPinned)
            {
                entry = entry with { Pinned = false };
            }

            if (entry.Pinned)
            {
                pinned++;
            }
            else if (unpinned >= MaxEntries)
            {
                continue;
            }
            else
            {
                unpinned++;
            }

            _items.Add(entry);
        }
    }

    /// <summary>The entries, newest first.</summary>
    public IReadOnlyList<RecentFile> Items { get; }

    /// <summary>Moves the file to the top and keeps its stored view and its pin; an unknown file is added without a view, unpinned.</summary>
    public void Touch(string path, DateTimeOffset now)
    {
        if (IsEmpty(path))
        {
            return;
        }

        var existing = TryGet(path);
        Put(new RecentFile(path, now, existing?.View, existing?.Pinned ?? false));
    }

    /// <summary>Stores where the file was read and moves it to the top, keeping its pin; an unknown file is added.</summary>
    public void Remember(string path, RememberedView view, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (IsEmpty(path))
        {
            return;
        }

        Put(new RecentFile(path, now, view, TryGet(path)?.Pinned ?? false));
    }

    /// <summary>
    /// Pins or unpins the file; its place in the list does not change. Returns <c>false</c> for an unknown path and for a pin beyond
    /// <see cref="MaxPinned"/>; pinning a pinned file and unpinning an unpinned one succeed and change nothing. Unpinning counts the file against <see cref="MaxEntries"/> again: with
    /// <see cref="MaxEntries"/> unpinned entries already there, the oldest unpinned entry falls away (the one just unpinned, when it is the oldest).
    /// </summary>
    public bool SetPinned(string path, bool pinned)
    {
        var index = IsEmpty(path) ? -1 : IndexOf(path);
        if (index < 0)
        {
            return false;
        }

        var entry = _items[index];
        if (entry.Pinned == pinned)
        {
            return true;
        }

        if (pinned && _items.Count(item => item.Pinned) >= MaxPinned)
        {
            return false;
        }

        _items[index] = entry with { Pinned = pinned };
        TrimUnpinned();
        return true;
    }

    /// <summary>The entry for the path, or <c>null</c>.</summary>
    public RecentFile? TryGet(string path)
    {
        var index = IsEmpty(path) ? -1 : IndexOf(path);
        return index < 0 ? null : _items[index];
    }

    /// <summary>Removes the entry for the path; returns whether there was one.</summary>
    public bool Remove(string path)
    {
        var index = IsEmpty(path) ? -1 : IndexOf(path);
        if (index < 0)
        {
            return false;
        }

        _items.RemoveAt(index);
        return true;
    }

    /// <summary>Removes every entry.</summary>
    public void Clear() => _items.Clear();

    private static bool IsEmpty(string? path) => string.IsNullOrWhiteSpace(path);

    private void Put(RecentFile entry)
    {
        var index = IndexOf(entry.Path);
        if (index >= 0)
        {
            _items.RemoveAt(index);
        }

        _items.Insert(0, entry);
        TrimUnpinned();
    }

    // Unpinned entries beyond MaxEntries fall away, oldest first; pinned ones never do.
    private void TrimUnpinned()
    {
        var excess = _items.Count(item => !item.Pinned) - MaxEntries;
        for (var i = _items.Count - 1; i >= 0 && excess > 0; i--)
        {
            if (!_items[i].Pinned)
            {
                _items.RemoveAt(i);
                excess--;
            }
        }
    }

    private int IndexOf(string path) => _items.FindIndex(item => PathComparer.Equals(item.Path, path));
}
