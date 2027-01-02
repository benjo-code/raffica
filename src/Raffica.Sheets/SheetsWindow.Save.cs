using System.Globalization;
using Avalonia.Platform.Storage;
using Raffica.Core.Documents;
using Raffica.Hosting;
using Raffica.Hosting.Cards;
using Raffica.Hosting.Saving;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Xlsx;

namespace Raffica.Sheets;

/// <summary>New workbooks, and what the saves of <see cref="SheetsSaveFlow"/> ask and say.</summary>
internal sealed partial class SheetsWindow
{
    internal SheetsSaveFlow Saves { get; }

    /// <summary>Replaces the system dialog for a name (tests).</summary>
    internal Func<SheetsTab, Task<SavePick?>>? SavePicker { get; set; }

    /// <summary>Whose paper a new workbook has (tests replace it).</summary>
    internal RegionInfo PaperRegion { get; set; } = RegionInfo.CurrentRegion;

    /// <summary>Shows a new workbook. An entry that is open ends first; one that is refused stays on screen.</summary>
    internal async Task NewWorkbookAsync()
    {
        if (Workspace.Active is { } tab && !await EndEntriesAsync(tab))
        {
            return;
        }

        if (!IsClosing)
        {
            var (name, isLetter, culture) = (SheetsStrings.Fill(SheetsStrings.DefaultSheetName, 1), BlankPaper.For(PaperRegion) == PaperSize.Letter, CultureInfo.CurrentCulture);
            await Flow.NewAsync(() => WorkbookSession.NewAsync(name, isLetter, culture, DateOnly.FromDateTime(DateTime.Now)));
        }
    }

    private void Save(bool isSaveAs)
    {
        if (Workspace.Active is { } tab)
        {
            FocusDocument(evenFromAnotherPart: true);
            _ = GuardAsync(() => isSaveAs ? Saves.SaveAsAsync(tab) : Saves.SaveAsync(tab));
        }
    }

    private static string? ReasonOfSave(SheetsTab tab, string id) =>
        tab.IsSaving ? SheetsStrings.ReasonSaving
        : tab.Session.Csv is { RowsNotLoaded: > 0 } ? SheetsStrings.ReasonPartNotSaved
        : tab.Session is { Csv: not null, Failure: not null } ? SheetsStrings.SaveNotRead
        : tab.IsRereading ? SheetsStrings.SheetLoading
        : id == SheetsCommandIds.SaveAs || tab.IsDirty || tab.Path is null || tab.EntriesIfMade?.HasAny == true || tab.View.SheetTabs is SheetTabStrip { NameBox: not null } ? null
        : SheetsStrings.ReasonNothingToSave;

    // ---- what a save asks and says ----

    async Task<bool> ISaveDesk.EndEntriesForSaveAsync(SheetsTab tab)
    {
        if (tab.EntriesIfMade is not { } entries || await entries.CommitForSaveAsync())
        {
            return true;
        }

        Workspace.Select(tab);
        if (!tab.IsClosed && ReferenceEquals(Workspace.Active, tab))
        {
            // The entry says why it was refused, also one that was typed while the save waited, and nobody would see that there is no new file. Out first, so that the same words
            // again are read out again.
            Status.Message = null;
            Status.Message = SheetsStrings.Fill(SheetsStrings.NoteNotSavedForEntry, entries.Reason ?? SheetsStrings.ReasonEntryOpen);
        }

        return false;
    }

    async Task<SavePick?> ISaveDesk.PickSavePathAsync(SheetsTab tab)
    {
        if (_pickerShowing || IsClosing)
        {
            return null;
        }

        ShowTab(tab);
        _pickerShowing = true;

        // The picker may take the key up of the S: without this it would stay "down", and the next Ctrl+S would count as a repeat.
        _keysDown.Clear();
        try
        {
            return await (SavePicker ?? PickSaveWithSystemDialogAsync)(tab);
        }
        finally
        {
            _pickerShowing = false;
            _keysDown.Clear();
        }
    }

    private async Task<SavePick?> PickSaveWithSystemDialogAsync(SheetsTab tab)
    {
        using var start = await PickerStart.ResolveAsync(StorageProvider, Path.GetDirectoryName(tab.Path ?? tab.RestoredFrom));
        var options = SaveOptionsFor(tab, OperatingSystem.IsLinux());
        options.SuggestedStartLocation = start;
        var file = await StorageProvider.SaveFilePickerAsync(options);

        // The dialog has asked already whether a file that stands there may be replaced.
        return file?.TryGetLocalPath() is { } path ? new SavePick(path, File.Exists(path)) : null;
    }

