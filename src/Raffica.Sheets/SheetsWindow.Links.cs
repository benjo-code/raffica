using Raffica.Core.Text;
using Raffica.Hosting;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Model;

namespace Raffica.Sheets;

/// <summary>
/// The commands that act on the cells, and the links in them. What a link says comes from the file: an address is shown in full and opened only after "Open", a place in the
/// workbook is shown at once, and everything else is refused in the status bar.
/// </summary>
internal sealed partial class SheetsWindow
{
    private bool _isConfirmingLink;

    // What the shown buttons say about the link of the active cell.
    private string? _linkReason;

    private void AttachCells(SheetsTab tab)
    {
        tab.View.Cells.LinkRequested += link => FollowLink(tab, link);
        tab.View.Cells.SelectionChanged += () =>
        {
            if (!ReferenceEquals(Workspace.Active, tab))
            {
                return;
            }

            // A refusal is about the cell of that moment.
            Status.Message = null;
            if (ReasonOfCells(SheetsCommandIds.OpenLink) != _linkReason)
            {
                RefreshCommandStates();
            }
        };
    }

    private void SelectAllCells()
    {
        Workspace.Active?.View.Cells.SelectAll();
        FocusDocument(evenFromAnotherPart: true);
    }

    private void OpenLinkOfCell()
    {
        if (Workspace.Active is { } tab && LinkOfCell(tab) is { } link)
        {
            FocusDocument(evenFromAnotherPart: true);
            FollowLink(tab, link);
        }
    }

    private static Hyperlink? LinkOfCell(SheetsTab tab)
    {
        var selection = tab.View.Cells.Position.Selection;
        return tab.View.Cells.LinkAt(selection.Start ?? selection.Active);
    }

    /// <summary>Why a command that acts on the cells cannot do anything with those of the active file, or null.</summary>
    private string? ReasonOfCells(string id)
    {
        if (id is not (SheetsCommandIds.SelectAll or SheetsCommandIds.OpenLink) || Workspace.Active is not { } tab)
        {
            return null;
        }

        if (tab.View.Cells.Scene is not { } scene)
        {
            return tab.View.Statement ?? SheetsStrings.SheetLoading;
        }

        if (id == SheetsCommandIds.SelectAll || LinkOfCell(tab) is not null)
        {
            return null;
        }

        return scene.Sheet.IsComplete ? SheetsStrings.ReasonNoLink
            : tab.Session.FailureOf(tab.ActiveSheet) is null ? SheetsStrings.ReasonLinksLoading
            : SheetsStrings.ReasonLinksNotRead;
    }

    private void FollowLink(SheetsTab tab, Hyperlink link)
    {
        // Out first, so that the same words again are read out again.
        Status.Message = null;
        if (link.Target is { Length: > 0 } target && !target.StartsWith('#'))
        {
            if (AddressOf(target, link.Location) is { } address)
            {
                _ = GuardAsync(() => OpenAddressAsync(address));
            }
            else
            {
                Status.Message = SheetsStrings.NoteLinkNotOpened;
            }

            return;
        }

        var place = link.Target is { Length: > 1 } inside ? inside[1..] : link.Location;
        Status.Message = string.IsNullOrEmpty(place) ? SheetsStrings.NoteLinkNotOpened : GoToPlace(tab, place);
    }

    /// <summary>The address with the place in the page that the file keeps apart from it, or without one that no address can have.</summary>
    private static ExternalLink? AddressOf(string target, string? location)
    {
        if (!string.IsNullOrEmpty(location) && !target.Contains('#', StringComparison.Ordinal) && ExternalLink.TryParse($"{target}#{location}", out var whole))
        {
            return whole;
        }

        return ExternalLink.TryParse(target, out var link) ? link : null;
    }

    private async Task OpenAddressAsync(ExternalLink address)
    {
        if (_isConfirmingLink)
        {
            return;
        }

        _isConfirmingLink = true;
        try
        {
            if (await Dialogs.ShowAsync<bool>(done => LinkCard.Create(address, () => done(true), () => done(false))))
            {
                AddressLauncher(new Uri(address.Url));
            }
        }
        finally
        {
            _isConfirmingLink = false;
        }
    }

    /// <summary>Goes to a place of the workbook, or says why not.</summary>
    private static string? GoToPlace(SheetsTab tab, string place)
    {
        var outline = tab.Session.Outline;
        if (NameBoxTarget.Parse(place, outline, tab.ActiveSheet) is not { } target)
        {
            return SheetsStrings.NotePlaceNotFound;
        }

        var sheet = outline.Sheets[target.Sheet];
        if (sheet.Visibility != SheetVisibility.Visible)
        {
            return SheetsStrings.NoteSheetHidden;
        }

        if (sheet.Kind != SheetKind.Cells)
        {
            return SheetsStrings.SheetWithoutCells;
        }

        tab.GoTo(target.Sheet, target.Range);
        return null;
    }
}
