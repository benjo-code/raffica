using System.Globalization;
using Raffica.Write.Editing;
using Raffica.Write.Model;

namespace Raffica.Write.Panes;

/// <summary>
/// One row of the revisions pane: what the pane shows of a revision and what names it. The row is a value: two reads that find the same revision at the same place in the scan give equal rows, so a pane that
/// reads again after every edit makes no row again when nothing it shows changed. <see cref="Index"/> is the position in the scan (all revisions of the document in document order, whatever the filters), and a row
/// acts only while the scan of the moment holds an equal row at that index (<see cref="Of"/> is the one way to make one).
/// </summary>
/// <param name="Index">The position of the revision in <see cref="RevisionScan.Items"/>.</param>
/// <param name="Kind">What happened (check <see cref="Target"/> too, see <see cref="RevisionItem.Kind"/>).</param>
/// <param name="Change">Insertion, deletion or move of a paragraph mark, else null.</param>
/// <param name="Target">The part of the document the revision is about.</param>
/// <param name="Author">The author's name as the file has it, empty for none (shown as "Unknown author"); the interface only, never a log or an exception.</param>
/// <param name="Date">When it was made, if the file says.</param>
/// <param name="Excerpt">At most 60 characters of the changed text; the interface only.</param>
/// <param name="Support">Whether Write can accept and reject it, and if not, why (the scan decides; the pane never does).</param>
/// <param name="Story">The part of the document it is in.</param>
internal sealed record RevisionRow(int Index, RevisionKind Kind, TrackedChangeKind? Change, RevisionTarget Target, string Author, DateTimeOffset? Date, string Excerpt, RevisionSupport Support, StoryRef Story)
{
    /// <summary>The row of the revision <paramref name="item"/> that stands at <paramref name="index"/> of its scan.</summary>
    public static RevisionRow Of(int index, RevisionItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new RevisionRow(index, item.Kind, item.Change, item.Target, item.Author, item.Date, item.Excerpt, item.Support, item.Story);
    }

    /// <summary>Whether the revision is a change of formatting (hidden by default in the pane).</summary>
}

/// <summary>What a row control asks for: accept or reject the revision of a row.</summary>
internal sealed record RevisionRowAction(RevisionAction Action, RevisionRow Row);

/// <summary>What the revisions pane may ask of the window.</summary>
/// <param name="BlockedReason">Why the controls cannot work now (a save is running, the document is still opening, a failed session), null when they can.</param>
/// <param name="Run">Accepts or rejects the revision of a row inside one editing operation (the view checks the row against a fresh scan first); false when it was refused before anything changed.</param>
/// <param name="GoTo">Moves the caret to the revision of a row and scrolls there; false when the row is stale or the view cannot go there (the view says so in a note).</param>
/// <param name="Step">Goes to the next (true) or the previous change from the caret, as the commands do.</param>
/// <param name="IncludeNotes">Whether the view draws notes (false in the writing view): the walk offers no note change then.</param>
/// <param name="Note">Shows a short note in the window (a refused stale row says so); null in a pane without a window.</param>
internal sealed record RevisionsPaneActions(Func<string?> BlockedReason, Func<RevisionRowAction, bool> Run, Func<RevisionRow, bool> GoTo, Func<bool, bool> Step, Func<bool> IncludeNotes, Action<string>? Note = null);

/// <summary>The choices of the kind filter of the pane.</summary>
internal enum RevisionKindFilter
{
    /// <summary>Every change except changes of formatting (the default).</summary>
    Changes,

    /// <summary>Insertions (text, paragraph marks and table rows).</summary>
    Insertions,

    /// <summary>Deletions (text, paragraph marks and table rows).</summary>
    Deletions,

    /// <summary>Moves.</summary>
    Moves,

    /// <summary>Changes of formatting only.</summary>
    Formatting,

    /// <summary>Everything.</summary>
    All,
}

/// <summary>What the pane lists: an author (null for every author, empty for changes with no author name) and a kind.</summary>
internal sealed record RevisionFilter(string? Author, RevisionKindFilter Kind)
{
    /// <summary>The filter the pane starts with.</summary>
    public static RevisionFilter Default { get; } = new(null, RevisionKindFilter.Changes);

    /// <summary>Whether the kind filter shows changes of formatting.</summary>
    public bool ShowsFormatting => Kind is RevisionKindFilter.Formatting or RevisionKindFilter.All;

    /// <summary>Whether <paramref name="item"/> passes both parts of the filter.</summary>
    public bool Matches(RevisionItem item) => MatchesAuthor(item) && MatchesKind(item);

    /// <summary>Whether <paramref name="item"/> passes the author part alone.</summary>
    public bool MatchesAuthor(RevisionItem item) => Author is null || string.Equals(Author, item.Author, StringComparison.Ordinal);

