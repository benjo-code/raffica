using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using Raffica.Write.Commands;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using TextBox = Raffica.Write.Layout.TextBox;

namespace Raffica.Write.Viewing;

/// <summary>
/// The anchor marks of the comments: the range of every thread that is not resolved, filled with the colour of its author at 25 percent, and with 40 percent for the thread that is selected (the one the caret is in, or the one the
/// comments pane or the walk went to). They are drawn by the editing overlay over the pages in view and never enter a <c>LaidOutPage</c>, so print and export do not see them.
/// </summary>
/// <remarks>
/// A frame and a pointer move read no model. The ranges of the threads are read from the model when the view has changed (a first time after the first frames, then once when typing pauses, never inside a render pass), and the
/// boxes of the lines they touch are worked out from the layout for each page the first time it is drawn and kept for the layout's revision and the marks it was made for (<see cref="CommentBoxPasses"/> counts them). While the marks
/// are older than the content nothing is drawn: a range of an older state would lie on the wrong text. A document with no comment makes nothing of this (no read, no timer).
/// </remarks>
internal sealed partial class PageView
{
    /// <summary>The strength of the mark of a thread.</summary>
    internal const double CommentMarkOpacity = 0.25;

    /// <summary>The strength of the mark of the selected thread.</summary>
    internal const double CommentSelectedMarkOpacity = 0.40;

    // A document made to be slow: the threads that are marked and the paragraphs of one range are bounded.
    private const int MaxMarkedThreads = 2000;
    private const int MaxMarkedParagraphs = 2000;

    private CommentMarkSet? _commentMarks;
    private FormatDisplayRefresh? _commentRefresh;
    private bool _commentMarksPosted;
    private TimeSpan _commentRefreshDelay = TimeSpan.FromMilliseconds(200);
    private (object? Layout, int Revision, CommentMarkSet Set, Dictionary<int, List<MarkedBox>> Pages)? _commentBoxes;

    /// <summary>How many times the threads were read from the model for the marks (tests; 0 before a document with comments was first shown).</summary>
    internal int CommentMarkBuilds { get; private set; }

    /// <summary>Whether the boxes of the page are worked out and kept now (tests: which pages a draw touched, whatever number of draws it took to get there).</summary>
    internal bool CommentBoxesKnownFor(int page) => _commentBoxes?.Pages.ContainsKey(page) == true;

    /// <summary>How many times the boxes of a page were worked out from the layout for the marks (tests); a draw that finds them kept adds none.</summary>
    internal int CommentBoxPasses { get; private set; }

    /// <summary>The root of the thread that is drawn stronger, null for none or while the marks are not current (tests).</summary>
    internal Comment? SelectedCommentMark => CurrentCommentMarks?.Selected;

    /// <summary>How many threads have a mark that is drawn now (resolved threads have none; tests).</summary>
    internal int MarkedCommentThreads => CurrentCommentMarks?.Threads.Count ?? 0;

    private CommentMarkSet? CurrentCommentMarks => _commentMarks is { } set && !_released && !_tab.IsDisposed && ReferenceEquals(set.Model, _tab.Docx.Model) && set.Moves == _tab.Docx.Model.Edits.Moves ? set : null;

    /// <summary>How long typing must pause before the comments are read again for the marks (tests make it long and drive the pause by hand with <see cref="FlushCommentMarks"/>).</summary>
    internal TimeSpan CommentRefreshDelay
    {
        get => _commentRefreshDelay;
        set
        {
            _commentRefresh?.Dispose();
            _commentRefresh = null;
            _commentRefreshDelay = value;
        }
    }

    /// <summary>Runs the read that waits for a pause in typing now, or the first read that is posted (tests do not wait for the delay).</summary>
    internal void FlushCommentMarks()
    {
        if (_commentRefresh is { IsPending: true } refresh)
        {
            refresh.Flush();
        }
        else
        {
            ReadCommentMarks();
        }
    }

