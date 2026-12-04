using System.Diagnostics;
using System.Globalization;
using Avalonia.Input;
using Raffica.Hosting;
using Raffica.Write.Commands;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Panes;
using Raffica.Write.Settings;
using Raffica.Write.Viewing;

namespace Raffica.Write;

/// <summary>
/// The comments run (<c>--measure-comments</c>) and the typing run with the comments pane open (<c>--measure-typing-comments</c>) of <see cref="Measurement"/>: the comment commands of milestone 4.6b through the page view and
/// the window, as the pane, the Review tab or the command search would run them, with the time the typing run judges (the handler, the render pass that shows the result and the page draws of that frame; the frame latency is
/// recorded). Both runs measure the thesis with <see cref="CommentSeed.Count"/> comments that <see cref="CommentSeed.Prepare"/> put into a copy of it before the window opened (see there).
/// <para>
/// Rows <c>comments case=&lt;case&gt; view=page n=… median-ms=… p95-ms=… max-ms=… handler-median-ms=… frame-median-ms=… …</c> (the words of a typing row) for the cases of <see cref="CommentPlaces.Names"/>: a new comment on a
/// word of a plain paragraph in the middle of the body, a reply to a thread there, resolving a thread, deleting a thread that has a reply (all with the comments pane open, its subscribers hear of every change) and the first
/// opening of the pane (the pane of the tab is made again for every sample: its first read of the 300 comments and its first rows, the command, the render pass and the draws that show them). After each case one
/// <c>comments-refresh case=… view=page n=1 ms=…</c> row: the debounced reads that follow the last change (the marks of the anchors, the pane, the ribbon states). Every sample is undone outside the timing (the pane closed
/// and forgotten for the opening) and the layout is complete again before the next one; a sample that changed nothing, or that cannot be taken back, ends the run. The judged metric <c>comments</c> of <c>measure.cs</c> is the
/// worst median of the five rows against a fixed limit (<c>CheckCommand.CommentsBudget</c>); the other rows are recorded and never judged.
/// </para>
/// <para>
/// The typing run is the typing rows at the places of <see cref="TypingCommentPlaces.Names"/> in both views with the pane open and the anchor marks current: typing outside any range, typing inside the range of a thread,
/// and a sequence of Right, Left, Shift+Right and Shift+Left inside a range (a selection change with the marks current, the path that must allocate nothing); its rows count into the judged metric <c>typing</c>.
/// </para>
/// </summary>
internal sealed partial class Measurement
{
    /// <summary>The runs per case of the comments run when the count is the default one.</summary>
    public const int CommentRuns = 12;

    private const string CommentMoveKind = "comments-move";
    private static readonly CommentAuthor s_commentAuthor = new("Measure Author", "MA");

    private readonly bool _commentsRun;
    private readonly bool _typingCommentsRun;
    private readonly Dictionary<string, int> _commentIds = [];
    private int _commentsStage;

    // The place of a case is placed (the selection, then the view follows it) in two frames of their own before the timed command, as the review run does.
    private bool PlaceForComments(PageView view, EditSession session, WordDocument model)
    {
        if (_job?.Place is not { } place || model.Body.Blocks[place.HintBlock] is not Paragraph at || _commentsStage >= 2)
        {
            return false;
        }

        if (_commentsStage == 0)
        {
            var length = ParagraphProjection.Build(at, view.Runner.PageLayout.ProjectionHost(place.Story, at)).Text.Length;
            var from = new TextPosition(place.Story, at, Math.Min(place.Offset, length));
            var to = _job.Case == "add" ? new TextPosition(place.Story, at, Math.Min(place.Offset + CommentSeed.AddedSpan, length)) : from;
            session.SetSelection(new TextRange(from, to));
            view.ScrollToBlock(place.HintBlock);
        }
        else
        {
            view.EnsureCaretVisible();
        }

        _commentsStage++;
        NextTypingFrame();
        return true;
    }

