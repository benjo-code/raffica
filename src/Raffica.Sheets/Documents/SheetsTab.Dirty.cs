using Raffica.Hosting.Saving;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Xlsx;

namespace Raffica.Sheets.Documents;

// The file of the tab, and whether the workbook is another one than that of it.
internal sealed partial class SheetsTab : IClosableDocument
{
    private const string WorkbookExtension = ".xlsx";
    private const string MacroExtension = ".xlsm";

    /// <summary>It has changes now, or none any more.</summary>
    public event Action? DirtyChanged;

    /// <summary>A full path, null for a new workbook that was never saved.</summary>
    public string? Path { get; private set; }

    /// <summary>The name of the file, or that of a new workbook.</summary>
    public string Title => Chip.Title;

    /// <summary>
    /// Whether the workbook is another one than that of the file. An undo back to what was saved leaves no change, and one past it makes one. What is typed and not in the
    /// workbook yet is none.
    /// </summary>
    public bool IsDirty => Session.Status.IsDirty;

    long IClosableDocument.Revision => Session.Status.State;

    /// <summary>The save that is under way, from the entry that it ends to the last card. It never fails; without one it is over.</summary>
    public Task Saving { get; private set; } = Task.CompletedTask;

    public bool IsSaving => !Saving.IsCompleted;

    /// <summary>Whether the file is written for so long already that it is said.</summary>
    public bool IsSavingSaid { get; private set; }

    /// <summary>Whether the user was told that the file has values that Sheets could not calculate.</summary>
    public bool IsNotCurrentSaid { get; set; }

    /// <summary>Whether a save needs a name first: a new workbook has none, and a text file is never written.</summary>
    public bool NeedsName => Path is null || Session.Csv is not null;

    /// <summary>The name that is offered for the file of the workbook.</summary>
    public string SuggestedName => Path is null ? Title + Extension
        : System.IO.Path.GetExtension(Title).Equals(Extension, StringComparison.OrdinalIgnoreCase) ? Title
        : System.IO.Path.ChangeExtension(Title, Extension);

    /// <summary>What a file of this workbook ends in, whatever the name of the one that is open: the kind of a workbook never changes, and Excel opens none under the name of the other.</summary>
    public string Extension => HasMacros ? MacroExtension : WorkbookExtension;

    /// <summary>Whether the file is a workbook with macros.</summary>
    public bool HasMacros => Session.Kind == PackageKind.MacroWorkbook;

    /// <summary>Whether it is a template or an add-in, which has no right name but its own: called a workbook it is one that Excel does not open.</summary>
    public bool KeepsItsName => Session.Kind == PackageKind.Other;

    /// <summary>A save begins, or the last one is over. Meanwhile there is no other, and a text file is not read again.</summary>
    internal void FollowSave(Task saving)
    {
        Saving = saving;
        if (!_isDisposed)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>Has the worker save the workbook. Under another name that is the file of the tab from then on.</summary>
    /// <exception cref="OperationCanceledException">The tab was closed.</exception>
    internal async Task<SaveReply> SaveAsync(string path, bool isSaveAs, bool overwriteChanged)
    {
        SaveReply reply;
        using (_runLater(SayIt, s_quietTime))
        {
            try
            {
                reply = await Session.SaveAsync(path, isSaveAs, overwriteChanged);
            }
            finally
            {
                IsSavingSaid = false;
            }
        }

        if (_isDisposed)
        {
            throw new OperationCanceledException();
        }

        if (reply.Failure is null && isSaveAs)
        {
            Path = path;
            Chip.Title = System.IO.Path.GetFileName(path);
            Chip.Path = path;
        }

        // The word of the worker is still on its way, and whoever asks next has to know that nothing is unsaved.
        Refresh();
        return reply;

        void SayIt()
        {
            if (!_isDisposed)
            {
                IsSavingSaid = true;
                Changed?.Invoke();
            }
        }
    }

    // The chip shows what was told last.
    private void FollowDirty()
    {
        if (Chip.IsDirty != IsDirty)
        {
            Chip.IsDirty = IsDirty;
            DirtyChanged?.Invoke();
        }
    }
}
