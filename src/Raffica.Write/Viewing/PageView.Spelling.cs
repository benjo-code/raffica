using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Raffica.Write.Commands;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Proofing;
using Raffica.Write.Spelling;
using DocumentLayout = Raffica.Write.Layout.DocumentLayout;
using TextBox = Raffica.Write.Layout.TextBox;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.Write.Viewing;

/// <summary>
/// The spelling side of the page view: what the check needs to know of the view (<see cref="VisibleBlocks"/>), the marks, the menu and the actions of the commands.
/// </summary>
/// <remarks>
/// The marks are drawn by the editing overlay over the pages in view (<see cref="DrawSpelling"/>), never into a <c>LaidOutPage</c>, so print and export see none. A frame and a pointer move read no model: the boxes of
/// a page are worked out from the layout and the runner's marks the first time the page is drawn and kept for the layout's revision, the checker's generation, the runner's change count and the edit moves
/// (<see cref="SpellBoxPasses"/> counts them, <see cref="SpellMarkLookups"/> the asks of the runner). The runner raises its change event when a result is applied and when the caret leaves the word it was typing, and the
/// overlay is drawn again then; the view never reads a model per key. The menu opens on the platform's context request (right click, Shift+F10, the menu key) on a marked word only; anything else is left to the platform.
/// </remarks>
internal sealed partial class PageView
{
    private SpellRunner? _spell;
    private SpellBoxes? _spellBoxes;
    private SpellMenu? _spellMenu;
    private Pen? _spellPen;
    private Avalonia.Styling.ThemeVariant? _spellPenTheme;
    private readonly Dictionary<(double X, double Baseline, double Width), StreamGeometry> _spellWaves = [];
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Paragraph, SpellRanges> _spellRanges = [];
    private SpellTarget? _spellMenuTarget;
    private const int MaxCachedWaves = 5000;

    /// <summary>The spell check of the document, or null while there is none (the setting is off or no runner was made yet).</summary>
    internal SpellRunner? Spelling => _spell;

    /// <summary>The menu that is open now, or null (tests).</summary>
    internal SpellMenu? OpenSpellMenuNow => _spellMenu;

    /// <summary>How many times the boxes of a page were worked out for the marks (tests; a draw that finds them kept adds none).</summary>
    internal int SpellBoxPasses { get; private set; }

    /// <summary>Whether the boxes of the page are worked out and kept now (tests: which pages a draw touched, whatever number of draws it took to get there).</summary>
    internal bool SpellBoxesKnownFor(int page) => _spellBoxes?.Pages.ContainsKey(page) == true;

    /// <summary>How many times the runner was asked for the marks of a paragraph while the boxes were worked out (tests; a frame and a pointer move add none).</summary>
    internal int SpellMarkLookups { get; private set; }

    /// <summary>Draws the overlay again (tests).</summary>
    internal void InvalidateOverlayForTest() => _overlay.InvalidateVisual();

    /// <summary>How many wave geometries were made in all (tests; a draw of boxes it has drawn before makes none).</summary>
    internal int SpellWavesBuilt { get; private set; }

    /// <summary>How many menus were opened in all (tests; one request opens one, whatever the number of routes it came by).</summary>
    internal int SpellMenusOpened { get; private set; }

    /// <summary>How many wavy lines the last draw made (tests).</summary>
    internal int SpellLinesDrawn { get; private set; }

    /// <summary>
    /// The first and the last top-level body block the view shows, or null while the view has built nothing; the spell check starts there. It reads the scroll state as it is and changes nothing.
    /// </summary>
    internal (int First, int Last)? VisibleBlocks()
    {
        if (_released || _scroller is not { Count: > 0 } scroller || _scrollerMode != _mode)
        {
            return null;
        }

        var first = scroller.AnchorAt(_offsetY).Block;
        var last = scroller.AnchorAt(_offsetY + _viewport.Height).Block;
        return (Math.Min(first, last), Math.Max(first, last));
    }