    private bool MatchesKind(RevisionItem item)
    {
        // A paragraph mark counts as what it does (an inserted mark is an insertion), a row as its kind says (insert or delete).
        var effective = item.Change;
        return Kind switch
        {
            RevisionKindFilter.All => true,
            RevisionKindFilter.Changes => item.Kind != RevisionKind.PropertyChange,
            RevisionKindFilter.Formatting => item.Kind == RevisionKind.PropertyChange,
            RevisionKindFilter.Insertions => item.Kind == RevisionKind.Insert || effective == TrackedChangeKind.Insert,
            RevisionKindFilter.Deletions => item.Kind == RevisionKind.Delete || effective == TrackedChangeKind.Delete,
            RevisionKindFilter.Moves => item.Kind is RevisionKind.MoveFrom or RevisionKind.MoveTo || effective is TrackedChangeKind.MoveFrom or TrackedChangeKind.MoveTo,
            _ => true,
        };
    }
}

/// <summary>
/// What the pane shows after a read: the rows that pass the filter (at most <see cref="RevisionsSource.MaximumRows"/>), how many pass in all, how many formatting changes the kind filter hides, the authors to choose from and
/// how many revisions the view can walk to (the same filter as the Next and Previous commands).
/// </summary>
internal sealed record RevisionsView(IReadOnlyList<RevisionRow> Rows, int Matching, int FormattingHidden, int Total, IReadOnlyList<string> Authors, bool HasUnknownAuthor, int Navigable);

/// <summary>
/// Reads the revisions of a document for the revisions pane, the way the sections pane reads sections: on the UI thread, where the model is edited, remembered for the model and its edit moves (the same question asks
/// nothing again; an undo restores an old stamp with other paragraph objects, a move count that never falls does not) and bounded (<see cref="MaximumRows"/>). The scan is read once for a stamp and the filter is applied to it (a change of the filter never scans again, and only the rows that are shown are made).
/// Nothing exists and nothing is read before the first ask.
/// </summary>
internal sealed class RevisionsSource
{
    /// <summary>The most rows the pane lists; with more it lists the first ones and says how many there are.</summary>
    internal const int MaximumRows = 2000;

    private ((WordDocument Model, long Moves) Key, RevisionScan Scan, IReadOnlyList<string> Authors, bool Unknown)? _scan;
    private (RevisionScan Scan, RevisionFilter Filter, bool Notes, RevisionsView View)? _view;

    /// <summary>How many times the document was scanned (tests; 0 before the first ask).</summary>
    public int Reads { get; private set; }

    /// <summary>The view of the model as it is now for a filter; <paramref name="includeNotes"/> is false where the view draws no notes (the writing view).</summary>
    public RevisionsView Read(WordDocument model, RevisionFilter filter, bool includeNotes)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(filter);
        var (scan, authors, unknown) = Scanned(model);
        if (_view is { } known && ReferenceEquals(known.Scan, scan) && known.Filter == filter && known.Notes == includeNotes)
        {
            return known.View;
        }

        var rows = new List<RevisionRow>();
        var matching = 0;
        var hidden = 0;
        for (var i = 0; i < scan.Items.Count; i++)
        {
            var item = scan.Items[i];
            if (!filter.ShowsFormatting && item.Kind == RevisionKind.PropertyChange && filter.MatchesAuthor(item))
            {
                hidden++;
            }

            if (!filter.Matches(item))
            {
                continue;
            }

            matching++;
            if (rows.Count < MaximumRows)
            {
                rows.Add(RevisionRow.Of(i, item));
            }
        }

        var view = new RevisionsView(rows, matching, hidden, scan.Count, authors, unknown, RevisionLocator.Navigable(model, scan, includeNotes));
        _view = (scan, filter, includeNotes, view);
        return view;
    }

    private (RevisionScan Scan, IReadOnlyList<string> Authors, bool Unknown) Scanned(WordDocument model)
    {
        var key = (model, model.Edits.Moves);
        if (_scan is { } known && known.Key == key)
        {
            return (known.Scan, known.Authors, known.Unknown);
        }

        Reads++;
        var scan = RevisionScanner.Scan(model);
        var unknown = scan.Items.Any(i => i.Author.Length == 0);
        _scan = (key, scan, scan.Authors, unknown);
        _view = null;
        return (scan, scan.Authors, unknown);
    }
}

