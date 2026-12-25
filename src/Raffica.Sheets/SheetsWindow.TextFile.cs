using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Documents;
using Raffica.Shell.Frame;

namespace Raffica.Sheets;

/// <summary>
/// The bars above the cells: how a text file was read, and what of a sheet is not shown as the file has it. The lists of the fix bar and those of the ribbon show and do the same
/// (<see cref="CsvChoices"/>, <see cref="RunCommand"/>).
/// </summary>
internal sealed partial class SheetsWindow
{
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

        void Show()
        {
            if (tab.Choices is { } choices)
            {
                column = choices.Column;
                bar.Show(choices.Csv, choices.Column, choices.IsBroken, choices.Pending, tab.LastChange);
            }
        }

        void Choose(string id, string value)
        {
            RunCommand(id, value);

            // A choice that was not taken is not shown either.
            Show();
        }
    }

    // The bar is made for the first note there is.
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
            }

            bar.Show(tab.ActiveSheet, notes);
        }
    }

    private void ShowFixBar(bool isShown)
    {
        if (Workspace.Active is { View.FixBar: { } bar } tab)
        {
            var hadKeyboard = bar.IsKeyboardFocusWithin;
            bar.IsVisible = isShown;
            if (hadKeyboard && !isShown)
            {
                FocusCells(tab);
            }

            RefreshCommandStates();
        }
    }

    private void FocusCells(SheetsTab tab) => tab.View.Cells.Focus(_paneFocus.LastInput);

    private void ChooseForTextFile(string id, object? value)
    {
        if (Workspace.Active is { } tab)
        {
            _ = GuardAsync(() => tab.ChooseAsync(id, value as string));
        }
    }

    /// <summary>The list of a command of the text files. There is nothing to choose without one.</summary>
    private PickerDefinition PickerOf(string id) => new(
        () => Workspace.Active?.Choices?.ItemsOf(id) ?? [],
        value => RunCommand(id, value),
        SelectedId: () => Workspace.Active?.Choices?.SelectedOf(id),
        SelectedLabel: () => Workspace.Active?.Choices?.LabelOf(id));
}
