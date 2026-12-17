using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Raffica.Pdf.Commands;
using Raffica.Pdf.Organizing;
using Raffica.Shell.Frame;

namespace Raffica.Pdf.Panes;

/// <summary>
/// What the sheet around the pages pane shows: the number of pages and, only while the page plan is open, the footer with the commands of the selected pages (turn, move up, move down, delete).
/// The footer is made when the frame first asks for it in the mode. The keys of the page list work from its buttons too, and a button that turns off under the keyboard gives the focus to the list.
/// </summary>
internal sealed partial class PagesPane
{
    private static readonly string[] FooterCommands = [PdfCommandIds.RotateRight, PdfCommandIds.MovePagesUp, PdfCommandIds.MovePagesDown, PdfCommandIds.DeletePages];

    private readonly List<(Button Button, CommandDefinition Command)> _footerButtons = [];
    private Control? _footer;
    private (int? Count, bool HasFooter) _sheet;

    /// <inheritdoc/>
    public event Action? SheetChanged;

    /// <summary>The commands of the window by id, for the buttons of the footer; a command it does not know gets no button.</summary>
    public Func<string, CommandDefinition?>? CommandOf { get; set; }

    /// <inheritdoc/>
    public int? Count => _organize is not null && _organizeSession is { IsActive: true } session ? session.Plan.Slots.Count : _pages.Length;

    /// <inheritdoc/>
    public Control? Footer => _organize is null ? null : _footer ??= MakeFooter();

    /// <summary>The footer if it was made, else null (tests).</summary>
    internal Control? FooterIfCreated => _footer;

    /// <summary>The buttons of the footer ask their commands again: what can run, and why not.</summary>
    public void RefreshFooter()
    {
        var hadKeyboard = false;
        foreach (var (button, command) in _footerButtons)
        {
            hadKeyboard |= button.IsFocused && !command.IsEnabled;
            DisabledReason.ApplyToIcon(button, command);
        }

        if (hadKeyboard)
        {
            KeepKeyboard();
        }
    }

    // The session says more than the sheet shows (a change of the selection): only another count or the coming and going of the footer is told.
    private void UpdateSheet()
    {
        var now = (Count, _organize is not null);
        if (now != _sheet)
        {
            _sheet = now;
            SheetChanged?.Invoke();
        }
    }

    private Grid MakeFooter()
    {
        foreach (var id in FooterCommands)
        {
            if (CommandOf?.Invoke(id) is { } command)
            {
                var button = PaneFooter.IconButton(command.IconKey["Raffica.Icon.".Length..], command.Name, () => command.Run?.Invoke());
                _footerButtons.Add((button, command));
            }
        }

        RefreshFooter();
        var row = PaneFooter.Row(PaneFooter.Label(PdfStrings.OrganizeFooterPage), PaneFooter.Group([.. _footerButtons.Select(b => b.Button)]));
        row.AddHandler(KeyDownEvent, OnFooterKeyDown, RoutingStrategies.Tunnel);
        return row;
    }

    private void OnFooterKeyDown(object? sender, KeyEventArgs e)
    {
        if (_organize is { } list && e.Key is not (Key.Enter or Key.Space))
        {
            list.HandleKeyFromOutside(e);
        }
    }

    // The button that was used is off now (nothing is selected any more): the keyboard goes to the page list instead of nowhere.
    private void KeepKeyboard() =>
        Dispatcher.Post(
            () =>
            {
                if (_organize is { } list && _topLevel?.FocusManager?.GetFocusedElement() is null or Control { IsEffectivelyEnabled: false })
                {
                    list.FocusSelected();
                }
            },
            DispatcherPriority.Input);
}
