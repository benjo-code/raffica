using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>What kind of place in the document a link points at.</summary>
public enum LinkPlaceKind
{
    /// <summary>A heading: the link points at a hidden <c>_Ref</c> bookmark over it, as a cross-reference does.</summary>
    Heading,

    /// <summary>A bookmark the user may see, by its name.</summary>
    Bookmark,
}

/// <summary>
/// A place in the document a link can point at (<see cref="TextEditor.LinkPlaces"/>). A heading is found again by <paramref name="Position"/> (the start of its paragraph), a bookmark by <paramref name="Bookmark"/> (its name);
/// <paramref name="Display"/> is the line the card shows.
/// </summary>
public sealed record LinkPlace(LinkPlaceKind Kind, TextPosition? Position, string? Bookmark, string Display);

/// <summary>Where a link goes: an address (web or e-mail) or a place in the document. Exactly one of the two is set.</summary>
public sealed record LinkDestination(string? Address, LinkPlace? Place);

/// <summary>
/// One link of a paragraph: its story and paragraph, the range of its visible text (<paramref name="Start"/> to <paramref name="End"/>, offsets of the paragraph) and where it goes.
/// </summary>
/// <param name="Address">
/// The relationship's target, and <c>#</c> and the anchor behind it when both exist and the target holds no <c>#</c> (Word then ignores the anchor). This is the string that is judged, shown and opened. Null for a link without a
/// relationship and for one whose relationship the file does not have.
/// </param>
/// <param name="Anchor">The bookmark of a link without a relationship (a place in the document), else null.</param>
/// <param name="Openable">Whether following the link can do something: an address the editor accepts, or a place in the document.</param>
public sealed record LinkInfo(StoryRef Story, Paragraph Paragraph, int Start, int End, string? Address, string? Anchor, bool Openable);

/// <summary>Why a link was not made, changed or removed. The caller words it for the user in the language of the interface.</summary>
public enum LinkRefusal
{
    /// <summary>A link stays in one paragraph.</summary>
    SeveralParagraphs,

    /// <summary>The selection takes only part of a field, or the link is part of a field's result.</summary>
    CutsField,

    /// <summary>The selection holds or overlaps another link (a link is changed with <see cref="TextEditor.EditLink"/>).</summary>
    CutsLink,

    /// <summary>The selection stands in a tracked change or crosses the edge of one.</summary>
    CutsTrackedChange,

    /// <summary>The paragraph is in a table of contents or another field over several paragraphs.</summary>
    InsideField,

    /// <summary>The address is not one the editor opens (<see cref="TextEditor.AcceptsAddress"/>).</summary>
    AddressNotAccepted,

    /// <summary>There is no text to show: the new text is empty, or the selection holds only pictures or marks.</summary>
    NoText,

    /// <summary>The document is opened as a prefix (the first blocks only).</summary>
    PrefixDocument,

    /// <summary>The place is in a content control that holds plain text, a list choice or a date, or the selection crosses the edge of a content control.</summary>
    RestrictedControl,

    /// <summary>
    /// Another text was given for content that a one-line text box cannot show or that the replace would take or flatten (<see cref="TextEditor.LinkTextIsFixed"/>). The link can still be made or changed with the text as it is.
    /// </summary>
    TextCannotBeChanged,
}
