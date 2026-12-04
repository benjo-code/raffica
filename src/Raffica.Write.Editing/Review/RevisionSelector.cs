using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>Whether a revision is kept as it stands now (<see cref="Accept"/>) or turned back (<see cref="Reject"/>).</summary>
public enum RevisionAction
{
    Accept,
    Reject,
}

/// <summary>Which revisions <see cref="TextEditor.ResolveRevisions"/> resolves.</summary>
public abstract record RevisionSelector
{
    private RevisionSelector()
    {
    }

    /// <summary>One revision of a scan (the whole of a move, and the whole of a row, when it is part of one). The item goes stale with the next edit: <see cref="StalePositionException"/>.</summary>
    public sealed record One(RevisionItem Item) : RevisionSelector;

    /// <summary>Every revision Write can resolve, as Word's "Accept all changes" does; the rest is counted as left.</summary>
    public sealed record All : RevisionSelector;

    /// <summary>Every revision of one author that Write can resolve; an empty name is the revisions with no author.</summary>
    public sealed record ByAuthor(string Author) : RevisionSelector;
}