    // Called when the view changed (never inside the render or arrange pass).
    private void RefreshCommentMarks()
    {
        if (_released || _tab.IsDisposed)
        {
            return;
        }

        var model = _tab.Docx.Model;
        if (_tab.Docx.IsPrefix || model.Comments is not { Comments.Count: > 0 })
        {
            if (_commentMarks is not null)
            {
                _commentMarks = null;
                _commentBoxes = null;
                _overlay.InvalidateVisual();
            }

            return;
        }

        if (_builtLayout is null || !FirstSharpPageShown)
        {
            return;
        }

        if (CurrentCommentMarks is { } set)
        {
            // The content is as it was read: only the selected thread can differ, and that is a look-up in what the editor has read already.
            var selected = SelectedThread(set);
            if (!ReferenceEquals(selected, set.Selected))
            {
                _commentMarks = set.WithSelected(selected);
                _overlay.InvalidateVisual();
            }

            return;
        }

        if (_commentMarks is null && !_commentMarksPosted)
        {
            _commentMarksPosted = true;
            _dispatcher.Post(
                () =>
                {
                    _commentMarksPosted = false;
                    ReadCommentMarks();
                },
                DispatcherPriority.Background);
            return;
        }

        (_commentRefresh ??= new FormatDisplayRefresh(ReadCommentMarks, _commentRefreshDelay)).Request();
    }

    // The selection moved (it fires per typed character, so this stays trivial): with marks that are current the stronger thread is looked up in the marks themselves (no editor read, no allocation), after an edit
    // the marks are stale and nothing is done until the debounced read.
    private void OnCommentSelectionChanged()
    {
        if (!_released && CurrentCommentMarks is not null)
        {
            RefreshCommentMarks();
        }
    }

    private void ReadCommentMarks()
    {
        var model = _tab.Docx.Model;
        if (_released || _tab.IsDisposed || _tab.Docx.IsPrefix || _builtLayout is not { } layout || model.Comments is not { Comments.Count: > 0 })
        {
            return;
        }

        CommentMarkBuilds++;

        // One walk: the editor has read the comments of this state with the hosts of the active layout (when that is the layout drawn) and remembers them for its edit moves; without a session the view reads them itself.
        var view = _tab.Editor is { BlockedReason: null } session && ReferenceEquals(session.ActiveLayout, layout) ? session.Editor.ReadComments() : CommentAnchors.View(model, layout.ProjectionHost);
        var threads = new List<CommentThreadMark>();
        var byParagraph = new Dictionary<Paragraph, List<(CommentThreadMark Thread, CommentSpan Span)>>(ReferenceEqualityComparer.Instance);
        var rootOf = new Dictionary<Comment, Comment>(ReferenceEqualityComparer.Instance);
        var indexes = new Dictionary<StoryRef, CommentAnchors.ParagraphIndex?>();
        foreach (var thread in view.Threads)
        {
            if (threads.Count >= MaxMarkedThreads)
            {
                break;
            }

            if (thread.Root.Done || view.AnchorOf(thread.Root) is not { } anchor || (anchor.Start.Paragraph == anchor.End.Paragraph && anchor.Start.Offset >= anchor.End.Offset))
            {
                continue;
            }

            var spans = new List<CommentSpan>();
            if (ReferenceEquals(anchor.Start.Paragraph, anchor.End.Paragraph))
            {
                spans.Add(new CommentSpan(anchor.Story, anchor.Start.Paragraph, anchor.Start.Offset, anchor.End.Offset));
            }
            else
            {
                // One walk of a story for all its threads, not one per thread (a view of thousands of threads over a long story).
                if (!indexes.TryGetValue(anchor.Story, out var index))
                {
                    indexes[anchor.Story] = index = CommentAnchors.IndexParagraphs(model, anchor.Story);
                }

                var paragraphs = index is null ? [] : CommentAnchors.ParagraphsBetween(index, anchor.Start, anchor.End, MaxMarkedParagraphs);
                for (var i = 0; i < paragraphs.Count; i++)
                {
                    spans.Add(new CommentSpan(anchor.Story, paragraphs[i], i == 0 ? anchor.Start.Offset : 0, i == paragraphs.Count - 1 && ReferenceEquals(paragraphs[i], anchor.End.Paragraph) ? anchor.End.Offset : int.MaxValue));
                }
            }

            var mark = new CommentThreadMark(thread.Root, AuthorColors.For(thread.Root.Author), spans);
            threads.Add(mark);
            rootOf[thread.Root] = thread.Root;
            foreach (var reply in thread.Replies)
            {
                rootOf[reply] = thread.Root;
            }

            foreach (var span in spans)
            {
                if (!byParagraph.TryGetValue(span.Paragraph, out var list))
                {
                    byParagraph[span.Paragraph] = list = [];
                }

                list.Add((mark, span));
            }
        }

        var seed = new CommentMarkSet(model, model.Edits.Moves, threads, null) { ByParagraph = byParagraph, RootOf = rootOf };
        _commentMarks = seed.WithSelected(SelectedThread(seed));
        _commentBoxes = null;
        _overlay.InvalidateVisual();
    }

