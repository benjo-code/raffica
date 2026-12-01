using Raffica.Core.Text;
using Raffica.Hosting;
using Raffica.Write.Dialogs;
using Raffica.Write.Editing;

namespace Raffica.Write.Commands;

/// <summary>What the user chose on the Link card.</summary>
internal enum LinkEditAction
{
    /// <summary>Make the link, or change it.</summary>
    Apply,

    /// <summary>Remove the link and keep its text.</summary>
    Remove,
}

/// <summary>
/// The answer of the Link card. <paramref name="Text"/> is the text of the context, character for character, when the user did not change it (the editor then keeps the content). An <see cref="LinkEditAction.Apply"/> has
/// exactly one of <paramref name="Address"/> (normalized, or the link's own when it was not changed) and <paramref name="Place"/>; a <see cref="LinkEditAction.Remove"/> has neither.
/// </summary>
internal sealed record LinkEditRequest(LinkEditAction Action, string Text, string? Address, LinkPlace? Place);

/// <summary>
/// What the Link card shows: the text of the selection or of the link (as the paragraph holds it), the address of the link as it is in the file (empty for none), the bookmark of a link to a place, whether a link is
/// changed (else one is made), the places of the document a link can point at and whether the text can be changed (else the box is read-only, see <see cref="TextEditor.LinkTextIsFixed"/>). Read from the model when the card opens, never earlier.
/// </summary>
internal sealed record LinkEditContext(string Text, string Address, string? Anchor, bool Editing, IReadOnlyList<LinkPlace> Places, bool TextFixed = false);

/// <summary>The two cards of the links, which the window owns: the Link card and the confirmation before an address is opened. The window uses <see cref="DialogLinkCards"/>; a test puts its own in.</summary>
internal interface ILinkCards
{
    /// <summary>Asks for the link: its text and where it goes, or its removal; null when cancelled.</summary>
    Task<LinkEditRequest?> AskLinkAsync(LinkEditContext context);

    /// <summary>Shows the address in full and asks whether to open it; true only for Open.</summary>
    Task<bool> ConfirmOpenAsync(ExternalLink link);
}

/// <summary>The real cards, shown one at a time through the window's <see cref="DialogQueue"/>.</summary>
internal sealed class DialogLinkCards(DialogQueue dialogs) : ILinkCards
{
    /// <inheritdoc/>
    public Task<LinkEditRequest?> AskLinkAsync(LinkEditContext context) =>
        dialogs.ShowAsync<LinkEditRequest?>(done => LinkEditCard.Create(context, done));

    /// <inheritdoc/>
    public Task<bool> ConfirmOpenAsync(ExternalLink link) =>
        dialogs.ShowAsync<bool>(done => LinkCard.Create(link, () => done(true), () => done(false)));
}
