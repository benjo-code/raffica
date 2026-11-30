using System.Globalization;

namespace Raffica.Write.Model;

/// <summary>A hyperlink address the package does not have yet: the story it was added for, the relationship id the story's <see cref="Hyperlink"/> names and the address as written.</summary>
public sealed record NewLink(StoryRef Story, string RelationshipId, string Target);

/// <summary>
/// The addresses of a document's hyperlinks: the new ones, held here until a save writes them as external hyperlink relationships of their parts, and the ones the file has
/// (read through <see cref="Existing"/>). Relationship ids belong to a part, not to a story: all footnotes share one part, as do the endnotes and the comments, and so do two
/// header references that name one part. A part copied from another (<see cref="HeaderFooterPart.RelationshipsFrom"/>) answers for the ids of its source too, its own first.
/// </summary>
/// <remarks>
/// Entries are never removed and undo never touches the store: a save writes an entry only when the serialised part still refers to its id. A new id is <c>rLink</c> and a
/// number above every <c>rLink</c> number the part (or a part it was copied from) uses, so it cannot collide with the <c>rId</c> ids of the file and of <see cref="MediaStore"/>.
/// Whatever a part of the file holds is asked for once and kept, and every look-up is a dictionary look-up: a paste of thousands of links costs no more for each than the first.
/// An address is stored and returned as written; nothing here judges it (the save accepts only what the editor's gate accepts). No exception or message here carries an address.
/// </remarks>
public sealed class LinkTargets
{
    private const string IdPrefix = "rLink";
    private const string EndnotePrefix = "endnote:";

    // The most digits of a number of the file that counts for the next one: a longer one cannot overflow the count and is only stepped over.
    private const int MaxDigits = 18;

    private readonly WordDocument _document;
    private readonly object _gate = new();
    private readonly Dictionary<PartKey, PartLinks> _parts = [];
    private readonly List<NewLink> _added = [];
    private NewLink[]? _snapshot;
    private int _count;

    internal LinkTargets(WordDocument document) => _document = document;

    /// <summary>Where the package layer says which hyperlink relationships (id and target as written) the file has for the part of a story; asked at most once per part, when an address is first wanted.</summary>
    public Func<StoryRef, IReadOnlyDictionary<string, string>>? Existing { get; set; }

    /// <summary>Where the package layer says every relationship id (of any type) the file has for the part of a story; asked at most once per part, when an id is first made, so a new one never equals one of them.</summary>
    public Func<StoryRef, IEnumerable<string>>? ExistingIds { get; set; }

    /// <summary>The new addresses, oldest first; a snapshot that later additions do not change.</summary>
    public IReadOnlyList<NewLink> Added
    {
        get
        {
            lock (_gate)
            {
                return _snapshot ??= [.. _added];
            }
        }
    }

    internal bool Any => Volatile.Read(ref _count) > 0;

    /// <summary>The address a relationship id of the story's part names (new ones first, then the file's), or null when the part has no such hyperlink relationship.</summary>
    public string? TargetOf(StoryRef story, string relationshipId)
    {
        ArgumentNullException.ThrowIfNull(relationshipId);
        lock (_gate)
        {
            foreach (var level in Chain(story))
            {
                var links = LinksOf(level.Part);
                if (links.ById.TryGetValue(relationshipId, out var added))
                {
                    return added.Target;
                }

                if (HyperlinksOf(links, level)?.TryGetValue(relationshipId, out var target) == true)
                {
                    return target;
                }
            }

            return null;
        }
    }

    /// <summary>The relationship id under which the story's part names <paramref name="target"/>: the one an earlier call for the same part and address returned, else a new one.</summary>
    public string Add(StoryRef story, string target)
    {
        ArgumentException.ThrowIfNullOrEmpty(target);
        lock (_gate)
        {
            var chain = Chain(story);
            var own = LinksOf(chain[0].Part);
            if (own.IdByTarget.TryGetValue(target, out var known))
            {
                return known;
            }

            long highest = 0;
            foreach (var level in chain)
            {
                var links = LinksOf(level.Part);
                ReadIds(links, level);
                highest = Math.Max(highest, Math.Max(links.HighestNew, links.HighestInFile));
            }

            string made;
            do
            {
                made = IdPrefix + (++highest).ToString(CultureInfo.InvariantCulture);
            }
            while (chain.Exists(level => LinksOf(level.Part).FileIds?.Contains(made) == true));

            var link = new NewLink(story, made, target);
            own.HighestNew = highest;
            own.New.Add(link);
            own.ById.Add(made, link);
            own.IdByTarget.Add(target, made);
            _added.Add(link);
            _snapshot = null;
            Volatile.Write(ref _count, _added.Count);
            return made;
        }
    }

