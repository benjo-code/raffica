using System.Globalization;
using Avalonia.Platform.Storage;
using Raffica.Core.Documents;
using Raffica.Hosting;
using Raffica.Hosting.Cards;
using Raffica.Hosting.Saving;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Reading;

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
            var (name, isLetter, culture) = (SheetsStrings.NewSheetName, BlankPaper.For(PaperRegion) == PaperSize.Letter, CultureInfo.CurrentCulture);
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
        : id == SheetsCommandIds.SaveAs && tab.KeepsItsName ? SheetsStrings.SaveNoWorkbook
        : id == SheetsCommandIds.SaveAs || tab.IsDirty || tab.Path is null || tab.EntriesIfMade?.HasAny == true ? null
        : SheetsStrings.ReasonNothingToSave;

    // ---- what a save asks and says ----

    async Task<bool> ISaveDesk.EndEntriesForSaveAsync(SheetsTab tab)
    {
        if (tab.EntriesIfMade is not { } entries || await entries.CommitForSaveAsync())
        {
            return true;
        }

        Workspace.Select(tab);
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
        using var start = await PickerStart.ResolveAsync(StorageProvider, Path.GetDirectoryName(tab.Path));
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = SheetsStrings.SaveDialogTitle,
            SuggestedFileName = tab.SuggestedName,
            DefaultExtension = tab.Extension[1..],
            ShowOverwritePrompt = true,
            SuggestedStartLocation = start,
            FileTypeChoices =
            [
                tab.HasMacros
                    ? new FilePickerFileType(SheetsStrings.SaveFilterMacro)
                    {
                        Patterns = ["*.xlsm", "*.XLSM"],
                        MimeTypes = ["application/vnd.ms-excel.sheet.macroEnabled.12"],
                        AppleUniformTypeIdentifiers = ["org.openxmlformats.spreadsheetml.sheet.macroenabled"],
                    }
                    : new FilePickerFileType(SheetsStrings.OpenFilterWorkbooks)
                    {
                        Patterns = ["*.xlsx", "*.XLSX"],
                        MimeTypes = ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"],
                        AppleUniformTypeIdentifiers = ["org.openxmlformats.spreadsheetml.sheet"],
                    },
            ],
        });

        // The dialog has asked already whether a file that stands there may be replaced.
        return file?.TryGetLocalPath() is { } path ? new SavePick(path, File.Exists(path)) : null;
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
        if (failure.Sheet < 0)
        {
            return string.Empty;
        }

        var sheet = failure.Sheet == tab.ActiveSheet ? null : tab.Session.Outline.Sheets[failure.Sheet].Name;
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
