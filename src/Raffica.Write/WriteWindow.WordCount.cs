using Avalonia.Threading;
using Raffica.Write.Documents;
using Raffica.Write.Viewing;

namespace Raffica.Write;

/// <summary>The word counts of the window: one <see cref="WordCountRunner"/> per tab, made when someone asks for it after the first sharp page of the tab, never in a measurement run, and ended with its tab. The words item of the status bar follows the one of the active tab.</summary>
internal sealed partial class WriteWindow
{
    private readonly Dictionary<WriteTab, WordCountRunner> _wordCounts = [];

    /// <summary>How many word counts were made (tests; 0 before the first sharp page of the first document).</summary>
    internal int WordCountsMade { get; private set; }

    /// <summary>The word count of a tab, made and started on the first ask; null before the tab has shown its first sharp page, in a measurement run and for a closed tab.</summary>
    internal WordCountRunner? WordCountOf(WriteTab tab)
    {
        if (_wordCounts.TryGetValue(tab, out var made))
        {
            return made;
        }

        if (_options.IsMeasuring || tab.IsDisposed || ViewOf(tab) is not { FirstSharpPageShown: true })
        {
            return null;
        }

        var runner = new WordCountRunner(tab, Dispatcher.UIThread);
        _wordCounts[tab] = runner;
        WordCountsMade++;
        tab.Disposing += () => _wordCounts.Remove(tab);
        runner.Changed += () =>
        {
            if (ReferenceEquals(Workspace.Active, tab))
            {
                ShowWordCount(runner);
            }
        };
        runner.Start();
        return runner;
    }
}