    // One run of a comments case: the operation the pane or a command would give, through the page view (the pane through the window, which owns it).
    private void SendComments(PageView view, string kind)
    {
        var session = view.Tab.EnsureEditor();
        var model = view.Tab.Docx.Model;
        if (PlaceForComments(view, session, model))
        {
            return;
        }

        var target = _commentIds.TryGetValue(kind, out var id) ? model.Comments?.Find(id) : null;
        if (kind != "add" && kind != "open-pane" && target is null)
        {
            FailTyping($"the comment of the case is gone ({_job?.Case})");
            return;
        }

        Func<bool> run = kind switch
        {
            "add" => () => view.PostComment(new CommentPost(CommentPostKind.Add, "A comment that the measurement adds.", null), s_commentAuthor),
            "reply" => () => view.PostComment(new CommentPost(CommentPostKind.Reply, "A reply that the measurement adds.", target), s_commentAuthor),
            "resolve" => () => view.RunCommentRow(new CommentRowAction(CommentRowCommand.Resolve, target!)),
            "delete-thread" => () => view.RunCommentRow(new CommentRowAction(CommentRowCommand.Delete, target!)),
            _ => () => _window.RunCommand(WriteCommandIds.CommentPane),
        };

        var edits = kind != "open-pane";
        var revision = model.Edits.Revision;
        _commentsStage = 0;
        _keyIncomplete = false;
        _renderSeen = false;
        _renderStart = 0;
        _awaiting = true;
        session.Phases = _phases;
        _phases.Reset();
        BeginKeyProbe();
        _keyAt = Stopwatch.GetTimestamp();
        run();
        _handlerEnd = Stopwatch.GetTimestamp();
        EndKeyProbe();
        var changed = edits ? model.Edits.Revision != revision : _window.IsCommentsOpen && _window.CommentsOf(view.Tab) is { };
        if (!changed)
        {
            _awaiting = false;
            FailTyping($"the comment command changed nothing ({_job?.Case})");
            return;
        }

        if (edits)
        {
            // One step of history per command (every operation is one EditSession.Apply); RestoreComments undoes what was counted.
            _structureUndos++;
        }

        NextTypingFrame();
    }

    // After a sample: every change of the run is undone, so the next run starts from the file's state; the opening of the pane closes the pane and forgets it, so the next one makes it again. The marks of the anchors are read
    // again (outside the timing) so that the next sample starts from the state a user's pause would have left.
    private void RestoreComments(PageView view)
    {
        if (_job?.Case == "open-pane")
        {
            _window.ShowRightPane(RightPane.None);
            _window.ForgetRightPanes(view.Tab);
            return;
        }

        // Not RestoreStructure: a resolve or a reopen changes no block, and the session answers an operation with no block change with null (and raises no Changed) although the model changed and the history moved, so the
        // step counts as undone when the history is one step shorter, never by the answer.
        var steps = _structureUndos;
        _structureUndos = 0;
        var history = view.Tab.EnsureEditor().Editor.History;
        for (; steps > 0; steps--)
        {
            var before = history.UndoCount;
            _ = view.ApplyOperation(ed => ed.History.Undo());
            if (history.UndoCount >= before)
            {
                FailTyping($"a measured command could not be undone ({_job?.Case})");
                return;
            }
        }

        if (history.UndoCount != 0)
        {
            FailTyping($"a measured command could not be undone ({_job?.Case})");
            return;
        }

        view.FlushCommentMarks();
    }

    // The pane is open for the command cases and made new for every sample of the opening.
    private void StartCommentsJob(PageView view)
    {
        _commentsStage = 0;
        if (_job?.Case == "open-pane")
        {
            if (_window.IsCommentsOpen)
            {
                _window.ShowRightPane(RightPane.None);
            }

            _window.ForgetRightPanes(view.Tab);
        }
        else if (!_window.IsCommentsOpen)
        {
            _window.RunCommand(WriteCommandIds.CommentPane);
            view.FlushCommentMarks();
        }
    }

    // At the end of a case: the reads that follow the last change (the timer would run them 200 ms after it): the marks of the anchors, the pane, the ribbon states. Recorded, never judged.
    private void WriteCommentsRefresh(PageView view)
    {
        var start = Stopwatch.GetTimestamp();
        view.FlushCommentMarks();
        _window.CommentsOf(view.Tab)?.Refresh.Flush();
        _window.ViewStatesRefresh?.Flush();
        _window.FormatRefresh?.Flush();
        Write(string.Create(CultureInfo.InvariantCulture, $"comments-refresh case={_job!.Case} view=page n=1 ms={Stopwatch.GetElapsedTime(start).TotalMilliseconds:0.00}"));
    }

