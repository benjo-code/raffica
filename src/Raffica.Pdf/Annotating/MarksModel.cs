using Avalonia.Threading;
using Raffica.Core.Annotations;
using Raffica.Core.Pdf;
using Raffica.Core.Text;
using Raffica.Pdf.Documents;
using Raffica.Pdf.Viewing;

namespace Raffica.Pdf.Annotating;

/// <summary>
/// The marks of one document as the marks pane lists them. Core has no document-wide listing: the model reads the annotations page by page
/// (<see cref="PdfDocument.GetAnnotationsAsync(int, CancellationToken)"/>, background priority, one page after the other) and only after the
/// page view has drawn its first sharp page, so opening a file asks for nothing. Afterwards only the pages named in
/// <see cref="Raffica.Core.Viewing.ViewerSession.PagesInvalidated"/> are read again; the other pages keep their entries (and so the list its
/// scroll position and selection). Used on the UI thread; the invalidation arrives on any thread and is only posted.
/// </summary>
internal sealed class MarksModel : IDisposable
{
    /// <summary>From this many freehand strokes without a comment on one page, the strokes collapse into one row.</summary>
    public const int GroupThreshold = 5;

    /// <summary>The longest excerpt of a marked text.</summary>
    private const int ExcerptLength = 120;

    private static readonly HashSet<string> s_unlisted = new(StringComparer.Ordinal) { "Link", "Widget", "Popup" };

    // The dispatcher of the UI thread this was made on: events that arrive on pool threads post through it, never through the static
    // Dispatcher.UIThread (which may not exist, or be half made, when the UI thread is gone).
    private readonly Dispatcher _dispatcher = Dispatcher.UIThread;
    private readonly PdfTab _tab;
    private readonly PageView? _view;
    private readonly Func<PdfDocument, int, Task<IReadOnlyList<PdfAnnotation>>>? _read;
    private readonly SortedDictionary<int, IReadOnlyList<MarkEntry>> _pages = [];
    private readonly Dictionary<int, int> _reads = [];
    private readonly HashSet<int> _expanded = [];
    private readonly SortedSet<int> _pending = [];
    private readonly HashSet<int> _failed = [];

    // The entries of the document before a save swapped it, while the new one is read; null else.
    private IReadOnlyList<IReadOnlyList<MarkEntry>>? _before;
    private Task _chain = Task.CompletedTask;
    private PdfDocument? _current;
    private bool _wantAll;
    private bool _allQueued;
    private bool _retried;
    private bool _draining;
    private int _changePosted;
    private bool _started;
    private bool _disposed;

    /// <param name="tab">The document.</param>
    /// <param name="view">
    /// The page view whose first sharp page starts the reading; <see langword="null"/>: start at once (tests, and a view that already
    /// drew its first page).
    /// </param>
    /// <param name="read">Reads the annotations of a page instead of the document (tests only); <see langword="null"/>: the document.</param>
    public MarksModel(PdfTab tab, PageView? view = null, Func<PdfDocument, int, Task<IReadOnlyList<PdfAnnotation>>>? read = null)
    {
        ArgumentNullException.ThrowIfNull(tab);
        _tab = tab;
        _view = view;
        _read = read;
        _tab.Session.PagesInvalidated += OnPagesInvalidated;
        _tab.Session.Changed += OnSessionChanged;
        if (view is null || view.FirstSharpPageShown)
        {
            Start();
        }
        else
        {
            view.FirstSharpPage += Start;
        }
    }

    /// <summary>Raised on the UI thread after the entries of some pages changed (not for every page of a long first read: the consumer may collapse bursts).</summary>
    public event Action? Changed;

    /// <summary>The task that ends when every read started so far is done.</summary>
    public Task Idle => _chain;

    /// <summary>How many page reads were made so far (for tests).</summary>
    public int ReadCount
    {
        get
        {
            var count = 0;
            foreach (var reads in _reads.Values)
            {
                count += reads;
            }

            return count;
        }
    }

    /// <summary>Whether the first read of all pages is done (until then "no marks" would be a guess).</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Whether the document has a mark that the list shows (whatever the filter).</summary>
    public bool HasMarks => _pages.Values.Any(p => p.Count > 0);

    /// <summary>How often a page was read (for tests).</summary>
    public int ReadsOf(int page) => _reads.GetValueOrDefault(page);

    /// <summary>
    /// Reads the marks of some pages (all pages when <paramref name="pages"/> is <see langword="null"/>), one after the other at background
    /// priority, after the reads that were asked for before. Before the first sharp page of the view nothing is read: the first read
    /// takes every page then. Never throws.
    /// </summary>
    /// <param name="pages">The 0-based pages, or <see langword="null"/> for all.</param>
    /// <returns>The task that ends when the pages are read.</returns>
    public Task RefreshAsync(IReadOnlySet<int>? pages)
    {
        if (!_started || _disposed)
        {
            return _chain;
        }

        // A new request gives the pages that failed before one more try; the pages queued so far are read once, however often they were named.
        _retried = false;
        if (pages is null)
        {
            _wantAll = true;
        }
        else
        {
            foreach (var page in pages)
            {
                _pending.Add(page);
            }
        }

        Kick();
        return _chain;
    }

