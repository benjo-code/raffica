using Avalonia.Threading;
using Raffica.Write.Documents;
using Raffica.Write.Layout;
using Raffica.Write.Proofing;
using Raffica.Write.Spelling;
using Raffica.Write.Viewing;

namespace Raffica.Write;

/// <summary>
/// The spell check of the window: one <see cref="SpellRunner"/> per tab, made on the first sharp page of a tab when the setting is on (never at start, never in a measurement run), and ended with its tab. The checker is made with the first runner.
/// Nothing here may break the tab's events: a failure of the wiring is counted and ignored.
/// </summary>
internal sealed partial class WriteWindow
{
    private readonly Dictionary<WriteTab, (SpellRunner Runner, Action Detach)> _spellRunners = [];
    private SpellChecker? _spellChecker;

    /// <summary>Replaces the checker the runners are made with (tests; set before the first sharp page).</summary>
    internal Func<SpellChecker>? SpellCheckerFactory { get; set; }

    /// <summary>The seams of the runners made from now on (tests drive them by hand).</summary>
    internal SpellRunnerSeams? SpellSeams { get; set; }

    /// <summary>How many times the wiring of a runner threw (and was ignored).</summary>
    internal int SpellWiringFailures { get; private set; }

    /// <summary>The checker the runners use; null until the first runner was made.</summary>
    internal SpellChecker? SpellCheckerIfMade => _spellChecker;

    /// <summary>The spell check of a tab, or null while none was made (tests, and the marks of milestone 4.6c, Task 7).</summary>
    internal SpellRunner? SpellOf(WriteTab tab) => _spellRunners.TryGetValue(tab, out var made) ? made.Runner : null;

    // Called when the view of a tab is made: the runner starts at the first sharp page, so nothing of the check exists before it.
    private void WatchSpelling(WriteTab tab, PageView view)
    {
        if (_options.IsMeasuring)
        {
            return;
        }

        view.FirstSharpPage += () => StartSpelling(tab, view);
    }

    private void StartSpelling(WriteTab tab, PageView view)
    {
        if (!Settings.App.Spelling || tab.IsDisposed || _spellRunners.ContainsKey(tab) || _options.IsMeasuring)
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
            detach = () =>
            {
                view.ViewChanged -= runner.ViewChanged;
                tab.Disposing -= detach;
                _spellRunners.Remove(tab);
            };
            _spellRunners[tab] = (runner, detach);
            view.ViewChanged += runner.ViewChanged;
            tab.Disposing += detach;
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
        if (_options.IsMeasuring)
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
            return;
        }

        foreach (var tab in Workspace.Tabs)
        {
            if (ViewOf(tab) is { FirstSharpPageShown: true } view)
            {
                StartSpelling(tab, view);
            }
        }
    }
}
