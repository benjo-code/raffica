using Avalonia;
using Avalonia.Media;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using TextBox = Raffica.Write.Layout.TextBox;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.Write.Viewing;

/// <summary>
/// What the find bar needs of the page view: the marks of the hits, drawn over the pages by the editing overlay; showing one range, which waits for its page; and the two replaces, each one
/// <see cref="EditSession"/> command that lays out through the last page in view.
/// </summary>
/// <remarks>
/// The marks never enter a <c>LaidOutPage</c>: print and export do not see them. They are ranges of one state of the content: after any change of it (an edit, an undo, a field refresh) they are not drawn, whoever
/// asks. Drawing them costs the lines of the visible pages and the marks on those (<c>DocumentLayout.AddRangeBoxes</c>) and touches no visual. Showing a range never lays out a page on the UI thread: it waits for the
/// background layout, and a scroll, a zoom, a click or an edit of the user ends the wait.
/// </remarks>
internal sealed partial class PageView
{
    /// <summary>The most boxes of marks drawn on one page (a page that holds more is a file made to be slow).</summary>
    internal const int MaxMarkBoxes = 4000;

    /// <summary>The strength of the tint of every hit, of the current hit on top of it, and (in <c>PageView.Editing</c>) of the selection, which Find puts on the current hit: all three lie over the same text, so together they must leave black text 4.5 : 1 (WCAG AA, found by the live pass: 3.99 : 1 with 0.3 for the current hit; <c>FindTintTests</c>).</summary>
    internal const double MarkOpacity = 0.18;

    /// <inheritdoc cref="MarkOpacity"/>
    internal const double CurrentMarkOpacity = 0.15;

    private FindMarkSet? _find;
    private (Func<TextRange?> Resolve, bool Select, Action<TextRange>? Shown, SelectionMark Mark)? _show;
    private bool _keepScroll;
    private bool _placingShown;
    private int _userMoves;

    /// <summary>
    /// The selection as it is now. Something that waits and then selects (the search, a range that waits for its page) takes this when it is asked for and does nothing to the selection once
    /// <see cref="SelectionMovedSince"/> says the user has taken it elsewhere.
    /// </summary>
    internal SelectionMark MarkSelection() => new(_userMoves, _tab.IsDisposed ? null : _tab.Editor?.Selection);

    /// <summary>
    /// Whether the user has used the selection since <paramref name="mark"/>: a press on the page, a caret move or selection by pointer or keys (also one that ends where it began, or that a save has queued), or any other
    /// change of the selection. The range this view shows for <see cref="ShowRange(TextRange, bool)"/> is no such move.
    /// </summary>
    internal bool SelectionMovedSince(SelectionMark mark) =>
        _userMoves != mark.UserMoves
        || (mark.Selection is { } before && !_tab.IsDisposed && _tab.Editor?.Selection is { } now && !(SamePosition(before.Start, now.Start) && SamePosition(before.End, now.End)));

    // The user takes the selection: whatever waits to show a range gives up.
    private void NoteUserSelection()
    {
        _userMoves++;
        _show = null;
    }

    /// <summary>The marks that are drawn now: empty without a search and when the content has changed since they were set.</summary>
    internal IReadOnlyList<TextRange> FindMarks => CurrentFindSet?.All ?? [];

    /// <summary>The mark that is drawn stronger (the current hit), or null.</summary>
    internal TextRange? CurrentFindMark => CurrentFindSet?.Current;

    /// <summary>True while a range waits for its page to be laid out.</summary>
    internal bool IsShowPending => _show is not null;

    private FindMarkSet? CurrentFindSet => _find is { } set && !_released && !_tab.IsDisposed && set.Moves == _tab.Docx.Model.Edits.Moves ? set : null;

