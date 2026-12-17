using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;

namespace Raffica.Write.Panes;

/// <summary>
/// The life of a pane of the right slot, which is the same for every one of them: made when first opened and kept until its tab closes; while hidden it follows nothing and reads nothing (a waiting refresh is
/// dropped); while shown it follows the tab through <see cref="Follow"/> and asks for one debounced refresh (<see cref="RequestRefresh"/>, never a read per key); it reads and draws on the UI thread only, where the
/// model is edited (<see cref="ShowNow"/>); and it lets go of everything when the tab goes (<see cref="Dispose"/>). A pane keeps its own content, rows and commands; the derived class says what it follows and what it
/// shows. A pane is made by the window on first use, and its constructor ends in <see cref="Start"/> (follow once, show once).
/// </summary>
internal abstract class RightSlotPane : UserControl, IRightSlotPane
{
    private readonly FormatDisplayRefresh _refresh;
    private readonly bool _followsNewEditors;
    private bool _started;
    private bool _active = true;
    private bool _disposed;

    /// <summary>Makes the base of a pane of <paramref name="tab"/>; nothing is read and nothing is hooked on the tab before <see cref="Start"/>, so a derived constructor that fails before it leaves nothing behind.</summary>
    /// <param name="tab">The tab the pane belongs to; once started, the pane is disposed when the tab is.</param>
    /// <param name="refreshDelay">How long the edits must pause before the pane reads again.</param>
    /// <param name="followsNewEditors">Whether the pane follows the editing session of the tab once it is made (<see cref="WriteTab.EditorCreated"/>); a pane that follows the tab's edits another way says no.</param>
    protected RightSlotPane(WriteTab tab, TimeSpan refreshDelay, bool followsNewEditors)
    {
        ArgumentNullException.ThrowIfNull(tab);
        Tab = tab;
        _refresh = new FormatDisplayRefresh(RefreshNow, refreshDelay);
        _followsNewEditors = followsNewEditors;
    }

    /// <summary>The refresh that waits for the pause (tests run it now with <see cref="FormatDisplayRefresh.Flush"/>).</summary>
    internal FormatDisplayRefresh Refresh => _refresh;

    /// <summary>How many times the pane showed a state (the first fill and every refresh that ran while it was live).</summary>
    internal int RefreshCount { get; private set; }

    internal bool IsDisposed => _disposed;

    /// <summary>The tab the pane belongs to.</summary>
    protected WriteTab Tab { get; }

    /// <summary>Whether the pane is on screen and not disposed (a pane that is not live reads nothing).</summary>
    protected bool IsLive => !_disposed && _active;

    /// <inheritdoc />
    public virtual int? Count => null;

    /// <inheritdoc />
    public virtual Control? Footer => null;

    /// <inheritdoc />
    public event Action? SheetChanged;

    /// <summary>A control of the pane by its name (<c>PART_List</c> and so on), in the pane or in its footer; null when there is none.</summary>
    internal Control? ControlOf(string name) =>
        this.GetVisualDescendants().Concat(FooterPart?.GetSelfAndVisualDescendants() ?? []).Concat(FooterPart?.GetLogicalDescendants().OfType<Visual>() ?? []).OfType<Control>().FirstOrDefault(c => c.Name == name);

    /// <summary>What the pane made for its footer, also while <see cref="Footer"/> does not offer it.</summary>
    protected virtual Control? FooterPart => Footer;

    /// <summary>Puts the keyboard focus on the first control of the pane that can take it.</summary>
    public void FocusContent()
    {
        var target = this.GetVisualDescendants().OfType<InputElement>().FirstOrDefault(e => e.Focusable && e.IsTabStop && e.IsEffectivelyVisible && e.IsEffectivelyEnabled);
        target?.Focus(NavigationMethod.Tab);
    }

    /// <summary>The pane left the screen: nothing is followed or read until it is shown again.</summary>
    public void Hidden()
    {
        if (_disposed || !_active)
        {
            return;
        }

        // Out of the visual tree nothing is read: what the pane followed is let go and a waiting refresh is dropped; Shown starts again.
        _active = false;
        Unfollow();
        _refresh.Cancel();
        OnHidden();
    }

    /// <summary>The pane is on screen again: it follows the tab again and shows what the document says now (one read).</summary>
    public void Shown()
    {
        if (_disposed || _active)
        {
            return;
        }

        _active = true;
        Follow();
        RefreshNow();
    }

    /// <summary>Asks for a refresh once typing and selecting pause (the window asks too when something else changed the rules, a save ending).</summary>
    public void RequestRefresh()
    {
        if (IsLive)
        {
            _refresh.Request();
        }
    }

    /// <summary>Reads the rules of the controls again (cheap); the state shown waits for <see cref="RequestRefresh"/>.</summary>
    public void RefreshButtons()
    {
        if (IsLive)
        {
            UpdateControls();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_started)
        {
            if (_followsNewEditors)
            {
                Tab.EditorCreated -= OnEditorCreated;
            }

            Tab.Disposing -= Dispose;
        }

        Unfollow();
        _refresh.Dispose();
    }

    /// <summary>
    /// Hooks the pane on its tab, starts following and shows the first state; the last line of the derived constructor, once its controls exist (a constructor that fails earlier hooks nothing). Once only. If the
    /// first follow or read fails, the pane lets go of everything again before the exception goes on.
    /// </summary>
    protected void Start()
    {
        if (_started || _disposed)
        {
            return;
        }

        _started = true;
        if (_followsNewEditors)
        {
            Tab.EditorCreated += OnEditorCreated;
        }

        Tab.Disposing += Dispose;
        try
        {
            Follow();
            RefreshNow();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Follows the tab (its session, its edits, its layout, whatever asks the pane for a refresh); lets go of what it followed before first, so it may be called again.</summary>
    protected abstract void Follow();

    /// <summary>Lets go of everything <see cref="Follow"/> hooked; safe when nothing is hooked.</summary>
    protected abstract void Unfollow();

    /// <summary>Reads the document and shows it (UI thread only: the model is edited there). Called only while the pane is live; <see cref="RefreshCount"/> has been raised.</summary>
    protected abstract void ShowNow();

    /// <summary>Applies the rules to the controls (enabled or disabled with the reason); cheap, no document read beyond what the source remembers.</summary>
    protected abstract void UpdateControls();

    /// <summary>The pane has just been hidden (it follows nothing and no refresh waits); a pane that keeps a note to show once ends it here.</summary>
    protected virtual void OnHidden()
    {
    }

    /// <summary>Tells the slot that <see cref="Count"/> or <see cref="Footer"/> changed.</summary>
    protected void RaiseSheetChanged() => SheetChanged?.Invoke();

    /// <summary>Reads and shows now (the refresh the pause runs, and a read a control asks for); does nothing while the pane is hidden or disposed.</summary>
    protected void RefreshNow()
    {
        if (!IsLive)
        {
            return;
        }

        RefreshCount++;
        ShowNow();
    }

    private void OnEditorCreated(EditSession session)
    {
        if (IsLive)
        {
            Follow();
            RequestRefresh();
        }
    }
}
