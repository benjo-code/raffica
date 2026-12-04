namespace Raffica.Write.Editing;

/// <summary>Why a comment operation returned null (see <see cref="TextEditor.LastCommentRefusal"/>); <see cref="None"/> after an operation that was done. A refused operation changes nothing.</summary>
public enum CommentRefusal
{
    None,

    /// <summary>A collapsed selection with no word at the caret or before it, in its paragraph or the paragraphs above in the same list of blocks.</summary>
    NoRange,

    /// <summary>Comments are anchored in the body (and its tables and content controls) only: not in a header or a footer.</summary>
    InHeaderOrFooter,

    /// <summary>Not in a footnote or an endnote.</summary>
    InNote,

    /// <summary>Not in the text of a comment.</summary>
    InComment,

    /// <summary>The range starts or ends inside a field (its result is one unit), or lies in a field that spans paragraphs (a table of contents, a bibliography).</summary>
    CrossesField,

    /// <summary>The range runs from one table cell, content control or list of blocks into another, or from outside an inline content control into it.</summary>
    CrossesControlEdge,

    /// <summary>Only the first blocks of the file are open.</summary>
    PrefixDocument,

    /// <summary>The comment holds more than text and tabs (a link, a field, a picture, a table, formatting): a new text would lose it.</summary>
    NotPlain,

    /// <summary>No comment has the id, or its place cannot take the markers of a reply.</summary>
    UnknownComment,

    /// <summary>The text is empty.</summary>
    EmptyText,

    /// <summary>The file has a comments part that could not be read, so no comment may be made or changed (a save would replace the part).</summary>
    CommentsPartUnreadable,
}
