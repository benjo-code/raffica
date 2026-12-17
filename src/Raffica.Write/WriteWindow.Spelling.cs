using Avalonia.Threading;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Proofing;
using Raffica.Write.Spelling;
using Raffica.Write.Viewing;

namespace Raffica.Write;

/// <summary>
/// The spell check of the window: one <see cref="SpellRunner"/> per tab, made on the first sharp page of a tab when the setting is on (never at start, never in a measurement run), and ended with its tab. The checker is made with the first runner.
/// Nothing here may break the tab's events: a failure of the wiring is counted and ignored. The Proofing group of the Review tab lives here too: the switch, the language picker, the walk through the marks, the menu of the word at the caret,
/// Ignore all and Add to dictionary. Nothing of the commands exists before the first question: the facts source is made when a rule first asks and reads nothing for a tab without an editing session or a runner.
/// </summary>
internal sealed partial class WriteWindow
{
    private readonly Dictionary<WriteTab, (SpellRunner Runner, Action Detach)> _spellRunners = [];
    private SpellChecker? _spellChecker;
    private SpellFactsSource? _spellFacts;
    private SpellPickers _spellPickers = null!;

    /// <summary>Replaces the checker the runners are made with (tests; set before the first sharp page).</summary>
    internal Func<SpellChecker>? SpellCheckerFactory { get; set; }

    /// <summary>The seams of the runners made from now on (tests drive them by hand).</summary>
    internal SpellRunnerSeams? SpellSeams { get; set; }

    /// <summary>How many times the wiring of a runner threw (and was ignored).</summary>
    internal int SpellWiringFailures { get; private set; }

    /// <summary>The checker the runners use; null until the first runner was made.</summary>
    internal SpellChecker? SpellCheckerIfMade => _spellChecker;

    /// <summary>The spell check of a tab, or null while none was made (tests, and the marks and commands of milestone 4.6c).</summary>
    internal SpellRunner? SpellOf(WriteTab tab) => _spellRunners.TryGetValue(tab, out var made) ? made.Runner : null;

    /// <summary>The picker list of the proofing language (tests read how often a list was asked).</summary>
    internal SpellPickers SpellPickerSet => _spellPickers;

    /// <summary>Whether the facts source of the spelling commands exists (tests; false before the first question of a command that needs facts).</summary>
    internal bool SpellFactsExist => _spellFacts is not null;

    /// <summary>How many times the document or a runner was looked at for the facts of the spelling commands (tests; 0 before the first ask).</summary>
    internal int SpellFactReads => _spellFacts?.Reads ?? 0;

    // Called when the view of a tab is made: the runner starts at the first sharp page, so nothing of the check exists before it.
    private void WatchSpelling(WriteTab tab, PageView view)
    {
        if (_options.IsMeasuring && !_options.RunsSpelling)
        {
            return;
        }

        view.FirstSharpPage += () => StartSpelling(tab, view);
    }

    private void StartSpelling(WriteTab tab, PageView view)
    {
        if (!Settings.App.Spelling || tab.IsDisposed || _spellRunners.ContainsKey(tab) || (_options.IsMeasuring && !_options.RunsSpelling))
        {
            return;
        }

        try
        {
            _spellChecker ??= SpellCheckerFactory?.Invoke() ?? SpellServices.CheckerFor(_options.SettingsFile);
            var runner = new SpellRunner(tab, _spellChecker, Dispatcher.UIThread, SpellSeams)
            {
                VisibleBlocks = view.VisibleBlocks,
                LayoutSource = () => tab.Runner.LayoutFor(view.Mode == Raffica.Write.Settings.WriteView.Writing ? LayoutMode.Flow : LayoutMode.Pages),
            };

            // Everything the window hooked for the runner is undone together: when the tab ends and when the setting goes off.
            Action detach = null!;
            Action noteChanged = () => UpdateSpellStatus();
            detach = () =>
            {
                view.ViewChanged -= runner.ViewChanged;
                runner.NoteChanged -= noteChanged;
                view.AttachSpelling(null);
                tab.Disposing -= detach;
                _spellRunners.Remove(tab);
            };
            _spellRunners[tab] = (runner, detach);
            view.ViewChanged += runner.ViewChanged;
            runner.NoteChanged += noteChanged;
            tab.Disposing += detach;
            view.AttachSpelling(runner);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SpellWiringFailures++;
        }
    }