    private List<Job> PlanComments(PageView view)
    {
        var model = view.Tab.Docx.Model;
        var runs = _typingKeys == TypingKeys ? CommentRuns : _typingKeys;
        var count = model.Comments?.Comments.Count ?? 0;
        if (count < CommentSeed.Count)
        {
            _error.WriteLine($"error: the document holds {count} comments, the comments run needs {CommentSeed.Count} (is the file the prepared copy?)");
            return [];
        }

        var found = CommentTargets.Find(view, model);
        var jobs = new List<Job>();
        foreach (var name in CommentPlaces.Names)
        {
            var place = name switch
            {
                "add" or "open-pane" => found.Plain,
                "reply" => found.Reply,
                "resolve" => found.Resolve,
                _ => found.Delete,
            };
            if (place is null)
            {
                _error.WriteLine($"error: the document has no place for '{name}'");
                continue;
            }

            if (name is "reply" or "resolve" or "delete-thread")
            {
                _commentIds[name] = name == "reply" ? found.ReplyId : name == "resolve" ? found.ResolveId : found.DeleteId;
            }

            jobs.Add(new Job(name, WriteView.Page, null, place with { Name = name }, runs, "comments-" + name));
        }

        return jobs;
    }

    // The typing run: the pane open and the marks read once, then the places.
    private List<Job> PlanTypingComments(PageView view)
    {
        var model = view.Tab.Docx.Model;
        var count = model.Comments?.Comments.Count ?? 0;
        if (count < CommentSeed.Count)
        {
            _error.WriteLine($"error: the document holds {count} comments, the typing run needs {CommentSeed.Count} (is the file the prepared copy?)");
            return [];
        }

        var found = CommentTargets.Find(view, model);
        _window.RunCommand(WriteCommandIds.CommentPane);
        view.FlushCommentMarks();
        var jobs = new List<Job>();
        foreach (var mode in new[] { WriteView.Page, WriteView.Writing })
        {
            foreach (var name in TypingCommentPlaces.Names)
            {
                var place = name == "outside" ? found.Plain : name == "in-range" ? found.InRange : found.Reply;
                if (place is null)
                {
                    _error.WriteLine($"error: the document has no place for '{name}'");
                    continue;
                }

                var inside = name == "caret-move" ? place with { Name = name, Offset = place.Offset + 1 } : place with { Name = name };
                jobs.Add(new Job(name, mode, null, inside, _typingKeys, name == "caret-move" ? CommentMoveKind : null));
            }
        }

        return jobs;
    }

    // A resolve changes no page, only the overlay (its mark goes), so in the comments run the first pass of either layer ends the sample (the pages render first when they change). A caret key changes the overlay only (the caret, the selection and the marks are drawn there), so the overlay pass is the one the sample waits for; the typing keys of the other places render the pages and the overlay
    // pass must not end their sample early.
    private Action<int> OverlayOfCommentMove(PageView view) => handed =>
    {
        if (_job?.Format == CommentMoveKind)
        {
            view.RenderProbe?.Invoke(handed);
        }
    };

    // One key of the caret sequence: Right, Left, Shift+Right, Shift+Left, as the keyboard would raise it on the page view. A key that moved nothing is not a sample.
    private void SendCommentMove(PageView view)
    {
        var session = view.Tab.EnsureEditor();
        var before = session.Selection;
        var step = _keySequence++ % 4;
        var key = step is 0 or 2 ? Key.Right : Key.Left;
        var modifiers = step >= 2 ? KeyModifiers.Shift : KeyModifiers.None;
        _keyIncomplete = false;
        _renderSeen = false;
        _renderStart = 0;
        _awaiting = true;
        session.Phases = _phases;
        _phases.Reset();
        BeginKeyProbe();
        _keyAt = Stopwatch.GetTimestamp();
        view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, PhysicalKey = key == Key.Right ? PhysicalKey.ArrowRight : PhysicalKey.ArrowLeft, KeyModifiers = modifiers, Source = view });
        _handlerEnd = Stopwatch.GetTimestamp();
        EndKeyProbe();
        if (Equals(session.Selection, before))
        {
            _awaiting = false;
            if (++_noChange > 10)
            {
                FailTyping($"a caret key moved nothing ten times in a row ({_job?.Case}, {_job?.View})");
                return;
            }
        }
        else
        {
            _noChange = 0;
        }

        NextTypingFrame();
    }
}

/// <summary>The cases of <c>--measure-comments</c> (<c>CommentCases.Names</c> of the bench starts with the same four and <c>WriteRun.CommentsNames</c> of <c>measure.cs</c> has the same five: change the three together).</summary>
internal static class CommentPlaces
{
    public static readonly string[] Names = ["add", "reply", "resolve", "delete-thread", "open-pane"];
}