/// <summary>The words for a row of the revisions pane, in the UI language.</summary>
internal static class RevisionRowWording
{
    /// <summary>What happened, in a few words ("Inserted text", "Paragraph formatting changed").</summary>
    public static string Kind(RevisionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Target switch
        {
            RevisionTarget.Content => row.Kind switch
            {
                RevisionKind.Delete => WriteStrings.RevKindDelete,
                RevisionKind.MoveFrom => WriteStrings.RevKindMoveFrom,
                RevisionKind.MoveTo => WriteStrings.RevKindMoveTo,
                _ => WriteStrings.RevKindInsert,
            },
            RevisionTarget.ParagraphMark => row.Change switch
            {
                TrackedChangeKind.Delete => WriteStrings.RevKindMarkDelete,
                TrackedChangeKind.MoveFrom => WriteStrings.RevKindMarkMoveFrom,
                TrackedChangeKind.MoveTo => WriteStrings.RevKindMarkMoveTo,
                _ => WriteStrings.RevKindMarkInsert,
            },
            RevisionTarget.Row => row.Kind == RevisionKind.Delete ? WriteStrings.RevKindRowDelete : WriteStrings.RevKindRowInsert,
            RevisionTarget.ParagraphProperties => WriteStrings.RevKindParagraphFormat,
            RevisionTarget.RunProperties => WriteStrings.RevKindTextFormat,
            RevisionTarget.TableProperties => WriteStrings.RevKindTableFormat,
            RevisionTarget.TableGrid => WriteStrings.RevKindTableGrid,
            RevisionTarget.TableRowExceptions or RevisionTarget.RowProperties => WriteStrings.RevKindRowFormat,
            RevisionTarget.CellProperties => WriteStrings.RevKindCellFormat,
            RevisionTarget.SectionProperties => WriteStrings.RevKindSectionFormat,
            RevisionTarget.Numbering => WriteStrings.RevKindNumbering,
            RevisionTarget.CellChange => WriteStrings.RevKindCell,
            RevisionTarget.RowItem => WriteStrings.RevKindRowItem,
            _ => throw new ArgumentOutOfRangeException(nameof(row)),
        };
    }

    /// <summary>The most characters of an author's name the pane shows; the filter and the colour still use the full name.</summary>
    public const int MaxShownAuthor = 80;

    /// <summary>A name as the pane shows it: at most <see cref="MaxShownAuthor"/> characters, a longer one cut (never inside a surrogate pair) and ended with an ellipsis. Display only.</summary>
    public static string Shown(string author)
    {
        ArgumentNullException.ThrowIfNull(author);
        if (author.Length <= MaxShownAuthor)
        {
            return author;
        }

        var keep = MaxShownAuthor - 1;
        if (char.IsHighSurrogate(author[keep - 1]))
        {
            keep--;
        }

        return string.Concat(author.AsSpan(0, keep), "\u2026");
    }

    /// <summary>The author as shown ("Unknown author" for none, a long name shortened).</summary>
    public static string Author(RevisionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Author.Length == 0 ? WriteStrings.RevisionsUnknownAuthor : Shown(row.Author);
    }

    /// <summary>The first line of a row: what happened and by whom.</summary>
    public static string Title(RevisionRow row) => WriteStrings.Fill(WriteStrings.RevisionsRowTitle, Kind(row), Author(row));

    /// <summary>The date of a row in the user's format, empty when the file has none.</summary>
    public static string Date(RevisionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Date is { } date ? date.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) : string.Empty;
    }

    /// <summary>
    /// The note for a revision the editor LEFT when <paramref name="action"/> ran on it (<c>RevisionOutcome.Left</c> above 0), or null when the scan's value does not explain it: the shapes Write never resolves are named, the half of a move
    /// with no partner and the last mark of the body are resolved on their own, and the mark before a table is left by Accept only, so a "left" for those has another cause and gets the plain note.
    /// </summary>
    public static string? LeftReason(RevisionSupport support, RevisionAction action) => support switch
    {
        RevisionSupport.UnsupportedRowOrCell or RevisionSupport.UnsupportedCellChange or RevisionSupport.UnsupportedNumbering or RevisionSupport.UnsupportedInComment => SupportReason(support),
        RevisionSupport.UnsupportedMarkBeforeTable when action == RevisionAction.Accept => SupportReason(support),
        _ => null,
    };

    /// <summary>
    /// What the scan says about a revision Write cannot (or cannot fully) resolve, null for a supported one. It is the tooltip of the row and the note an Accept or Reject on it shows when the editor left it: the scan's
    /// value is what was found in the file, never a decision (<see cref="RevisionSupport"/>), so the buttons ask the editor and read its outcome.
    /// </summary>
    public static string? SupportReason(RevisionSupport support) => support switch
    {
        RevisionSupport.Supported => null,
        RevisionSupport.UnsupportedRowOrCell => WriteStrings.RevSupportRowOrCell,
        RevisionSupport.UnsupportedCellChange => WriteStrings.RevSupportCellChange,
        RevisionSupport.UnsupportedNumbering => WriteStrings.RevSupportNumbering,
        RevisionSupport.UnsupportedInComment => WriteStrings.RevSupportInComment,
        RevisionSupport.UnpairedMove => WriteStrings.RevSupportUnpairedMove,
        RevisionSupport.UnsupportedMarkBeforeTable => WriteStrings.RevSupportMarkBeforeTable,
        RevisionSupport.UnsupportedMarkAtBodyEnd => WriteStrings.RevSupportMarkAtBodyEnd,
        _ => throw new ArgumentOutOfRangeException(nameof(support)),
    };
}
