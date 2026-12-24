using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Layout;

/// <summary>The kinds of revision step of the oracle gate.</summary>
internal enum RevisionStepKind
{
    AcceptOne,
    RejectOne,
    AcceptAll,
    RejectAll,
    AcceptByAuthor,
    RejectByAuthor,
    Undo,
    Redo,
}

/// <summary>
/// The revision steps of the oracle gate (milestone 4.6a): accept and reject one revision, all of them and those of one author, each made by the real <see cref="TextEditor"/>, then undo and redo. A result is brought into
/// the layout as the session does it (section properties start the layout over with <see cref="DocumentLayout.Resection"/>, a replace that is cheaper started over is <see cref="DocumentLayout.Restyle"/>, anything else
/// is <see cref="DocumentLayout.ApplyEdit"/> change by change), into a layout without markup and one with markup, and each is compared with a full layout, exactly. The paragraph texts of every story (body, shown notes, headers and footers) are compared with the
/// independent <see cref="ReferenceRevisions"/>: resolving a revision never changes what the document reads like once that same kind of change is accepted (or rejected) everywhere, so the view of the action must be
/// equal before and after; an undo and a redo must give back the views of the state they lead to. A step the editor refuses (null) is counted as a refusal, except an undo and a redo with something on the stack, which must always change something.
/// </summary>
internal sealed class RevisionSteps
{
    /// <summary>The number of kinds.</summary>
    public static readonly int Kinds = Enum.GetValues<RevisionStepKind>().Length;

    private static readonly LayoutOptions s_plain = new();
    private static readonly LayoutOptions s_markup = new(Markup: true);

    private readonly WordDocument _model;
    private readonly DocumentLayout _plain;
    private readonly DocumentLayout _markup;
    private readonly Stack<Views> _undo = new();
    private readonly Stack<Views> _redo = new();
    private Views _current;

    public RevisionSteps(WordDocument model, DocumentLayout plain, DocumentLayout markup)
    {
        _model = model;
        _plain = plain;
        _markup = markup;
        Editor = new TextEditor(model, (s, p) => plain.ProjectionHost(s, p));
        _current = ViewsOf(model);
    }

    public TextEditor Editor { get; }

    /// <summary>For each kind, how many of its steps changed something and were compared.</summary>
    public int[] RanPerKind { get; } = new int[Kinds];

    /// <summary>For each kind, how many attempts the editor refused (null).</summary>
    public int[] RefusedPerKind { get; } = new int[Kinds];

    /// <summary>How many steps were compared.</summary>
    public int Compared { get; private set; }

    /// <summary>How many resolved revisions the steps reported, and how many they left.</summary>
    public int Resolved { get; private set; }

    public int Left { get; private set; }

    /// <summary>How many steps started the layout over (a replace cheaper that way, or section properties).</summary>
    public int Restarts { get; private set; }

    private readonly record struct Views(IReadOnlyList<string> Accept, IReadOnlyList<string> Reject);

    private static Views ViewsOf(WordDocument model) => new(ReferenceRevisions.ResolvedStories(model, RevisionAction.Accept), ReferenceRevisions.ResolvedStories(model, RevisionAction.Reject));

    public static DocumentLayout Laid(WordDocument model, LayoutOptions options)
    {
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, options);
        layout.LayOutRestAsync(null, CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(layout.IsComplete);
        return layout;
    }

    /// <summary>
    /// One of every kind in a fixed order, each followed by its undo, its redo and a second undo (so the next kind starts from the opened document), then <paramref name="steps"/> random steps from <paramref name="random"/>.
    /// Returns how many steps were compared.
    /// </summary>
    public async Task<int> RunAsync(Random random, int steps, string label)
    {
        var before = Compared;
        for (var kind = 0; kind < (int)RevisionStepKind.Undo; kind++)
        {
            var order = (RevisionStepKind)kind;
            if (await RunKindAsync(order, random, $"{label} forced {order}"))
            {
                await RunKindAsync(RevisionStepKind.Undo, random, $"{label} forced {order} undo");
                await RunKindAsync(RevisionStepKind.Redo, random, $"{label} forced {order} redo");
                await RunKindAsync(RevisionStepKind.Undo, random, $"{label} forced {order} undo again");
            }
        }

        for (var i = 0; i < steps; i++)
        {
            var kind = (RevisionStepKind)random.Next(Kinds);
            await RunKindAsync(kind, random, $"{label} step {i} {kind}");
        }

        return Compared - before;
    }