    /// <summary>
    /// Follows the setting of the spell check for the tabs that are open: a runner is made for a tab that has shown its first page, and the runners go when the check is off. The view draws no marks of an ended runner.
    /// </summary>
    internal void ApplySpellingSetting()
    {
        if (_options.IsMeasuring && !_options.RunsSpelling)
        {
            return;
        }

        if (!Settings.App.Spelling)
        {
            foreach (var (runner, detach) in _spellRunners.Values.ToArray())
            {
                detach();
                runner.Dispose();
            }

            _spellRunners.Clear();
            UpdateSpellStatus();
            return;
        }

        foreach (var tab in Workspace.Tabs)
        {
            if (ViewOf(tab) is { FirstSharpPageShown: true } view)
            {
                StartSpelling(tab, view);
            }
        }

        UpdateSpellStatus();
    }

    // The status line says which language in the view has no dictionary (its words are not marked); the runner raises an event when that changes, and the status text of the active tab asks again.
    private string? _spellStatus;

    private void UpdateSpellStatus()
    {
        var note = Workspace.Active is { } tab && _spellRunners.TryGetValue(tab, out var made) ? made.Runner.UnsupportedLanguageNote : null;
        if (string.Equals(note, _spellStatus, StringComparison.Ordinal))
        {
            return;
        }

        _spellStatus = note;
        SpellNoteItem.Text = note is null ? null : WriteStrings.Fill(WriteStrings.NoteSpellNoDictionaryFormat, note);
        Status.Trailing.Remove(SpellNoteItem);
        if (note is not null)
        {
            Status.Trailing.Add(SpellNoteItem);
        }
    }

    // ---- the commands ----

    private SpellRefusal ReadSpellFacts(string id) =>
        (_spellFacts ??= new SpellFactsSource()).Read(Workspace.Active, Workspace.Active is { } tab ? SpellOf(tab) : null, Settings.App.Spelling, id);

    private void CreateSpellPickers() =>
        _spellPickers = new SpellPickers(() => EditCommandState.FactsOf(Workspace.Active), (id, value) => RunCommand(id, value));

    private bool SpellIsOn(string id) => id == WriteCommandIds.SpellOn && Settings.App.Spelling;

    private void AddSpellActions()
    {
        _actions[WriteCommandIds.SpellOn] = ToggleSpelling;
        _payloadActions[WriteCommandIds.SpellLanguage] = payload => RunSpell(view => view.SetSpellLanguage(payload));
        _actions[WriteCommandIds.SpellNext] = () => RunSpell(view => view.GoToNextMisspelling());
        _actions[WriteCommandIds.SpellSuggestions] = () => RunSpell(view => view.OpenSpellMenuAtCaret());
        _actions[WriteCommandIds.SpellIgnoreAll] = () => RunSpell(view => view.IgnoreAllAtCaret());
        _actions[WriteCommandIds.SpellAdd] = () => RunSpell(view => view.AddToDictionaryAtCaret());
    }

    /// <summary>Turns the spell check on or off, remembers the choice in the settings and follows it for the tabs that are open (the marks go at once when it is off).</summary>
    internal void ToggleSpelling()
    {
        Settings.SetSpelling(!Settings.App.Spelling);
        ApplySpellingSetting();
        RefreshCommandStates();
    }

    // A spelling command runs on the active view, which takes the focus back (a ribbon button that kept it would swallow the typing and the menu's keys).
    private bool RunSpell(Func<PageView, bool> run)
    {
        if (ActiveView is not { } view)
        {
            return false;
        }

        if (!view.IsFocused)
        {
            view.Focus();
        }

        return run(view);
    }
}
