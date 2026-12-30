namespace Raffica.Hosting.Saving;

/// <summary>What the user chose when asked about a document with unsaved changes.</summary>
internal enum CloseChoice
{
    Save,
    DontSave,
    Cancel,
}

/// <summary>What the guard needs of a tab.</summary>
internal interface IClosableDocument
{
    /// <summary>Whether the document has unsaved changes.</summary>
    bool IsDirty { get; }

    /// <summary>The revision of the document: it changes with every change.</summary>
    long Revision { get; }
}

/// <summary>
/// Decides whether a tab may close, in one place for every way a tab goes: the close button and command, the close of the window, and a quit (Cmd+Q through the host).
/// A clean tab closes at once; a tab with unsaved changes asks once. <c>Save</c> closes only if the save worked and nothing is unsaved again (what was typed while the file
/// was written is queued and replayed after the save, so it would be lost with the tab); <c>Don't save</c> closes; <c>Cancel</c> keeps the tab. A save that is already running
/// is waited for first (it is never discarded), and its end decides whether there is still something to ask. The guard never closes a tab itself.
/// </summary>
/// <remarks>
/// The PDF app's <c>CloseGuard</c> is a near neighbour (the same three answers, the same order for several tabs) but is written around its own modes (plan, redaction,
/// recognition) and tab type; Write and Sheets use this one.
/// </remarks>
/// <param name="prompt">Asks the question for a tab (the window selects the tab, brings itself to the front and shows <see cref="Cards.UnsavedChangesCard"/> through its dialog queue).</param>
/// <param name="save">Saves the tab (with every error shown to the user already) and says whether it worked.</param>
/// <param name="whenIdle">Completes when no save of the tab runs (null: no save can run).</param>
/// <param name="isClosed">Says whether the tab is closed already (null: no tab can be); the questions before an update pass such a tab by.</param>
internal sealed class CloseGuard<TTab>(Func<TTab, Task<CloseChoice>> prompt, Func<TTab, Task<bool>> save, Func<TTab, Task>? whenIdle = null, Func<TTab, bool>? isClosed = null)
    where TTab : class, IClosableDocument
{
    private bool IsClosed(TTab tab) => isClosed?.Invoke(tab) == true;

    public async Task<bool> CanCloseAsync(TTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (whenIdle is not null)
        {
            await whenIdle(tab);
        }

        if (!tab.IsDirty)
        {
            return true;
        }

        return await prompt(tab) switch
        {
            CloseChoice.Save => await save(tab) && !tab.IsDirty,
            CloseChoice.DontSave => true,
            _ => false,
        };
    }

    /// <summary>Asks for every tab in turn, in the order given, and stops at the first one that must stay.</summary>
    public async Task<bool> CanCloseAllAsync(IEnumerable<TTab> tabs)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        foreach (var tab in tabs)
        {
            if (!await CanCloseAsync(tab))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The questions before an update ends the app (milestone 4.9). Unlike a close, nothing is written before the last answer: every tab with unsaved changes is asked first
    /// (a running save is waited for), then the saves run. Nothing is closed or released. False on Cancel, on a save that did not work, and when a document changed after it was
    /// answered or after it was found clean (a save can take as long as its picker is open); the update then does not go on.
    /// </summary>
    public async Task<bool> AskForUpdateAsync(IReadOnlyList<TTab> tabs)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        var saves = new List<TTab>();
        var discarded = new Dictionary<TTab, long>();
        foreach (var tab in tabs)
        {
            if (whenIdle is not null)
            {
                await whenIdle(tab);
            }

            if (IsClosed(tab) || !tab.IsDirty)
            {
                continue;
            }

            switch (await prompt(tab))
            {
                case CloseChoice.Save:
                    saves.Add(tab);
                    break;
                case CloseChoice.DontSave:
                    discarded[tab] = tab.Revision;
                    break;
                default:
                    return false;
            }
        }

        foreach (var tab in saves)
        {
            if (!IsClosed(tab) && !(await save(tab) && !tab.IsDirty))
            {
                return false;
            }
        }

        return tabs.All(tab => IsClosed(tab) || !tab.IsDirty
            || (discarded.TryGetValue(tab, out var revision) && revision == tab.Revision));
    }
}