    /// <summary>Follows <paramref name="runner"/> (null: no marks): its changes draw the overlay again. The window calls it when it makes or ends a runner.</summary>
    internal void AttachSpelling(SpellRunner? runner)
    {
        if (ReferenceEquals(_spell, runner))
        {
            return;
        }

        CloseSpellMenu();
        if (_spell is not null)
        {
            _spell.Changed -= OnSpellChanged;
        }

        _spell = runner;
        _spellBoxes = null;
        if (runner is not null)
        {
            runner.Changed += OnSpellChanged;
        }

        _overlay.InvalidateVisual();
    }

    private void ReleaseSpelling()
    {
        CloseSpellMenu();
        if (_spell is { } runner)
        {
            runner.Changed -= OnSpellChanged;
            _spell = null;
        }

        _spellBoxes = null;
    }

    // The runner applied a result or the caret left the word that was being typed: the boxes are stale (they key on the change count) and the overlay is drawn again. Invalidating coalesces by itself.
    private void OnSpellChanged(StoryRef story)
    {
        if (!_released)
        {
            _overlay.InvalidateVisual();
        }
    }

    // The overlay: only what the layout and the runner's marks already hold. No model, no visual: the runner is asked through MarksForDraw, which reads no paragraph (a counter proves it).
    private void DrawSpelling(DrawingContext context)
    {
        SpellLinesDrawn = 0;
        if (_spell is not { } runner || _released || _scroller is not { Count: > 0 } scroller || _builtLayout is not { } layout)
        {
            return;
        }

        runner.InRenderPass = true;
        try
        {
            DrawSpellingMarks(context, runner, scroller, layout);
        }
        finally
        {
            runner.InRenderPass = false;
        }
    }

    private void DrawSpellingMarks(DrawingContext context, SpellRunner runner, PageScroller scroller, DocumentLayout layout)
    {
        var generation = runner.Generation;
        var changes = runner.ChangeCount;
        var moves = _tab.Docx.Model.Edits.Moves;
        if (_spellBoxes is not { } kept || !kept.Holds(layout, _builtRevision, generation, changes, moves))
        {
            kept = new SpellBoxes(layout, _builtRevision, generation, changes, moves);
            _spellBoxes = kept;
        }

        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var (first, last) = scroller.Visible(_offsetY, _viewport.Height);
        var left = LeftShift(scroller);
        var theme = ActualThemeVariant;
        if (_spellPen is null || _spellPenTheme != theme)
        {
            var brush = SpellSquiggle.BrushFor(this);
            _spellPen = new Pen(brush, SpellSquiggle.Thickness, lineJoin: PenLineJoin.Round, lineCap: PenLineCap.Round);
            _spellPenTheme = theme;
        }

        if (_spellWaves.Count > MaxCachedWaves)
        {
            _spellWaves.Clear();
        }

        for (var index = first; index <= last && index < scroller.Count; index++)
        {
            if (!kept.Pages.TryGetValue(index, out var boxes))
            {
                boxes = SpellBoxesOfPage(layout, runner, index);
                kept.Pages[index] = boxes;
            }

            if (boxes.Count == 0)
            {
                continue;
            }

            var page = Snap(scroller.RectOf(index).Translate(new Vector(left, -_offsetY)), scaling);
            using (context.PushClip(page))
            using (context.PushTransform(Matrix.CreateTranslation(page.X, page.Y)))
            {
                foreach (var box in boxes)
                {
                    // The wave is made once per place and size (page-local, at this zoom) and moved under the page's translation.
                    var key = (box.X * scroller.Scale, ((box.Y + box.Height) * scroller.Scale) - 1, box.Width * scroller.Scale);
                    if (!_spellWaves.TryGetValue(key, out var wave))
                    {
                        wave = SpellSquiggle.Wave(key.Item1, key.Item2, key.Item3);
                        _spellWaves[key] = wave;
                        SpellWavesBuilt++;
                    }

                    context.DrawGeometry(null, _spellPen, wave);
                    SpellLinesDrawn++;
                }
            }
        }
    }