    /// <summary>Runs one step of a kind. Returns true when it changed something and was compared.</summary>
    public async Task<bool> RunKindAsync(RevisionStepKind kind, Random random, string label)
    {
        switch (kind)
        {
            case RevisionStepKind.Undo:
                if (!Editor.History.CanUndo)
                {
                    return false;
                }

                var undone = Editor.History.Undo();
                _redo.Push(_current);
                var wasBefore = _undo.Pop();
                return await CheckAsync(kind, undone, label, required: true, wasBefore, null);
            case RevisionStepKind.Redo:
                if (!Editor.History.CanRedo)
                {
                    return false;
                }

                var redone = Editor.History.Redo();
                _undo.Push(_current);
                var comes = _redo.Pop();
                return await CheckAsync(kind, redone, label, required: true, comes, null);
        }

        var action = kind is RevisionStepKind.AcceptOne or RevisionStepKind.AcceptAll or RevisionStepKind.AcceptByAuthor ? RevisionAction.Accept : RevisionAction.Reject;
        var scan = RevisionScanner.Scan(_model);
        if (scan.Count == 0)
        {
            RefusedPerKind[(int)kind]++;
            return false;
        }

        // One revision: the first the editor resolves, from a random place in the list (some are refused, a move half with no partner for one).
        var selectors = new List<RevisionSelector>();
        Func<string, bool>? by = null;
        switch (kind)
        {
            case RevisionStepKind.AcceptOne:
            case RevisionStepKind.RejectOne:
                var start = random.Next(scan.Count);
                for (var i = 0; i < scan.Count; i++)
                {
                    selectors.Add(new RevisionSelector.One(scan.Items[(start + i) % scan.Count]));
                }

                break;
            case RevisionStepKind.AcceptAll:
            case RevisionStepKind.RejectAll:
                selectors.Add(new RevisionSelector.All());
                by = _ => true;
                break;
            default:
                var author = scan.Authors[random.Next(scan.Authors.Count)];
                selectors.Add(new RevisionSelector.ByAuthor(author));
                by = a => string.Equals(a, author, StringComparison.Ordinal);
                break;
        }

        var before = _current;
        EditResult? result = null;
        foreach (var selector in selectors)
        {
            result = Editor.ResolveRevisions(action, selector);
            if (result is not null)
            {
                break;
            }

            RefusedPerKind[(int)kind]++;
        }

        if (result is null)
        {
            return false;
        }
        var outcome = Editor.LastRevisionOutcome;
        Resolved += outcome.Changed;
        Left += outcome.Left;
        _undo.Push(before);
        _redo.Clear();
        var compared = await CheckAsync(kind, result, label, required: false, null, (action, by, outcome.Left));
        return compared;
    }

    // Brings a result into the layouts the way the session does, compares them with a full layout, and the texts with the reference.
    private async Task<bool> CheckAsync(RevisionStepKind kind, EditResult? result, string label, bool required, Views? expected, (RevisionAction Action, Func<string, bool>? By, int Left)? step)
    {
        if (result is null || (result.Changes.Count == 0 && result.Sections is null && result.Style is null))
        {
            Assert.False(required, label + ": the step returned no change");
            RefusedPerKind[(int)kind]++;
            return false;
        }

        Bring(_plain, result);
        Bring(_markup, result);
        await _plain.LayOutRestAsync(null, CancellationToken.None);
        await _markup.LayOutRestAsync(null, CancellationToken.None);
        LayoutOracle.AssertEqualToFull(_plain, _model, s_plain, label + " (markup off)");
        LayoutOracle.AssertEqualToFull(_markup, _model, s_markup, label + " (markup on)");

        var views = ViewsOf(_model);
        if (expected is { } want)
        {
            // An undo or a redo: the views of the state it leads to, kept when that state was left.
            Assert.True(want.Accept.SequenceEqual(views.Accept, StringComparer.Ordinal), $"{label}: the accepted view is not the one of the state it returned to{Difference(want.Accept, views.Accept)}");
            Assert.True(want.Reject.SequenceEqual(views.Reject, StringComparer.Ordinal), $"{label}: the rejected view is not the one of the state it returned to{Difference(want.Reject, views.Reject)}");
        }
        else
        {
            var (action, by, left) = step!.Value;
            var was = action == RevisionAction.Accept ? _current.Accept : _current.Reject;
            var now = action == RevisionAction.Accept ? views.Accept : views.Reject;
            Assert.True(was.SequenceEqual(now, StringComparer.Ordinal), $"{label}: resolving changed what the document reads like when it is {action.ToString().ToLowerInvariant()}ed everywhere{Difference(was, now)}");
            if (by is not null)
            {
                var remaining = ReferenceRevisions.Remaining(_model, by);
                Assert.True(remaining <= left, $"{label}: {remaining} revisions of the scope are still in the body, the editor counted only {left} as left");
            }
        }

        _current = views;
        Compared++;
        RanPerKind[(int)kind]++;
        return true;
    }

    private void Bring(DocumentLayout layout, EditResult result)
    {
        if (result.Sections is not null)
        {
            layout.Resection(2);
            Restarts++;
        }
        else if (result.Style is not null || (result.Batch && StartedOver(result.Changes)))
        {
            layout.Restyle(2);
            Restarts++;
        }
        else
        {
            foreach (var change in result.ChangesInApplyOrder())
            {
                layout.ApplyEdit(change, 2);
            }
        }
    }

    // The rule of the session: a replace of many blocks, or of more than one that could start the layout over, is started over.
    private static bool StartedOver(IReadOnlyList<BlockChange> changes) =>
        changes.Count > 200 || changes.Count(c => c.Story.Kind != StoryKind.Body || (c.OldBlocks.Count > 0 && c.OldBlocks[0] is Paragraph { SectionBreak: not null })) > 1;

    private static string Difference(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            var x = i < a.Count ? a[i] : "<none>";
            var y = i < b.Count ? b[i] : "<none>";
            if (!string.Equals(x, y, StringComparison.Ordinal))
            {
                return $" (paragraph {i} of {a.Count} against {b.Count}: '{Shorten(x)}' against '{Shorten(y)}')";
            }
        }

        return string.Empty;
    }

    private static string Shorten(string text) => (text.Length > 60 ? text[..60] + "..." : text).Replace("\t", "\\t", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
}