/// <summary>The places of <c>--measure-typing-comments</c> (<c>WriteRun.TypingCommentsPlaces</c> of <c>measure.cs</c> has the same list: change the two together).</summary>
internal static class TypingCommentPlaces
{
    public static readonly string[] Names = ["outside", "in-range", "caret-move"];
}

/// <summary>
/// The places of the comments runs, read from the prepared document (see <see cref="CommentSeed"/>): a plain paragraph with no comment near the middle of the body (Plain), the range of the thread nearest to the middle
/// (Reply, InRange), of the nearest thread that is not resolved (Resolve) and of the nearest thread with a reply (Delete).
/// </summary>
internal sealed record CommentTargets(TypingPlace? Plain, TypingPlace? Reply, int ReplyId, TypingPlace? Resolve, int ResolveId, TypingPlace? Delete, int DeleteId, TypingPlace? InRange)
{
    /// <summary>Reads the places from the document the view shows.</summary>
    public static CommentTargets Find(PageView view, WordDocument model)
    {
        var blocks = model.Body.Blocks;
        var half = blocks.Count / 2;
        var layout = view.Runner.PageLayout;
        var plain = Enumerable.Range(0, blocks.Count)
            .Where(i => blocks[i] is Paragraph { SectionBreak: null } p && p.Inlines.Count > 0 && p.Inlines.All(x => x is Run r && r.Content.Count > 0 && r.Content.All(c => c is TextContent)) && ParagraphProjection.Build(p, layout.ProjectionHost(StoryRef.Body, p)).Text.Length >= 40)
            .OrderBy(i => Math.Abs(i - half)).ThenBy(i => i).DefaultIfEmpty(-1).First();
        var comments = CommentAnchors.View(model, (story, paragraph) => layout.ProjectionHost(story, paragraph));
        var threads = comments.Threads;
        var mid = threads.Count / 2;
        var order = Enumerable.Range(0, threads.Count).OrderBy(i => Math.Abs(i - mid)).ThenBy(i => i).ToList();

        (TypingPlace? Place, int Id) At(Func<CommentThread, bool> wanted, string name)
        {
            foreach (var i in order)
            {
                var thread = threads[i];
                if (wanted(thread) && comments.AnchorOf(thread.Root) is { } anchor && anchor.Start.Paragraph is { } paragraph)
                {
                    var block = blocks.ToList().FindIndex(b => ReferenceEquals(b, paragraph));
                    if (block >= 0)
                    {
                        return (new TypingPlace(name, anchor.Start.Story, paragraph, anchor.Start.Offset + 1, block), thread.Root.Id);
                    }
                }
            }

            return (null, 0);
        }

        var reply = At(_ => true, "reply");
        var resolve = At(t => !t.Root.Done, "resolve");
        var delete = At(t => t.Replies.Count > 0, "delete-thread");
        var inRange = At(_ => true, "in-range");
        return new CommentTargets(
            plain < 0 ? null : new TypingPlace("add", StoryRef.Body, (Paragraph)blocks[plain], CommentSeed.AddedOffset, plain),
            reply.Place,
            reply.Id,
            resolve.Place,
            resolve.Id,
            delete.Place,
            delete.Id,
            inRange.Place);
    }
}

/// <summary>
/// The comments of the comments runs (measurement only, never part of a normal run): a copy of the thesis in which <see cref="Count"/> comments, made through the editor's own operations, sit on plain paragraphs of the body
/// spread evenly over it: <see cref="Roots"/> threads (one word-sized range each, by one of three made-up authors, a length and a start that a hash of the number decides), a reply in every fourth thread and every eighth thread
/// resolved. It is made once before the window opens (<see cref="Prepare"/>) so that the window opens it like any file and no product code needs a way to put comments into an open document. The same document in every run:
/// no clock (the date is fixed), no random number (FNV-1a of the number decides every choice). <c>CommentSeed</c> of <c>bench/write-layout</c> is a near copy (the bench cannot reference the app): change both together; a test
/// of each pins the same fingerprint.
/// </summary>
internal static class CommentSeed
{
    /// <summary>The number of comments the run needs.</summary>
    public const int Count = 300;

    /// <summary>The threads: every fourth has one reply, so 240 + 60 = <see cref="Count"/>.</summary>
    public const int Roots = 240;

    /// <summary>The offset and the span of the range the add case puts a comment on, in a plain paragraph (a measured add).</summary>
    public const int AddedOffset = 5;

    /// <summary>The length of the range the add case selects.</summary>
    public const int AddedSpan = 10;

