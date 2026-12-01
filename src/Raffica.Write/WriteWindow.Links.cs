using Raffica.Write.Commands;
using Raffica.Write.Viewing;

namespace Raffica.Write;

/// <summary>
/// The link commands of the Insert tab (Insert or edit link, Open link, Remove link): the commands of the ribbon, the command search and the macOS menu, the key Ctrl+K (Cmd+K on the Mac), the cards and the facts that
/// enable the commands. Nothing exists before the first use.
/// </summary>
internal sealed partial class WriteWindow
{
    private ILinkCards? _linkCards;
    private LinkFactsSource? _linkFacts;
    private bool _linkCardOpen;

    /// <summary>The cards of the links: the dialogs of the window (made on first use), or the cards a test put in.</summary>
    internal ILinkCards LinkCards
    {
        get => _linkCards ??= new DialogLinkCards(Dialogs);
        set => _linkCards = value;
    }

    /// <summary>Whether the cards object of the links exists (tests; false before the first use).</summary>
    internal bool LinkCardsExist => _linkCards is not null;

    /// <summary>How many times the place of the selection was worked out for the facts of the link commands (tests; 0 before the first ask).</summary>
    internal int LinkFactReads => _linkFacts?.Reads ?? 0;

    private LinkBlock ReadLinkFacts(string id) => (_linkFacts ??= new LinkFactsSource()).Read(Workspace.Active, id);

    private void AddLinkActions()
    {
        _actions[WriteCommandIds.LinkInsert] = () => _ = GuardAsync(LinkAsync);
        _actions[WriteCommandIds.LinkOpen] = () => RunLinkFromUi(view => view.RunOpenLinkCommand());
        _actions[WriteCommandIds.LinkRemove] = () => RunLinkFromUi(view => view.RunRemoveLinkCommand());
    }

    // The Link card (the link and the places are read from the model when it opens), then the answer under the same plan check as the other cards: an answer after the document changed is refused with a note.
    private async Task LinkAsync()
    {
        if (_linkCardOpen || ActiveView is not { } view)
        {
            return;
        }

        if (view.PrepareLinkCard() is not { } card)
        {
            view.Focus();
            return;
        }

        var plan = CardPlan.Of(view);
        LinkEditRequest? request;
        _linkCardOpen = true;
        try
        {
            request = await LinkCards.AskLinkAsync(card.Context);
        }
        finally
        {
            _linkCardOpen = false;
        }

        if (request is null || CardIsStale(view, plan))
        {
            return;
        }

        RunLinkFromUi(active => active.RunLinkCommand(card, request));
    }

    // Runs a link command on the active view. The view takes the focus back (a ribbon button that kept it would swallow the typing), unless the command opened a card: that one keeps the keys.
    private void RunLinkFromUi(Func<PageView, bool> command)
    {
        if (ActiveView is not { } view)
        {
            return;
        }

        command(view);
        if (!Host.IsOpen && !view.IsFocused)
        {
            view.Focus();
        }
    }

    // The key of the page view: always claimed; where the rules refuse the command, the key says why.
    private bool RunLinkKey(PageView view, string id)
    {
        if (!_rules.Allows(id))
        {
            if (_rules.ReasonFor(id) is { } reason)
            {
                ShowStructureNote(view, reason);
            }

            return true;
        }

        RunCommand(id);
        return true;
    }
}
