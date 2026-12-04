namespace Raffica.Write.Model;

/// <summary>
/// The loaded parts of a Word document. The body is always there; every other part is <see langword="null"/> (or absent
/// from <see cref="HeadersFooters"/>) when the file has no such part or the caller did not ask for it.
/// </summary>
public sealed class WordDocument
{
    public WordDocument(Story body)
    {
        ArgumentNullException.ThrowIfNull(body);
        Body = body;
        Links = new LinkTargets(this);
    }

    public Story Body { get; }

    /// <summary>The edit revision and the dirty state of this document.</summary>
    public DocumentEdits Edits { get; } = new();

    public StyleSheet? Styles { get; set; }

    public NumberingDefinitions? Numbering { get; set; }

    public DocumentSettings? Settings { get; set; }

    public NoteCollection? Footnotes { get; set; }

    public NoteCollection? Endnotes { get; set; }

    private CommentCollection? _comments;
    private Func<CommentCollection?>? _commentsLoader;
    private readonly Lock _commentsLock = new();

    /// <summary>
    /// The comments of the document, null when it has none. A document opened for its first page may hold the comments part unread (<see cref="CommentsLoader"/>): it is read by the first ask, whoever asks and from whichever
    /// thread (one at a time), so the first page never pays for it. Setting the value, null included, ends any wait for the loader.
    /// </summary>
    public CommentCollection? Comments
    {
        get
        {
            lock (_commentsLock)
            {
                if (_commentsLoader is { } loader)
                {
                    _commentsLoader = null;
                    _comments = loader();
                }

                return _comments;
            }
        }

        set
        {
            lock (_commentsLock)
            {
                _commentsLoader = null;
                _comments = value;
            }
        }
    }

    private bool _commentsUnreadable;

    /// <summary>
    /// True when the document has a comments part that could not be read (a whole-fit prefix open read it on the first ask and failed): <see cref="Comments"/> is then null and no comment may be made or saved over the part, as a full
    /// open would have refused the file. Asking reads the part if that has not happened yet.
    /// </summary>
    public bool CommentsUnreadable
    {
        get
        {
            _ = Comments;
            lock (_commentsLock)
            {
                return _commentsUnreadable;
            }
        }

        set
        {
            lock (_commentsLock)
            {
                _commentsUnreadable = value;
            }
        }
    }

    /// <summary>Reads the comments part when <see cref="Comments"/> is first asked (null result: no comments); null when there is nothing to wait for. Set by the package layer only.</summary>
    public Func<CommentCollection?>? CommentsLoader
    {
        get
        {
            lock (_commentsLock)
            {
                return _commentsLoader;
            }
        }

        set
        {
            lock (_commentsLock)
            {
                _commentsLoader = value;
            }
        }
    }

    private MediaStore? _media;

    /// <summary>Where the package layer says which relationship ids the main part uses; asked once, when <see cref="Media"/> is first used, so an opened file pays nothing for it.</summary>
    public Func<IEnumerable<string>>? MainRelationshipIds { get; set; }

    /// <summary>Whether <see cref="Media"/> was ever used.</summary>
    public bool HasMedia => Volatile.Read(ref _media) is not null;

    /// <summary>The new pictures of the document, made on first use.</summary>
    public MediaStore Media => Volatile.Read(ref _media) ?? InitMedia();

    private MediaStore InitMedia()
    {
        var made = new MediaStore(MainRelationshipIds?.Invoke());
        return Interlocked.CompareExchange(ref _media, made, null) ?? made;
    }

    /// <summary>The hyperlink addresses: the file's and the new ones.</summary>
    public LinkTargets Links { get; }

    /// <summary>Whether an address was ever added to <see cref="Links"/>.</summary>
    public bool HasNewLinks => Links.Any;

    /// <summary>The header and footer parts, keyed by the relationship id the sections' <see cref="HeaderFooterReference"/>s use.</summary>
    public IDictionary<string, HeaderFooterPart> HeadersFooters { get; } = new Dictionary<string, HeaderFooterPart>(StringComparer.Ordinal);
}
