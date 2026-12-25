using Avalonia.Automation;
using Avalonia.Controls;
using Raffica.Sheets.Grid;

namespace Raffica.Sheets.Documents;

/// <summary>
/// What a tab shows: formula bar, notes, fix bar, the cells with their scroll bars, sheet tabs. The bars have their places from the start and are put into them once,
/// because a control that was on screen and gets another parent keeps the old one in the automation tree.
/// </summary>
internal sealed partial class SheetPage : UserControl
{
    /// <param name="shaper">Shapes the text of the cells; all pages of a thread share one.</param>
    public SheetPage(TextShaper shaper)
    {
        InitializeComponent();
        Cells = new GridView(shaper) { Focusable = true };
        AutomationProperties.SetName(Cells, SheetsStrings.CellsName);
        CellsPlace.Child = Cells;
    }

    public GridView Cells { get; }

    /// <summary>The bar with the name box and the content of the active cell.</summary>
    public Control? FormulaBar { get => FormulaBarPlace.Child; set => FormulaBarPlace.Child = value; }

    /// <summary>What is said about the sheet, below the formula bar.</summary>
    public Control? Notes { get => NotesPlace.Child; set => NotesPlace.Child = value; }

    /// <summary>How a text file was read, above the cells.</summary>
    public Control? FixBar { get => FixBarPlace.Child; set => FixBarPlace.Child = value; }

    public Control? SheetTabs { get => SheetTabsPlace.Child; set => SheetTabsPlace.Child = value; }

    /// <summary>Stands in front of the cells when there are none to show, or null. The view of the cells keeps the keyboard behind it and passes the words on.</summary>
    public string? Statement
    {
        get => StatementPlace.IsVisible ? StatementText.Text : null;
        set
        {
            StatementText.Text = value;
            StatementPlace.IsVisible = value is not null;
            AutomationProperties.SetHelpText(Cells, value);
        }
    }
}