    /// <summary>The name of the prepared copy in the folder of the settings file.</summary>
    public const string FileName = "comments-thesis.docx";

    private static readonly CommentAuthor[] s_authors = [new("Ada Reviewer", "AR"), new("Ben Editor", "BE"), new("Cleo Author", "CA")];

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    // The projection of a paragraph of plain text only: a comment reference takes no room.
    private sealed class PlainHost : IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => false;

        public bool HasText(RunContent content) => content is not CommentReference;
    }

    private static readonly PlainHost s_host = new();

    /// <summary>Writes the prepared copy of <paramref name="source"/> next to the settings file (<paramref name="settingsFile"/>) and returns its path.</summary>
    public static string Prepare(string source, string? settingsFile)
    {
        var target = Path.Combine(AppFiles.ConfigDirectoryFor(settingsFile), FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var docx = DocxFile.Open(source);
        var added = Add(docx.Model, Count);
        if (added < Count)
        {
            throw new InvalidOperationException($"the document has room for {added} comments, the comments run needs {Count}");
        }

        Task.Run(() => docx.SaveAsync(target, CancellationToken.None)).GetAwaiter().GetResult();
        return target;
    }

    /// <summary>
    /// Puts up to <paramref name="count"/> comments into <paramref name="model"/> (in memory) and returns how many it made. A candidate is a body paragraph that is no section break and holds nothing but runs of plain text
    /// of at least 40 characters (no field, link, picture or note, so no range cuts a structure in two); the threads are on every n-th candidate, n as large as the count allows. The count of threads is two thirds of
    /// the count rounded as the constants say for the default of <see cref="Count"/>.
    /// </summary>
    public static int Add(WordDocument model, int count)
    {
        ArgumentNullException.ThrowIfNull(model);
        var blocks = model.Body.Blocks;
        var candidates = Enumerable.Range(0, blocks.Count)
            .Where(i => blocks[i] is Paragraph { SectionBreak: null } p && p.Inlines.Count > 0 && p.Inlines.All(x => x is Run r && r.Content.Count > 0 && r.Content.All(c => c is TextContent)) && LengthOf(p) >= 40)
            .ToList();
        var roots = Math.Min(count * Roots / Count, candidates.Count);
        var editor = new TextEditor(model, (_, _) => s_host, new FixedTime());
        var ids = new List<int>();
        for (var i = 0; i < roots; i++)
        {
            var block = candidates[(int)((long)i * candidates.Count / roots)];
            var paragraph = (Paragraph)blocks[block];
            var hash = Fnv(i);
            var length = LengthOf(paragraph);
            var start = (int)(hash % 10);
            var end = Math.Min(length, start + 5 + (int)(hash / 10 % 20));
            var range = new TextRange(new TextPosition(StoryRef.Body, paragraph, start), new TextPosition(StoryRef.Body, paragraph, end));
            if (editor.AddComment(range, "Comment " + i.ToString(CultureInfo.InvariantCulture) + " of the measurement.", s_authors[i % s_authors.Length]) is null)
            {
                throw new InvalidOperationException($"a comment of the seed was refused ({editor.LastCommentRefusal})");
            }

            ids.Add(model.Comments!.Comments[^1].Id);
        }

        var made = roots;
        for (var i = 3; i < roots && made < count; i += 4)
        {
            if (editor.ReplyToComment(ids[i], "Reply " + i.ToString(CultureInfo.InvariantCulture) + " of the measurement.", s_authors[(i + 1) % s_authors.Length]) is null)
            {
                throw new InvalidOperationException($"a reply of the seed was refused ({editor.LastCommentRefusal})");
            }

            made++;
        }

        for (var i = 7; i < roots; i += 8)
        {
            if (editor.SetCommentResolved(ids[i], true) is null)
            {
                throw new InvalidOperationException($"a resolve of the seed was refused ({editor.LastCommentRefusal})");
            }
        }

        return made;
    }

    private static int LengthOf(Paragraph paragraph) => paragraph.Inlines.OfType<Run>().Sum(r => r.Content.OfType<TextContent>().Sum(t => t.Text.Length));

    // FNV-1a of a number: the same on every machine and run (string.GetHashCode is not).
    private static uint Fnv(int value)
    {
        var hash = 2166136261u;
        for (var shift = 0; shift < 32; shift += 8)
        {
            hash = (hash ^ (byte)(value >> shift)) * 16777619u;
        }

        return hash;
    }
}