    // The thread that is selected: the one the pane or the walk chose while the selection is still that choice, else the one that holds the caret. Both come from the marks (the spans of each thread by paragraph),
    // never from the editor: the lookup is the caret's paragraph and nothing proportional to the document. A caret at either edge counts as inside; the innermost (latest start) wins.
    private Comment? SelectedThread(CommentMarkSet set)
    {
        if (set.Threads.Count == 0 || _tab.Editor is not { BlockedReason: null } session)
        {
            return null;
        }

        if (session.Selection == _commentSelection && _commentChosen is { } chosen)
        {
            return set.RootOf.TryGetValue(chosen, out var chosenRoot) ? chosenRoot : null;
        }

        if (session.Caret is not { } caret || !set.ByParagraph.TryGetValue(caret.Paragraph, out var entries))
        {
            return null;
        }

        Comment? best = null;
        var bestStart = int.MinValue;
        foreach (var (thread, span) in entries)
        {
            if (span.Story != caret.Story || caret.Offset < span.Start || caret.Offset > span.End)
            {
                continue;
            }

            // A thread that began in an earlier paragraph started before any that begins here.
            var start = ReferenceEquals(thread.Spans[0].Paragraph, caret.Paragraph) ? span.Start : -1;
            if (start >= bestStart)
            {
                best = thread.Root;
                bestStart = start;
            }
        }

        return best;
    }

    // The overlay: only what the layout and the marks already hold. No model, no visual.
    private void DrawComments(DrawingContext context)
    {
        if (CurrentCommentMarks is not { } set || set.Groups.Count == 0 || _scroller is not { Count: > 0 } scroller || _builtLayout is not { } layout)
        {
            return;
        }

        var scaling = Avalonia.Controls.TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var (first, last) = scroller.Visible(_offsetY, _viewport.Height);
        var left = LeftShift(scroller);
        if (_commentBoxes is not { } kept || !ReferenceEquals(kept.Layout, layout) || kept.Revision != _builtRevision || !ReferenceEquals(kept.Set, set))
        {
            kept = (layout, _builtRevision, set, []);
            _commentBoxes = kept;
        }

        for (var index = first; index <= last && index < scroller.Count; index++)
        {
            if (!kept.Pages.TryGetValue(index, out var boxes))
            {
                boxes = BoxesOfPage(layout, set, index);
                kept.Pages[index] = boxes;
            }

            if (boxes.Count == 0)
            {
                continue;
            }

            var page = Snap(scroller.RectOf(index).Translate(new Vector(left, -_offsetY)), scaling);
            using (context.PushClip(page))
            {
                foreach (var box in boxes)
                {
                    var group = set.Groups[box.Group];
                    using (context.PushOpacity(group.Selected ? CommentSelectedMarkOpacity : CommentMarkOpacity))
                    {
                        context.FillRectangle(group.Brush, new Rect(page.X + (box.Box.X * scroller.Scale), page.Y + (box.Box.Y * scroller.Scale), box.Box.Width * scroller.Scale, box.Box.Height * scroller.Scale));
                    }
                }
            }
        }
    }