    /// <summary>What the system dialog for a name is asked for: the one kind of file that comes out of it, whatever is typed.</summary>
    /// <param name="tab">The tab that is saved.</param>
    /// <param name="onLinux">Whether the dialogs of Linux are asked. They put the extension behind a name only after they asked whether a file may be replaced, so
    /// a name typed without one would replace the file there unasked. They get no extension; the save adds it and refuses a name that is taken.</param>
    internal static FilePickerSaveOptions SaveOptionsFor(SheetsTab tab, bool onLinux)
    {
        var extension = tab.Extension;
        var (words, mime, apple) = tab.Session.Kind switch
        {
            PackageKind.Workbook => (SheetsStrings.OpenFilterWorkbooks, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "org.openxmlformats.spreadsheetml.sheet"),
            PackageKind.MacroWorkbook => (SheetsStrings.SaveFilterMacro, "application/vnd.ms-excel.sheet.macroEnabled.12", "org.openxmlformats.spreadsheetml.sheet.macroenabled"),
            PackageKind.Template => (SheetsStrings.SaveFilterTemplate, "application/vnd.openxmlformats-officedocument.spreadsheetml.template", "org.openxmlformats.spreadsheetml.template"),
            PackageKind.MacroTemplate => (SheetsStrings.SaveFilterMacroTemplate, "application/vnd.ms-excel.template.macroEnabled.12", "org.openxmlformats.spreadsheetml.template.macroenabled"),
            PackageKind.AddIn => (SheetsStrings.SaveFilterAddIn, "application/vnd.ms-excel.addin.macroEnabled.12", null),
            _ => (SheetsStrings.SaveFilterSameType, (string?)null, (string?)null),
        };
        return new FilePickerSaveOptions
        {
            Title = SheetsStrings.SaveDialogTitle,
            SuggestedFileName = tab.SuggestedName,
            DefaultExtension = extension.Length == 0 || onLinux ? null : extension[1..],
            ShowOverwritePrompt = true,
            FileTypeChoices = extension.Length == 0 || (onLinux && mime is null) ? []
                :
                [
                    new FilePickerFileType(words)
                    {
                        Patterns = onLinux ? null : ["*" + extension, "*" + extension.ToUpperInvariant()],
                        MimeTypes = mime is null ? null : [mime],
                        AppleUniformTypeIdentifiers = apple is null ? null : [apple],
                    },
                ],
        };
    }

    Task<ChangedChoice> ISaveDesk.AskChangedAsync(SheetsTab tab)
    {
        ShowTab(tab);
        return Dialogs.ShowAsync<ChangedChoice>(done => ChangedOriginalCard.Create(ShownName(tab), done));
    }

    Task ISaveDesk.ShowSaveFailureAsync(SheetsTab tab, string fileName, SaveFailure failure)
    {
        ShowTab(tab);
        var reason = SaveProblems.Reason(failure.Problem, CellOf(tab, failure));
        return Dialogs.ShowAsync<bool>(done => SaveErrorCard.Create(ShownName(fileName), reason, () => done(true)));
    }

    void ISaveDesk.Saved(SheetsTab tab, SaveReply reply, bool hasNewPath)
    {
        if (hasNewPath)
        {
            _recent.Touch(tab.Path!);
            UpdateTitle();
        }

        if (reply.NotCurrent > 0 && !tab.IsNotCurrentSaid)
        {
            tab.IsNotCurrentSaid = true;
            tab.Note(reply.NotCurrent == 1 ? SheetsStrings.NoteSavedOneNotCurrent : SheetsStrings.Fill(SheetsStrings.NoteSavedNotCurrent, SheetsStrings.Count(reply.NotCurrent)));
        }
    }

    private static string CellOf(SheetsTab tab, SaveFailure failure)
    {
        if (failure.Sheet == SheetId.None)
        {
            return string.Empty;
        }

        var sheet = failure.Sheet == tab.ActiveSheet || !tab.Outline.TrySheet(failure.Sheet, out var other) ? null : other.Name;
        return Editing.ReferencePointer.Of(new Model.CellRange(failure.Cell, failure.Cell), sheet) ?? failure.Cell.ToString();
    }

    // A question or a card is about the file that can be seen behind it.
    private void ShowTab(SheetsTab tab)
    {
        if (!ReferenceEquals(Workspace.Active, tab) || IsStartShown)
        {
            Workspace.Select(tab);
        }

        BringToFront();
    }
}