    private List<TextBox> SpellBoxesOfPage(DocumentLayout layout, SpellRunner runner, int index)
    {
        SpellBoxPasses++;
        var boxes = new List<TextBox>();
        layout.AddRangeBoxes(
            index,
            (story, paragraph) =>
            {
                // The ranges of a paragraph are made again only when its marks are another list (an edited paragraph, a new result); the others come from the table.
                var marks = runner.MarksForDraw(story, paragraph);
                if (_spellRanges.TryGetValue(paragraph, out var known) && ReferenceEquals(known.Marks, marks))
                {
                    return known.Ranges;
                }

                SpellMarkLookups++;
                IReadOnlyList<(int Start, int End)>? list = marks.Count == 0 ? null : [.. marks.OrderBy(m => m.Start).Select(m => (m.Start, m.End))];
                _spellRanges.AddOrUpdate(paragraph, new SpellRanges(marks, list));
                return list;
            },
            boxes,
            MaxMarkBoxes);
        return boxes;
    }

    private sealed record SpellRanges(IReadOnlyList<SpellMark> Marks, IReadOnlyList<(int Start, int End)>? Ranges);

    // ---- the word under a position ----

    // The marked word that holds a position, with its text from the projection the marks were found on (the layout of the view's mode). Null when there is none or the text no longer fits the mark.
    private SpellTarget? SpellTargetAt(DocumentLayout layout, TextPosition position)
    {
        if (_spell is not { } runner || runner.MarkAt(position) is not { } mark)
        {
            return null;
        }

        try
        {
            var text = ProjectionOf(layout, position).Text;
            return mark.End <= text.Length && mark.Start < mark.End ? new SpellTarget(position.Story, position.Paragraph, mark.Start, mark.End, mark.Dictionary, text[mark.Start..mark.End], mark.Lookup) : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>The marked word at the caret (or the word the selection starts in), or null when there is none; for the commands. Reads one paragraph.</summary>
    internal SpellTarget? SpellTargetAtCaret(bool whileBlocked = false)
    {
        if (_released || _spell is null || _tab.Editor is not { } session || (!whileBlocked && session.BlockedReason is not null) || session.Selection is not { } selection || ActiveLayout() is not { } layout)
        {
            return null;
        }

        return SpellTargetAt(layout, selection.IsEmpty ? selection.End : selection.Start);
    }

    // ---- the menu ----

    private void OnSpellContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (e.Handled || _released || _spell is null || !CanPlaceCaret || _tab.Editor is not { } session || ActiveLayout() is not { } layout)
        {
            return;
        }

        // A request from the keyboard (no point) while the menu is open is the same request as the key that opened it: a platform that raises both opens one menu.
        if (!e.TryGetPosition(this, out _) && _spellMenu is { Flyout.IsOpen: true })
        {
            e.Handled = true;
            return;
        }

        TextPosition position;
        Point? at = null;
        if (e.TryGetPosition(this, out var point))
        {
            if (!TryMapPoint(point, out var page, out var x, out var y) || layout.HitTest(page, x, y) is not { } hit)
            {
                return;
            }

            position = hit.Position;
            at = point;
        }
        else if (session.Caret is { } caret)
        {
            position = caret;
        }
        else
        {
            return;
        }

        if (SpellTargetAt(layout, position) is not { } target)
        {
            return;
        }

        e.Handled = true;
        OpenSpellMenu(target, at);
    }

    /// <summary>
    /// Selects <paramref name="target"/> and opens the menu of the word at <paramref name="at"/> (a point of this view), or at the end of the word when null (the keyboard); null when the menu cannot open (a save, an editing
    /// failure, a prefix). The suggestions come in when they are found (see <see cref="SpellMenu"/>).
    /// </summary>
    internal SpellMenu? OpenSpellMenu(SpellTarget target, Point? at = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (_released || _spell is not { } runner || SessionForCommand() is not { } session || ActiveLayout() is not { } layout)
        {
            return null;
        }

        if (session.BlockedReason is { } blocked)
        {
            // A save is running: the menu would offer replacements that cannot be made, so it says why it does not open (the hint of a refused key).
            InputRefused?.Invoke(blocked);
            return null;
        }

        // The same word again while its menu is open (a second route of one request): the menu that is open stays.
        if (_spellMenu is { Flyout.IsOpen: true } open && _spellMenuTarget is { } openTarget && ReferenceEquals(openTarget.Paragraph, target.Paragraph) && openTarget.Start == target.Start && openTarget.End == target.End)
        {
            return open;
        }

        CloseSpellMenu();
        Place(session, target.Range, CaretAffinity.Downstream);
        var checker = runner.Checker;
        var word = target.Lookup;
        var dictionary = target.Dictionary;
        var menu = new SpellMenu(
            token => checker.Suggest(word, dictionary, SpellMenu.MaxSuggestions, token),
            text => ReplaceSpelledWord(target, text),
            () => IgnoreAllWord(target),
            () => AddWordToDictionary(target),
            _dispatcher);
        _spellMenu = menu;
        _spellMenuTarget = target;
        SpellMenusOpened++;
        menu.Flyout.Closed += (_, _) =>
        {
            if (ReferenceEquals(_spellMenu, menu))
            {
                _spellMenu = null;
            }

            if (!_released && !IsFocused)
            {
                Focus();
            }
        };
        menu.Show(this, at ?? AnchorBelow(layout, target.EndPosition));
        return menu;
    }

    private void CloseSpellMenu()
    {
        if (_spellMenu is { } menu)
        {
            _spellMenu = null;
            menu.Close();
        }
    }

    // The place under a position, in the coordinates of this view: where a menu that was asked for with the keyboard opens.
    private Point AnchorBelow(DocumentLayout layout, TextPosition position)
    {
        if (_scroller is { Count: > 0 } scroller && CaretBoxOf(layout, position, CaretAffinity.Downstream) is { } box)
        {
            var page = scroller.RectOf(box.Page).Translate(new Vector(LeftShift(scroller), -_offsetY));
            return new Point(page.X + (box.X * scroller.Scale), page.Y + ((box.Top + box.Height) * scroller.Scale));
        }

        return new Point(Bounds.Width / 2, Bounds.Height / 2);
    }

    // ---- what the menu and the commands do ----

    /// <summary>
    /// Puts <paramref name="replacement"/> in place of the marked word, in one history step. The word is checked first: when the text at its place is no longer the word (an edit, an undo, a paragraph that has gone)
    /// nothing is replaced and a note says so; the word was found on older text and a replacement of it would hit something else.
    /// </summary>
    internal bool ReplaceSpelledWord(SpellTarget target, string replacement)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(replacement);
        if (_released || SessionForCommand() is not { } session || ActiveLayout() is not { } layout)
        {
            return false;
        }

        if (session.BlockedReason is { } blocked)
        {
            // A save runs: the choice cannot be made now, and says so instead of doing nothing.
            InputRefused?.Invoke(blocked);
            return false;
        }

        if (!SameWordAt(layout, target))
        {
            StructureNote?.Invoke(WriteStrings.NoteSpellStale);
            return false;
        }

        var stale = false;
        var result = ApplyGuarded(
            session,
            editor =>
            {
                try
                {
                    return editor.InsertText(target.Range, replacement);
                }
                catch (StalePositionException)
                {
                    stale = true;
                    return null;
                }
            });
        if (stale)
        {
            StructureNote?.Invoke(WriteStrings.NoteSpellStale);
            return false;
        }

        if (result is not { Changes.Count: > 0 })
        {
            if (session.BlockedReason is null)
            {
                StructureNote?.Invoke(WriteStrings.NoteSpellReplaceFailed);
            }

            return false;
        }

        return true;
    }