    private List<MarkedBox> BoxesOfPage(DocumentLayout layout, CommentMarkSet set, int index)
    {
        CommentBoxPasses++;
        var result = new List<MarkedBox>();
        var boxes = new List<TextBox>();
        for (var g = 0; g < set.Groups.Count; g++)
        {
            var group = set.Groups[g];
            boxes.Clear();
            layout.AddRangeBoxes(index, (story, paragraph) => group.Paragraphs.TryGetValue(paragraph, out var entry) && entry.Story == story ? entry.Ranges : null, boxes, MaxMarkBoxes);
            result.AddRange(boxes.Select(b => new MarkedBox(b, g)));
        }

        return result;
    }

    private readonly record struct MarkedBox(TextBox Box, int Group);

    private readonly record struct CommentSpan(StoryRef Story, Paragraph Paragraph, int Start, int End);

    private sealed record CommentThreadMark(Comment Root, uint Color, IReadOnlyList<CommentSpan> Spans);

    /// <summary>One group of marks that are drawn alike: an author's colour and whether the thread is the selected one, with the ranges of every paragraph in order and not overlapping.</summary>
    private sealed record MarkGroup(uint Color, bool Selected, IBrush Brush, Dictionary<Paragraph, (StoryRef Story, List<(int Start, int End)> Ranges)> Paragraphs);

    /// <summary>The marks of one state of the content (the model and its edit moves), with the thread that is drawn stronger.</summary>
    private sealed class CommentMarkSet(WordDocument model, long moves, IReadOnlyList<CommentThreadMark> threads, Comment? selected)
    {
        public WordDocument Model { get; } = model;

        public long Moves { get; } = moves;

        public IReadOnlyList<CommentThreadMark> Threads { get; } = threads;

        public Comment? Selected { get; } = selected;

        /// <summary>The spans of the marked threads by paragraph: what the caret is looked up in.</summary>
        public Dictionary<Paragraph, List<(CommentThreadMark Thread, CommentSpan Span)>> ByParagraph { get; init; } = [];

        /// <summary>The root of each comment of the marked threads (a reply names its root).</summary>
        public Dictionary<Comment, Comment> RootOf { get; init; } = [];

        public IReadOnlyList<MarkGroup> Groups { get; private init; } = [];

        // The same state with another selected thread: the groups are made again from the threads (no model read).
        public CommentMarkSet WithSelected(Comment? selected)
        {
            var groups = new Dictionary<(uint, bool), MarkGroup>();
            foreach (var thread in Threads)
            {
                var strong = ReferenceEquals(thread.Root, selected);
                if (!groups.TryGetValue((thread.Color, strong), out var group))
                {
                    group = new MarkGroup(thread.Color, strong, new SolidColorBrush(Color.FromUInt32(thread.Color)), new Dictionary<Paragraph, (StoryRef, List<(int, int)>)>(ReferenceEqualityComparer.Instance));
                    groups[(thread.Color, strong)] = group;
                }

                foreach (var span in thread.Spans)
                {
                    if (!group.Paragraphs.TryGetValue(span.Paragraph, out var entry))
                    {
                        entry = (span.Story, []);
                        group.Paragraphs[span.Paragraph] = entry;
                    }

                    entry.Ranges.Add((span.Start, span.End));
                }
            }

            foreach (var group in groups.Values)
            {
                foreach (var entry in group.Paragraphs.Values)
                {
                    Merge(entry.Ranges);
                }
            }

            return new CommentMarkSet(Model, Moves, Threads, selected) { Groups = [.. groups.Values], ByParagraph = ByParagraph, RootOf = RootOf };
        }

        // Sorted by start, overlapping and touching ranges joined: the layout wants them in order and apart.
        private static void Merge(List<(int Start, int End)> ranges)
        {
            ranges.Sort(static (a, b) => a.Start.CompareTo(b.Start));
            var kept = 0;
            for (var i = 1; i < ranges.Count; i++)
            {
                if (ranges[i].Start <= ranges[kept].End)
                {
                    ranges[kept] = (ranges[kept].Start, Math.Max(ranges[kept].End, ranges[i].End));
                }
                else
                {
                    ranges[++kept] = ranges[i];
                }
            }

            if (ranges.Count > 0)
            {
                ranges.RemoveRange(kept + 1, ranges.Count - kept - 1);
            }
        }
    }
}