    /// <summary>The rows of the list for a filter: sorted by page, top, left and index; many plain strokes of one page are one group row.</summary>
    /// <param name="filter">Which marks.</param>
    /// <returns>The rows, a group followed by its strokes while it is expanded.</returns>
    public IReadOnlyList<MarkRow> Rows(MarkFilter filter)
    {
        var rows = new List<MarkRow>();
        foreach (var (page, entries) in _pages)
        {
            var shown = entries.Where(e => e.Matches(filter)).ToList();
            var strokes = shown.Where(e => e.IsPlainStroke).ToList();
            var grouped = strokes.Count >= GroupThreshold;
            var expanded = grouped && _expanded.Contains(page);
            var groupAdded = false;
            foreach (var entry in shown)
            {
                if (grouped && entry.IsPlainStroke)
                {
                    if (!groupAdded)
                    {
                        rows.Add(new GroupRow(page, strokes, expanded));
                        groupAdded = true;
                    }

                    if (expanded)
                    {
                        rows.Add(new EntryRow(entry, InGroup: true));
                    }

                    continue;
                }

                rows.Add(new EntryRow(entry));
            }
        }

        return rows;
    }

    /// <summary>The marks of a filter counted over all pages, and the pages they are on.</summary>
    /// <param name="filter">Which marks.</param>
    /// <returns>The number of marks and the number of pages that have one.</returns>
    public (int Marks, int Pages, int FirstPage) Count(MarkFilter filter)
    {
        var marks = 0;
        var pages = 0;
        var first = -1;
        foreach (var (page, entries) in _pages)
        {
            var count = entries.Count(e => e.Matches(filter));
            if (count > 0)
            {
                marks += count;
                pages++;
                first = first < 0 ? page : first;
            }
        }

        return (marks, pages, first);
    }

    /// <summary>
    /// The number of marks of a filter, or null while it is not known: before the first read of all pages is done. While a document that a save swapped is read again it is the number of before,
    /// so a count on screen does not go and come back.
    /// </summary>
    /// <param name="filter">Which marks.</param>
    public int? KnownCount(MarkFilter filter) =>
        IsLoaded ? Count(filter).Marks : _before?.Sum(entries => entries.Count(e => e.Matches(filter)));

    /// <summary>The summary line of the list for a filter ("3 marks on 2 pages"); empty while there is no mark of that kind.</summary>
    /// <param name="filter">Which marks.</param>
    /// <returns>The text in the UI language.</returns>
    public string Summary(MarkFilter filter)
    {
        var (marks, pages, first) = Count(filter);
        return marks switch
        {
            0 => string.Empty,
            1 => PdfStrings.Fill(PdfStrings.MarkSummaryOneFormat, first + 1),
            _ when pages == 1 => PdfStrings.Fill(PdfStrings.MarkSummaryOnePageFormat, marks, first + 1),
            _ => PdfStrings.Fill(PdfStrings.MarkSummaryPagesFormat, marks, pages),
        };
    }

    /// <summary>Whether the freehand strokes of a page are shown one by one.</summary>
    public bool IsExpanded(int page) => _expanded.Contains(page);

    /// <summary>Opens the group of a page, or closes it.</summary>
    public void ToggleGroup(int page)
    {
        if (!_expanded.Remove(page))
        {
            _expanded.Add(page);
        }

        Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _tab.Session.PagesInvalidated -= OnPagesInvalidated;
        _tab.Session.Changed -= OnSessionChanged;
        if (_view is not null)
        {
            _view.FirstSharpPage -= Start;
        }
    }

    private void Start()
    {
        if (_started || _disposed)
        {
            return;
        }

        _started = true;
        if (_view is not null)
        {
            _view.FirstSharpPage -= Start;
        }

        _ = RefreshAsync(null);
    }