    private static bool SameWordAt(DocumentLayout layout, SpellTarget target)
    {
        try
        {
            var text = ProjectionOf(layout, target.StartPosition).Text;
            return target.End <= text.Length && text.AsSpan(target.Start, target.End - target.Start).SequenceEqual(target.Word);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private void IgnoreAllWord(SpellTarget target)
    {
        if (_spell is not { } runner)
        {
            return;
        }

        runner.Checker.IgnoreAll(target.Lookup);
    }

    private void AddWordToDictionary(SpellTarget target)
    {
        if (_spell is not { } runner)
        {
            return;
        }

        var saved = runner.Checker.AddToUserDictionary(target.Lookup);
        if (!saved && runner.Checker.TryTakeUserDictionaryNote())
        {
            StructureNote?.Invoke(WriteStrings.NoteSpellNotSaved);
        }
    }

    /// <summary>Stops marking the word at the caret until Write is closed; false (with a note) when the caret is in no marked word.</summary>
    internal bool IgnoreAllAtCaret()
    {
        if (SpellTargetAtCaret() is not { } target)
        {
            StructureNote?.Invoke(WriteStrings.ReasonSpellNoMark);
            return false;
        }

        IgnoreAllWord(target);
        return true;
    }

    /// <summary>Adds the word at the caret to the user dictionary; false (with a note) when the caret is in no marked word.</summary>
    internal bool AddToDictionaryAtCaret()
    {
        if (SpellTargetAtCaret() is not { } target)
        {
            StructureNote?.Invoke(WriteStrings.ReasonSpellNoMark);
            return false;
        }

        AddWordToDictionary(target);
        return true;
    }

    /// <summary>Opens the menu of the word at the caret; false (with a note) when the caret is in no marked word.</summary>
    internal bool OpenSpellMenuAtCaret()
    {
        if (SpellTargetAtCaret() is not { } target)
        {
            StructureNote?.Invoke(WriteStrings.ReasonSpellNoMark);
            return false;
        }

        return OpenSpellMenu(target) is not null;
    }

    /// <summary>Selects the next marked word after the caret, going on from the start after the last (with a note); a note says so when there is none. False when the check is not running.</summary>
    internal bool GoToNextMisspelling()
    {
        if (_released || _spell is not { } runner || SessionForCommand() is not { } session || session.BlockedReason is not null)
        {
            return false;
        }

        var caret = session.Selection is { } selection && selection.End.Story == StoryRef.Body ? selection.End : (TextPosition?)null;
        if (runner.FindNext(caret?.Paragraph, caret?.Offset ?? 0) is not { } found)
        {
            StructureNote?.Invoke(runner.IsComplete ? WriteStrings.NoteSpellNoMarks : WriteStrings.NoteSpellChecking);
            return true;
        }

        Place(session, new TextRange(new TextPosition(StoryRef.Body, found.Paragraph, found.Mark.Start), new TextPosition(StoryRef.Body, found.Paragraph, found.Mark.End)), CaretAffinity.Downstream);
        if (found.Wrapped)
        {
            StructureNote?.Invoke(WriteStrings.NoteSpellWrapped);
        }

        return true;
    }

    /// <summary>
    /// Sets the language of the selection, or of the word at the caret, to <paramref name="payload"/> (a tag of <see cref="SpellLanguageChoices"/>); one history step. False for a payload that is no such tag (nothing changes);
    /// true when the command was taken, also when the caret touches no word and nothing changed.
    /// </summary>
    internal bool SetSpellLanguage(object? payload)
    {
        if (_released || payload is not string tag || !SpellLanguageChoices.IsValid(tag))
        {
            return false;
        }

        if (SessionForCommand() is not { } session)
        {
            return true;
        }

        ApplyGuarded(session, editor => session.Selection is { } selection ? editor.SetLanguage(selection, tag) : null);
        return true;
    }
}