    /// <summary>
    /// The new addresses the part of a story can refer to, one for each relationship id: its own and, for a header or footer that was copied, those of the parts it was copied from
    /// (the nearest wins). The save writes the ones the serialised part refers to. Read it only while the model is not changed.
    /// </summary>
    public IReadOnlyList<NewLink> AddedFor(StoryRef story)
    {
        lock (_gate)
        {
            var found = new List<NewLink>();
            if (_added.Count == 0)
            {
                return found;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var level in Chain(story))
            {
                foreach (var link in LinksOf(level.Part).New)
                {
                    if (seen.Add(link.RelationshipId))
                    {
                        found.Add(link);
                    }
                }
            }

            return found;
        }
    }

    private static long NumberOf(string id)
    {
        if (!id.StartsWith(IdPrefix, StringComparison.Ordinal))
        {
            return 0;
        }

        var digits = id.AsSpan(IdPrefix.Length);
        return digits.Length <= MaxDigits && long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
    }

    private PartLinks LinksOf(PartKey part)
    {
        if (!_parts.TryGetValue(part, out var links))
        {
            _parts.Add(part, links = new PartLinks());
        }

        return links;
    }

    private IReadOnlyDictionary<string, string>? HyperlinksOf(PartLinks links, Level level)
    {
        if (links.Hyperlinks is null && Existing is { } read && StoryOf(level) is { } story)
        {
            links.Hyperlinks = read(story);
        }

        return links.Hyperlinks;
    }

    private void ReadIds(PartLinks links, Level level)
    {
        if (links.FileIds is not null || ExistingIds is not { } read || StoryOf(level) is not { } story)
        {
            return;
        }

        links.FileIds = new HashSet<string>(read(story), StringComparer.Ordinal);
        foreach (var id in links.FileIds)
        {
            links.HighestInFile = Math.Max(links.HighestInFile, NumberOf(id));
        }
    }

    // A story that names the part of a level, or null when none does. A source of a copy is searched for only when the file has to be asked about it.
    private StoryRef? StoryOf(Level level)
    {
        if (level.Asked is { } asked)
        {
            return asked;
        }

        foreach (var (id, candidate) in _document.HeadersFooters)
        {
            if (ReferenceEquals(candidate, level.Part.HeaderFooter))
            {
                return new StoryRef(StoryKind.HeaderFooter, id);
            }
        }

        return null;
    }

    // The part of a story and, for a header or footer, the parts it was copied from.
    private List<Level> Chain(StoryRef story)
    {
        if (story.Kind != StoryKind.HeaderFooter || story.Key is null || !_document.HeadersFooters.TryGetValue(story.Key, out var part))
        {
            var key = story.Kind switch
            {
                StoryKind.Note => story.Key?.StartsWith(EndnotePrefix, StringComparison.Ordinal) == true ? EndnotePrefix : string.Empty,
                StoryKind.HeaderFooter => story.Key,
                _ => null,
            };
            return [new Level(new PartKey(story.Kind, key, null), story)];
        }

        var chain = new List<Level> { new(new PartKey(StoryKind.HeaderFooter, null, part), story) };
        for (var depth = 0; part.RelationshipsFrom is { } source && depth < 64; depth++)
        {
            chain.Add(new Level(new PartKey(StoryKind.HeaderFooter, null, source), null));
            part = source;
        }

        return chain;
    }

    // A part of the document: the notes and comments by their kind, a header or footer by its object (two relationship ids may name one).
    private readonly record struct PartKey(StoryKind Kind, string? Key, HeaderFooterPart? HeaderFooter);

    // A part of a chain and, for the first, the story that was asked about.
    private readonly record struct Level(PartKey Part, StoryRef? Asked);

    // What is known of one part: its new links, and what the file holds for it once that was asked.
    private sealed class PartLinks
    {
        public List<NewLink> New { get; } = [];

        public Dictionary<string, NewLink> ById { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, string> IdByTarget { get; } = new(StringComparer.Ordinal);

        public long HighestNew { get; set; }

        public IReadOnlyDictionary<string, string>? Hyperlinks { get; set; }

        public HashSet<string>? FileIds { get; set; }

        public long HighestInFile { get; set; }
    }
}
