using Raffica.Sheets.Bars;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Panes;

/// <summary>The groups of the navigator, in its order.</summary>
internal enum NavigatorGroup
{
    Sheets,
    Names,
    Tables,
    Drawings,
    Hidden,
    ExternalLinks,
}

/// <summary>A row of the navigator.</summary>
/// <param name="Detail">What stands behind the text, or null.</param>
/// <param name="Target">
/// Where the row leads, null when nothing can be shown there. A row of <see cref="NavigatorGroup.Sheets"/> and <see cref="NavigatorGroup.Drawings"/> stands for the sheet and not for the range.
/// </param>
/// <param name="Reason">Why nothing can be shown there: with a target there is none, and without one there always is.</param>
internal sealed record NavigatorRow(NavigatorGroup Group, string Text, string? Detail, GoToTarget? Target, string? Reason = null);

/// <summary>Lists what a workbook consists of. Its words come from the file: they are shown in one line and cut where nobody reads on.</summary>
internal static class NavigatorRows
{
    // Workbooks with tens of thousands of names nobody knows of are common.
    private const int MostOfAGroup = 1_000;

    private const int MaxLength = 300;

    // Excel writes it in front of the names it made itself and does not show it.
    private const string OwnNamePrefix = "_xlnm.";

    /// <summary>The rows, group by group. A group without one is not there, and of more than 1,000 names or tables the rest is counted.</summary>
    public static IReadOnlyList<NavigatorRow> Of(WorkbookOutline outline)
    {
        ArgumentNullException.ThrowIfNull(outline);
        var sheets = outline.Sheets;
        var byId = sheets.ToDictionary(s => s.Id);

        // A formula is a place only when it says so itself: another name or a table in it does not count.
        var places = outline with { Names = [], Tables = [] };
        var rows = new List<NavigatorRow>();
        rows.AddRange(sheets.Where(s => s.Visibility == SheetVisibility.Visible).Select(s => new NavigatorRow(
            NavigatorGroup.Sheets, SheetWording.NameOf(s), s.Kind == SheetKind.Chart ? SheetsStrings.NavigatorChart : null, new GoToTarget(s.Id, default))));
        AddFirst(NavigatorGroup.Names, [.. outline.Names.Where(n => !n.IsHidden)], n => RowOf(
            NavigatorGroup.Names, TextOf(n), Plain(n.Formula), NameBoxTarget.Parse(n.Formula, places, n.Sheet ?? SheetId.None)));
        AddFirst(NavigatorGroup.Tables, outline.Tables, t => RowOf(
            NavigatorGroup.Tables, Plain(t.Name), $"{SheetWording.NameOf(byId[t.Sheet])}!{t.Range}", new GoToTarget(t.Sheet, t.Range)));
        rows.AddRange(outline.SheetsWithDrawings.Select(id => RowOf(NavigatorGroup.Drawings, SheetWording.NameOf(byId[id]), null, new GoToTarget(id, default))));
        rows.AddRange(sheets.Where(s => s.Visibility != SheetVisibility.Visible).Select(s => new NavigatorRow(NavigatorGroup.Hidden, SheetWording.NameOf(s), SheetsStrings.NavigatorSheet, null, SheetsStrings.NoteEntryHidden)));
        AddFirst(NavigatorGroup.Hidden, [.. outline.Names.Where(n => n.IsHidden)], n => new NavigatorRow(NavigatorGroup.Hidden, TextOf(n), SheetsStrings.NavigatorName, null, SheetsStrings.NoteEntryHidden));
        if (outline.ExternalLinks > 0)
        {
            var count = outline.ExternalLinks == 1 ? SheetsStrings.NavigatorOneWorkbook : SheetsStrings.Fill(SheetsStrings.NavigatorWorkbooks, SheetsStrings.Count(outline.ExternalLinks));
            rows.Add(new NavigatorRow(NavigatorGroup.ExternalLinks, count, SheetsStrings.NavigatorNeverFetched, null, SheetsStrings.NoteEntryWithoutCells));
        }

        return rows;

        void AddFirst<T>(NavigatorGroup group, IReadOnlyList<T> all, Func<T, NavigatorRow> rowOf)
        {
            rows.AddRange(all.Take(MostOfAGroup).Select(rowOf));
            if (all.Count > MostOfAGroup)
            {
                rows.Add(new NavigatorRow(
                    group,
                    SheetsStrings.Fill(SheetsStrings.NavigatorMore, SheetsStrings.Count(all.Count - MostOfAGroup)),
                    SheetsStrings.NavigatorNotListed,
                    null,
                    group == NavigatorGroup.Hidden ? SheetsStrings.NoteEntryHidden : SheetsStrings.NoteEntryWithoutCells));
            }
        }

        // The name box refuses the same places with the same words.
        NavigatorRow RowOf(NavigatorGroup group, string text, string? detail, GoToTarget? target)
        {
            var reason = target is { } place ? SheetWording.RefusalOf(byId[place.Sheet]) : SheetsStrings.NoteEntryWithoutCells;
            return new NavigatorRow(group, text, detail, reason is null ? target : null, reason);
        }

        string TextOf(NameEntry name)
        {
            var text = Plain(name.Name.StartsWith(OwnNamePrefix, StringComparison.Ordinal) ? name.Name[OwnNamePrefix.Length..] : name.Name);
            return name.Sheet is { } sheet ? $"{text} ({SheetWording.NameOf(byId[sheet])})" : text;
        }
    }

    private static string Plain(string text) => CellContent.Plain(CellContent.Cut(text, MaxLength));
}