    // Any thread: only posts. The pages are read on the UI thread, and never waited for here.
    private void OnPagesInvalidated(IReadOnlySet<int> pages)
    {
        var copy = pages.ToHashSet();
        _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _ = RefreshAsync(copy);
            }
        });
    }

    // Any thread (the session raises it after every change of state, a save that swaps the document included): only posts. When the
    // document of the tab is another one than the one read, the pages are read again from the new one.
    private void OnSessionChanged()
    {
        if (Interlocked.Exchange(ref _changePosted, 1) != 0)
        {
            return;
        }

        _dispatcher.Post(() =>
        {
            Volatile.Write(ref _changePosted, 0);
            if (!_disposed && _started && _tab.Session.Document is { } document && !ReferenceEquals(document, _current))
            {
                Kick();
            }
        });
    }

    private void Kick()
    {
        if (!_draining)
        {
            _draining = true;
            _chain = DrainAsync(_chain);
        }
    }

    // Reads the queued pages one after the other, always from the document the tab has now: a result read from a document that was
    // replaced meanwhile (a save, a reopen) is dropped and everything is read again from the new one. A page that cannot be read gets
    // one more try per request and then stays failed; while any page is failed or queued the model is not loaded.
    private async Task DrainAsync(Task previous)
    {
        await previous;
        try
        {
            while (!_disposed && _tab.Session.Document is { } document)
            {
                if (!ReferenceEquals(document, _current))
                {
                    _current = document;
                    _wantAll = true;
                    _failed.Clear();
                    _retried = false;
                    if (IsLoaded)
                    {
                        _before = [.. _pages.Values];
                    }

                    IsLoaded = false;
                }

                if (_wantAll)
                {
                    _wantAll = false;
                    _allQueued = true;
                    for (var i = 0; i < document.PageCount; i++)
                    {
                        _pending.Add(i);
                    }
                }

                if (_pending.Count == 0)
                {
                    if (_failed.Count == 0 || _retried)
                    {
                        break;
                    }

                    _retried = true;
                    _pending.UnionWith(_failed);
                    _failed.Clear();
                    continue;
                }

                var page = _pending.Min;
                _pending.Remove(page);
                if (page < 0 || page >= document.PageCount)
                {
                    _failed.Remove(page);
                    if (_pages.Remove(page))
                    {
                        Changed?.Invoke();
                    }

                    continue;
                }

                var entries = await ReadPageAsync(document, page);
                if (_disposed)
                {
                    return;
                }

                if (!ReferenceEquals(document, _tab.Session.Document))
                {
                    // The document was replaced while the page was read: the result belongs to the old one, the next turn starts over.
                    continue;
                }

                if (entries is null)
                {
                    _failed.Add(page);
                    continue;
                }

                _failed.Remove(page);
                var had = _pages.TryGetValue(page, out var old) && old.Count > 0;
                _pages[page] = entries;
                if (had || entries.Count > 0)
                {
                    Changed?.Invoke();
                }
            }
        }
        finally
        {
            _draining = false;
        }

        if (_disposed || !_allQueued || IsLoaded || _pending.Count > 0 || !ReferenceEquals(_current, _tab.Session.Document))
        {
            return;
        }

        if (_failed.Count == 0)
        {
            IsLoaded = true;
            _before = null;
            Changed?.Invoke();
        }
        else if (_before is not null)
        {
            // Some pages of the new document cannot be read: the number of before would stay for good, so it is unknown again.
            _before = null;
            Changed?.Invoke();
        }
    }

    // The entries of a page, or null when the page cannot be read now (the entries of the last read stay).
    private async Task<IReadOnlyList<MarkEntry>?> ReadPageAsync(PdfDocument document, int page)
    {
        IReadOnlyList<PdfAnnotation> read;
        try
        {
            read = await (_read?.Invoke(document, page) ?? document.GetAnnotationsAsync(page));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The document went away or the page is damaged: the page keeps what it had.
            return null;
        }
        finally
        {
            _reads[page] = _reads.GetValueOrDefault(page) + 1;
        }

        var listed = read.Where(a => !s_unlisted.Contains(a.Subtype)).ToList();
        PageText? text = null;
        if (listed.Any(a => a.Kind is AnnotationKind.Highlight or AnnotationKind.Underline or AnnotationKind.StrikeOut))
        {
            try
            {
                text = await document.GetPageTextAsync(page, PdfPriority.Background);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // No text, no excerpt; the entries are listed all the same.
            }
        }

        return listed
            .OrderBy(a => a.Bounds.Top).ThenBy(a => a.Bounds.Left).ThenBy(a => a.Index)
            .Select(a => new MarkEntry(new AnnotationLocator(a.Page, a.Index, a.Name), a, ExcerptOf(a, text), LockReasonOf(a)))
            .ToList();
    }

    private static string? ExcerptOf(PdfAnnotation annotation, PageText? text)
    {
        if (annotation.TextBox is { } box)
        {
            return Shorten(box.Text);
        }

        if (text is null || annotation.Kind is not (AnnotationKind.Highlight or AnnotationKind.Underline or AnnotationKind.StrikeOut))
        {
            return null;
        }

        var excerpt = AnnotationExcerpt.For(annotation, text, ExcerptLength);
        return excerpt.Length == 0 ? null : excerpt;
    }

    private static string? Shorten(string text)
    {
        var one = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return one.Length == 0 ? null : one.Length <= ExcerptLength ? one : one[..(ExcerptLength - 1)] + "…";
    }

    private static string? LockReasonOf(PdfAnnotation a)
    {
        if (a.Kind == AnnotationKind.Other)
        {
            return PdfStrings.MarkOtherReason;
        }

        if (!a.Editable)
        {
            return PdfStrings.MarkRepliesReason;
        }

        if (a.Kind == AnnotationKind.TextBox)
        {
            return a.GeometryEditable ? null : PdfStrings.MarkTextBoxLockedReason;
        }

        return a.Kind is AnnotationKind.Highlight or AnnotationKind.Underline or AnnotationKind.StrikeOut || a.GeometryEditable
            ? null
            : PdfStrings.SelectLockedReason;
    }
}