    /// <summary>Puts the marks of the hits over the pages (an empty list and no current hit remove them). The ranges are those of the content as it is now; they are not drawn after it changes.</summary>
    internal void SetFindMarks(IReadOnlyList<TextRange> marks, TextRange? current)
    {
        ArgumentNullException.ThrowIfNull(marks);
        if (_released || _tab.IsDisposed || (marks.Count == 0 && current is null))
        {
            if (_find is null)
            {
                return;
            }

            _find = null;
        }
        else
        {
            var paragraphs = new Dictionary<Paragraph, (StoryRef Story, List<(int Start, int End)> Ranges)>(ReferenceEqualityComparer.Instance);
            foreach (var mark in marks)
            {
                if (!paragraphs.TryGetValue(mark.Start.Paragraph, out var entry))
                {
                    entry = (mark.Start.Story, []);
                    paragraphs[mark.Start.Paragraph] = entry;
                }

                entry.Ranges.Add((mark.Start.Offset, mark.End.Offset));
            }

            foreach (var entry in paragraphs.Values)
            {
                // The hits of a paragraph come in order; the drawing relies on it.
                entry.Ranges.Sort(static (a, b) => a.Start.CompareTo(b.Start));
            }

            _find = new FindMarkSet(_tab.Docx.Model.Edits.Moves, marks, current, paragraphs);
        }

        _overlay.InvalidateVisual();
    }

    /// <summary>What the visible pages are now: the layout, its revision and the first and last page in view. The same key means the same paragraphs in view.</summary>
    internal (object? Layout, int Revision, int First, int Last) VisiblePagesKey()
    {
        EnsureCurrent();
        if (_scroller is not { Count: > 0 } scroller || _builtLayout is not { } layout)
        {
            return (null, 0, 0, -1);
        }

        var (first, last) = scroller.Visible(_offsetY, _viewport.Height);
        return (layout, _builtRevision, first, last);
    }

    /// <summary>The paragraphs with a line on a page in view, each once.</summary>
    internal IReadOnlyList<Paragraph> VisibleParagraphs()
    {
        var (_, _, first, last) = VisiblePagesKey();
        if (_builtLayout is not { } layout)
        {
            return [];
        }

        var paragraphs = new List<Paragraph>();
        var seen = new HashSet<Paragraph>(ReferenceEqualityComparer.Instance);
        for (var page = first; page <= last; page++)
        {
            foreach (var (_, paragraph) in layout.ParagraphsOn(page))
            {
                if (seen.Add(paragraph))
                {
                    paragraphs.Add(paragraph);
                }
            }
        }

        return paragraphs;
    }

    /// <summary>
    /// Scrolls to a range and, with <paramref name="select"/>, makes it the selection. When its page is not laid out yet both wait for it (<see cref="IsShowPending"/>); the whole document is never laid out for it
    /// on the UI thread. A range that the finished layout does not show is dropped, and so is one asked for or still waiting while a save runs.
    /// </summary>
    public void ShowRange(TextRange range, bool select) => ShowRange(() => range, select, null);

    /// <summary>
    /// <see cref="ShowRange(TextRange, bool)"/> for a range that is asked again when its page may be there (offsets can differ before and after a paragraph is laid out); null ends the wait.
    /// <paramref name="shown"/> hears the range once it is shown.
    /// </summary>
    internal void ShowRange(Func<TextRange?> resolve, bool select, Action<TextRange>? shown)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        if (_released)
        {
            return;
        }

