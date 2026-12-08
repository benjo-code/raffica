using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// What to search for: exact characters within one paragraph. With <paramref name="MatchCase"/> off the comparison ignores case without a culture; with <paramref name="WholeWord"/> a hit starts and ends where the
/// editor's word rule changes the kind of character (<see cref="TextBoundaries"/>) or beside a mark, a picture or a break. No normalizing, no wildcards and no codes.
/// </summary>
public sealed record SearchQuery(string Text, bool MatchCase = false, bool WholeWord = false);

/// <summary>Where to search: the body with its tables and content controls, or that and the footnotes and endnotes behind it. Headers, footers and comments are not searched.</summary>
public enum SearchScope
{
    Body,
    BodyAndNotes,
}

/// <summary>
/// One hit, named by the run content it lies in, so it does not depend on how far the layout has got: from <paramref name="StartOffset"/> in <paramref name="StartContent"/> up to, but not including,
/// <paramref name="EndOffset"/> in <paramref name="EndContent"/> (offsets inside the text of the content; a tab has length 1). <see cref="TextEditor.RangeOf"/> gives its place in the editor's offsets.
/// </summary>
/// <param name="Story">The story of the paragraph.</param>
/// <param name="Paragraph">The paragraph that holds the whole hit.</param>
/// <param name="StartContent">The content of the first character.</param>
/// <param name="StartOffset">The offset of the first character in that content.</param>
/// <param name="EndContent">The content of the last character.</param>
/// <param name="EndOffset">The offset behind the last character in that content.</param>
/// <param name="Replaceable">
/// False when a replace must not touch the hit: it is in a field result, in a paragraph of a field that spans paragraphs or in a content control whose lock forbids editing its content (at any depth); it crosses or
/// surrounds the edge of a hyperlink, a content control or a tracked insertion, or holds a field, content Write does not understand or hidden content between its ends; it lies in moved text; or it begins or ends in the
/// middle of a surrogate pair.
/// </param>
/// <param name="Stamp">The state of the document the hit was found in: a hit of another state is stale. An undo brings an earlier state back with other objects, so a hit of the same state still needs <see cref="TextEditor.RangeOf"/> to answer.</param>
public sealed record SearchHit(StoryRef Story, Paragraph Paragraph, RunContent StartContent, int StartOffset, RunContent EndContent, int EndOffset, bool Replaceable, EditStamp Stamp);

/// <summary>
/// One search, run in steps of a number of paragraphs so that the caller can spread it over time. The hits come in reading order: the body, then the footnotes and then the endnotes, each in the order of their first reference.
/// A change of the document makes the run stale: it finds nothing more, and a new run has to be made. Not safe for use beside an edit.
/// </summary>
public sealed class SearchRun
{
    private readonly WordDocument _document;
    private readonly long _moves;
    private readonly List<SearchHit> _hits = [];
    private IEnumerator<Paragraph>? _steps;

    internal SearchRun(WordDocument document, DocumentSearch search, SearchQuery query, SearchScope scope)
    {
        _document = document;
        _moves = document.Edits.Moves;

        // A separator stands for what is never matched.
        if (query.Text.Length == 0 || query.Text.Contains(ParagraphProjection.ObjectChar, StringComparison.Ordinal))
        {
            IsDone = true;
        }
        else
        {
            _steps = search.Walk(query, scope, _hits).GetEnumerator();
        }
    }

    /// <summary>The hits found so far. The list grows with <see cref="Step"/>; hits do not overlap.</summary>
    public IReadOnlyList<SearchHit> Hits => _hits;

    /// <summary>True when every paragraph has been searched.</summary>
    public bool IsDone { get; private set; }

    /// <summary>True when the document changed since the run was made, also when an undo has brought back the state it was made at.</summary>
    public bool IsStale => _document.Edits.Moves != _moves;

    /// <summary>A paragraph whose place among the hits the caller wants to know (see <see cref="HitsBeforeWatched"/>), set before the first step; null: none.</summary>
    public Paragraph? Watched { get; set; }

    /// <summary>How many hits stand in front of the watched paragraph, in reading order; null until the run has reached it, and when it is not searched at all (a header, a comment, a note in the writing view).</summary>
    public int? HitsBeforeWatched { get; private set; }

    /// <summary>Searches up to <paramref name="paragraphs"/> more paragraphs. Does nothing when the run is done or stale.</summary>
    public void Step(int paragraphs)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(paragraphs);
        for (var i = 0; i < paragraphs && _steps is not null && !IsStale; i++)
        {
            var before = _hits.Count;
            if (!_steps.MoveNext())
            {
                _steps.Dispose();
                _steps = null;
                IsDone = true;
            }
            else if (HitsBeforeWatched is null && ReferenceEquals(_steps.Current, Watched))
            {
                HitsBeforeWatched = before;
            }
        }
    }
}
