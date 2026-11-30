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
/// An address is stored and returned as written; nothing here judges it (the save accepts only what the editor's gate accepts). No exception or message here carries an address.
/// </remarks>
public sealed class LinkTargets
{
    private const string IdPrefix = "rLink";
    private const string EndnotePrefix = "endnote:";

    private readonly WordDocument _document;
    private readonly object _gate = new();
    private readonly Dictionary<PartKey, IReadOnlyDictionary<string, string>> _existing = [];
    private Entry[] _added = [];

    internal LinkTargets(WordDocument document) => _document = document;

    /// <summary>Where the package layer says which hyperlink relationships (id and target as written) the file has for the part of a story; asked at most once per part, when an address is first wanted.</summary>
    public Func<StoryRef, IReadOnlyDictionary<string, string>>? Existing { get; set; }

    /// <summary>Where the package layer says every relationship id (of any type) the file has for the part of a story; asked when an id is made, so a new one never equals one of them.</summary>
    public Func<StoryRef, IEnumerable<string>>? ExistingIds { get; set; }

    /// <summary>The new addresses, oldest first; a snapshot that later additions do not change.</summary>
    public IReadOnlyList<NewLink> Added => Array.ConvertAll(Volatile.Read(ref _added), e => e.Link);

    internal bool Any => Volatile.Read(ref _added).Length > 0;

    /// <summary>The address a relationship id of the story's part names (new ones first, then the file's), or null when the part has no such hyperlink relationship.</summary>
    public string? TargetOf(StoryRef story, string relationshipId)
    {
        ArgumentNullException.ThrowIfNull(relationshipId);
        lock (_gate)
        {
            foreach (var (part, source) in Chain(story))
            {
                foreach (var entry in _added)
                {
                    if (entry.Part == part && string.Equals(entry.Link.RelationshipId, relationshipId, StringComparison.Ordinal))
                    {
                        return entry.Link.Target;
                    }
                }

                if (source is { } known && ExistingOf(part, known).TryGetValue(relationshipId, out var target))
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
            var own = chain[0].Part;
            foreach (var entry in _added)
            {
                if (entry.Part == own && string.Equals(entry.Link.Target, target, StringComparison.Ordinal))
                {
                    return entry.Link.RelationshipId;
                }
            }

            long highest = 0;
            foreach (var (part, source) in chain)
            {
                foreach (var entry in _added)
                {
                    if (entry.Part == part)
                    {
                        highest = Math.Max(highest, NumberOf(entry.Link.RelationshipId));
                    }
                }

                if (source is { } known && ExistingIds?.Invoke(known) is { } ids)
                {
                    foreach (var id in ids)
                    {
                        highest = Math.Max(highest, NumberOf(id));
                    }
                }
            }

            var made = IdPrefix + (highest + 1).ToString(CultureInfo.InvariantCulture);
            Volatile.Write(ref _added, [.. _added, new Entry(own, new NewLink(story, made, target))]);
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
            if (_added.Length == 0)
            {
                return found;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (part, _) in Chain(story))
            {
                foreach (var entry in _added)
                {
                    if (entry.Part == part && seen.Add(entry.Link.RelationshipId))
                    {
                        found.Add(entry.Link);
                    }
                }
            }

            return found;
        }
    }

    private static long NumberOf(string id) =>
        id.StartsWith(IdPrefix, StringComparison.Ordinal) && long.TryParse(id.AsSpan(IdPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number < long.MaxValue ? number : 0;

    private IReadOnlyDictionary<string, string> ExistingOf(PartKey part, StoryRef story)
    {
        if (_existing.TryGetValue(part, out var known))
        {
            return known;
        }

        if (Existing is null)
        {
            return new Dictionary<string, string>();
        }

        return _existing[part] = Existing(story);
    }

    // The part of a story and, for a header or footer, the parts it was copied from; each with a story that names it, or null when no story does.
    private List<(PartKey Part, StoryRef? Story)> Chain(StoryRef story)
    {
        if (story.Kind != StoryKind.HeaderFooter || story.Key is null || !_document.HeadersFooters.TryGetValue(story.Key, out var part))
        {
            var key = story.Kind switch
            {
                StoryKind.Note => story.Key?.StartsWith(EndnotePrefix, StringComparison.Ordinal) == true ? EndnotePrefix : string.Empty,
                StoryKind.HeaderFooter => story.Key,
                _ => null,
            };
            return [(new PartKey(story.Kind, key, null), story)];
        }

        var chain = new List<(PartKey Part, StoryRef? Story)> { (new PartKey(StoryKind.HeaderFooter, null, part), story) };
        for (var depth = 0; part.RelationshipsFrom is { } source && depth < 64; depth++)
        {
            StoryRef? named = null;
            foreach (var (id, candidate) in _document.HeadersFooters)
            {
                if (ReferenceEquals(candidate, source))
                {
                    named = new StoryRef(StoryKind.HeaderFooter, id);
                    break;
                }
            }

            chain.Add((new PartKey(StoryKind.HeaderFooter, null, source), named));
            part = source;
        }

        return chain;
    }

    // A part of the document: the notes and comments by their kind, a header or footer by its object (two relationship ids may name one).
    private readonly record struct PartKey(StoryKind Kind, string? Key, HeaderFooterPart? Part);

    private readonly record struct Entry(PartKey Part, NewLink Link);
}