        CancelPendingAnchor();
        _show = (resolve, select, shown, MarkSelection());
        TryShow();
    }

    /// <summary>Ends the wait for the page of a range.</summary>
    internal void CancelShow() => _show = null;

    private void TryShow()
    {
        if (_show is not { } show || _released || _tab.IsDisposed)
        {
            return;
        }

        // The selection is the user's: once it has moved the wait is over, with nothing selected and nothing scrolled. A save ends it too: it queues what is typed, and a range selected now would be selected in front
        // of that text, so the next key would replace it.
        if (_runner.IsFaulted || _tab.Editor is { IsReadingModel: true } || SelectionMovedSince(show.Mark))
        {
            _show = null;
            return;
        }

        if (!CanPlaceCaret || ActiveLayout() is not { } layout)
        {
            return;
        }

        if (show.Resolve() is not { } range)
        {
            _show = null;
            return;
        }

        if (layout.Caret(range.Start, CurrentPage) is not { } box || layout.Caret(range.End, box.Page) is null || _scroller is not { } scroller || box.Page >= scroller.Count)
        {
            if (layout.IsComplete)
            {
                _show = null;
            }

            return;
        }

        _show = null;
        if (show.Select)
        {
            SelectRange(range);
        }

        EnsureCurrent();
        if (_scroller is { } now && box.Page < now.Count)
        {
            var page = now.RectOf(box.Page).Translate(new Vector(LeftShift(now), -_offsetY));
            var top = page.Y + (box.Top * now.Scale);
            var left = page.X + (box.X * now.Scale);
            var y = _offsetY;
            var x = _offsetX;
            if (top < RevealMargin || top + (box.Height * now.Scale) > _viewport.Height - RevealMargin)
            {
                // A hit out of view comes a third of the view below the top, with its context around it.
                y += top - (_viewport.Height / 3);
            }

            if (left < RevealMargin)
            {
                x += left - RevealMargin;
            }
            else if (left > _viewport.Width - RevealMargin)
            {
                x += left - (_viewport.Width - RevealMargin);
            }

            ScrollTo(x, y);
        }

        show.Shown?.Invoke(range);
    }

    private void SelectRange(TextRange range)
    {
        var session = _tab.EnsureEditor();
        AttachSession(session);
        SyncActiveMode();
        CancelComposition();
        _goalFor = null;

        // A hit is never in a header or footer: the view leaves one that is being edited.
        if (_story is not null)
        {
            _story = null;
            _bodySelection = null;
        }

        // This selection is the one that was asked for, not a move of the user.
        _placingShown = true;
        try
        {
            Place(session, range, CaretAffinity.Downstream);
        }
        finally
        {
            _placingShown = false;
        }

        InvalidateAll();
    }

    /// <summary>Replaces one search hit (<see cref="EditSession.Replace"/>); null when nothing was replaced.</summary>
    internal EditResult? ReplaceHit(SearchHit hit, string replacement) =>
        SessionForCommand() is { } session ? session.Replace(hit, replacement, ThroughPageInView()) : null;

    /// <summary>Replaces the search hits as one undo step (<see cref="EditSession.ReplaceAll"/>) without scrolling to the caret, which goes to the first replaced place; null when the document cannot be edited now.</summary>
    internal ReplaceAllResult? ReplaceAllHits(IReadOnlyList<SearchHit> hits, string replacement)
    {
        if (SessionForCommand() is not { } session)
        {
            return null;
        }

        _keepScroll = true;
        try
        {
            return session.ReplaceAll(hits, replacement, ThroughPageInView());
        }
        finally
        {
            _keepScroll = false;
        }
    }

    private void DrawFind(DrawingContext context)
    {
        if (CurrentFindSet is not { } set || _scroller is not { Count: > 0 } scroller || _builtLayout is not { } layout)
        {
            return;
        }

        var scaling = Avalonia.Controls.TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var (first, last) = scroller.Visible(_offsetY, _viewport.Height);
        var left = LeftShift(scroller);
        var tint = BrushOf("Raffica.Brush.Paper.Selection", Brushes.SteelBlue);

        // The current hit differs by its outline as well, not by the strength of the tint alone.
        var outline = new Pen(BrushOf("Raffica.Brush.Paper.Edge", Brushes.Black), 1);
        var boxes = new List<TextBox>();
        for (var index = first; index <= last && index < scroller.Count; index++)
        {
            var page = Snap(scroller.RectOf(index).Translate(new Vector(left, -_offsetY)), scaling);
            Rect On(TextBox box) => new(page.X + (box.X * scroller.Scale), page.Y + (box.Y * scroller.Scale), box.Width * scroller.Scale, box.Height * scroller.Scale);

            boxes.Clear();
            layout.AddRangeBoxes(
                index,
                (story, paragraph) => set.Paragraphs.TryGetValue(paragraph, out var entry) && entry.Story == story ? entry.Ranges : null,
                boxes,
                MaxMarkBoxes);
            using (context.PushClip(page))
            {
                using (context.PushOpacity(MarkOpacity))
                {
                    foreach (var box in boxes)
                    {
                        context.FillRectangle(tint, On(box));
                    }
                }

                if (set.Current is not { } current)
                {
                    continue;
                }

                foreach (var box in layout.SelectionBoxes(current, index))
                {
                    using (context.PushOpacity(CurrentMarkOpacity))
                    {
                        context.FillRectangle(tint, On(box));
                    }

                    context.DrawRectangle(null, outline, On(box).Inflate(0.5));
                }
            }
        }
    }

    /// <summary>The selection at one moment: the count of the user's selection moves and the range that was selected (null without an editing session).</summary>
    internal readonly record struct SelectionMark(int UserMoves, TextRange? Selection);

    // The marks of one state of the content: all of them, the current one and, for the drawing, the offsets of each paragraph in order.
    private sealed record FindMarkSet(long Moves, IReadOnlyList<TextRange> All, TextRange? Current, Dictionary<Paragraph, (StoryRef Story, List<(int Start, int End)> Ranges)> Paragraphs);
}
