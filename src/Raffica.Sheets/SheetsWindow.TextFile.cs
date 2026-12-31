using Avalonia.Controls;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing;
using Raffica.Shell.Frame;

namespace Raffica.Sheets;

/// <summary>
/// The bars above the cells: how a text file was read, and what of a sheet is not shown as the file has it. The lists of the fix bar and those of the ribbon show and do the same
/// (<see cref="CsvChoices"/>, <see cref="RunCommand"/>).
/// </summary>
internal sealed partial class SheetsWindow
{
    // What a change of a type did, while the status bar shows it in place of a closed bar.
    private string? _counts;

    private bool IsFixBarShown => Workspace.Active?.View.FixBar is { IsVisible: true };

    // The bar holds its place from the start and gets its content when the first rows are on screen.
    private void AttachFixBar(SheetsTab tab)
    {
        if (tab.Session.Csv is null)
        {
            return;
        }

        var bar = new FixBar();
        tab.View.FixBar = bar;
        bar.SeparatorChosen += separator => Choose(SheetsCommandIds.CsvSeparator, separator.ToString());
        bar.DecimalMarkChosen += mark => Choose(SheetsCommandIds.CsvDecimalMark, mark.ToString());
        bar.TypeChosen += type => Choose(SheetsCommandIds.CsvColumnType, type.ToString());
        bar.Closed += () => ShowFixBar(isShown: false);
        bar.Left += () => FocusCells(tab);

        var said = tab.LastChange;
        tab.Changed += () =>
        {
            if (!ReferenceEquals(tab.LastChange, said))
            {
                said = tab.LastChange;
                if (ReferenceEquals(Workspace.Active, tab))
                {
                    ShowCounts(bar.IsVisible ? null : said);
                    if (_counts is not null)
                    {
                        // The status bar does not read out a hint, and the announcer of the bar is as hidden as the bar.
                        tab.View.Cells.Announcer.Say(_counts);
                    }
                }
            }
        };

        var cells = tab.View.Cells;
        var column = -1;
        cells.FirstFrameDrawn += () =>
        {
            tab.Changed += Show;
            cells.SelectionChanged += () =>
            {
                if (cells.Position.Selection.Input.Col != column)
                {
                    Show();
                }
            };
            Show();
        };

        // With the first entry there is nothing to choose any more, unless it is given up. Every other one changes nothing here.
        var isEdited = false;
        tab.EntriesMade += () => tab.Entries.Changed += () =>
        {
            if (tab.IsEdited != isEdited)
            {
                isEdited = tab.IsEdited;
                Show();
                RefreshCommandStates();
            }
        };

        void Show()
        {
            if (tab.Session.Csv is null && bar.IsVisible)
            {
                // It was saved as a workbook: nothing holds any more of what the bar says.
                HideFixBar(tab, bar);
            }

            if (tab.Choices is { } choices)
            {
                column = choices.Column;
                bar.Show(choices.Csv, choices.Column, choices.IsBroken, choices.Pending, tab.LastChange, choices.PendingType, choices.IsEdited, choices.IsSaving);
            }
        }

        void Choose(string id, string value)
        {
            RunCommand(id, value);

            // A choice that was not taken is not shown either.
            Show();
        }
    }

    private void ShowCounts(ColumnChange? change)
    {
        var before = _counts;
        _counts = change is null ? null : FixBarText.Of(change);

        // The words of the key tips have the same place while they are on.
        if (Status.Hint is null || Status.Hint == before)
        {
            Status.Hint = _counts;
        }
    }

    // The bar is made for the first note there is. One that comes late moves the cells down: colour rules are known only after the sheet was read to its end, and an empty row kept for them in every workbook would cost more.
    private void AttachNotes(SheetsTab tab)
    {
        NotesBar? bar = null;
        tab.Changed += Show;
        tab.View.Cells.NotAllShown += Show;
        Show();

        void Show()
        {
            // The fix bar says itself that the rest of a text file cannot be read.
            var notes = tab.View.Cells.Scene is { } scene
                ? SheetNotes.Of(
                    tab.Session.Outline.Sheets[tab.ActiveSheet],
                    scene,
                    tab.View.Cells.IsDrawnInPart,
                    tab.Session.Csv is null && tab.Session.FailureOf(tab.ActiveSheet) is not null)
                : [];
            if (bar is null)
            {
                if (notes.Count == 0)
                {
                    return;
                }

                bar = new NotesBar();
                bar.Closed += () => FocusCells(tab);
                tab.View.Notes = bar;
                if (_options.IsMeasuring)
                {
                    bar.Announcer.Release();
                }
            }

            bar.Show(tab.ActiveSheet, notes);
        }
    }

    private void ShowFixBar(bool isShown)
    {
        if (Workspace.Active is { View.FixBar: { } bar } tab)
        {
            if (isShown)
            {
                bar.IsVisible = true;
                ShowCounts(null);
            }
            else
            {
                HideFixBar(tab, bar);
            }

            RefreshCommandStates();
        }
    }

    private void HideFixBar(SheetsTab tab, Control bar)
    {
        var hadKeyboard = bar.IsKeyboardFocusWithin;
        bar.IsVisible = false;
        if (hadKeyboard)
        {
            FocusCells(tab);
        }
    }

    private void FocusCells(SheetsTab tab) => tab.View.Cells.Focus(_paneFocus.LastInput);

    private void ChooseForTextFile(string id, object? value)
    {
        if (Workspace.Active is { } tab)
        {
            Status.Message = null;
            _ = GuardAsync(() => tab.ChooseAsync(id, value as string));
        }
    }

    /// <summary>How often a list of the ribbon was asked what it holds: not before one is opened.</summary>
    internal int ListReads { get; private set; }

    /// <summary>The list of a command: where cells are inserted or deleted, or what holds for a text file, where there is nothing to choose without one.</summary>
    private PickerDefinition PickerOf(string id) => EditCommands.ItemsOf(id) is not null ? new(
        () =>
        {
            ListReads++;
            return EditCommands.ItemsOf(id)!;
        },
        value => RunCommand(id, value),
        IsAction: true) : new(
        () =>
        {
            ListReads++;
            return Workspace.Active?.Choices?.ItemsOf(id) ?? [];
        },
        value => RunCommand(id, value),
        SelectedId: () => Workspace.Active?.Choices?.SelectedOf(id),
        SelectedLabel: () => Workspace.Active?.Choices?.LabelOf(id));
}
