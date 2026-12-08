using System.Globalization;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>Finds the story a <see cref="StoryRef"/> names in a document. A caller that resolves the stories of many places uses a <see cref="StoryLookup"/>: a note is found here by walking the notes.</summary>
internal static class StoryResolver
{
    private const string EndnotePrefix = "endnote:";

    public static Story? TryStory(WordDocument document, StoryRef story) => story.Kind switch
    {
        StoryKind.Body => document.Body,
        StoryKind.HeaderFooter => story.Key is not null && document.HeadersFooters.TryGetValue(story.Key, out var part) ? part.Content : null,
        StoryKind.Note => TryNoteId(story, out var endnote, out var noteId) ? (endnote ? document.Endnotes : document.Footnotes)?.Find(noteId)?.Content : null,
        StoryKind.Comment => int.TryParse(story.Key, out var commentId) ? document.Comments?.Find(commentId)?.Content : null,
        _ => null,
    };

    public static IList<Block>? TryBlocks(WordDocument document, StoryRef story) => TryStory(document, story)?.Blocks;

    /// <summary>The part and id a note story names (<c>"5"</c> a footnote, <c>"endnote:5"</c> an endnote); false when the key is no id.</summary>
    internal static bool TryNoteId(StoryRef story, out bool endnote, out int id)
    {
        id = 0;
        endnote = story.Key?.StartsWith(EndnotePrefix, StringComparison.Ordinal) == true;
        return story.Key is { } key && int.TryParse(key.AsSpan(endnote ? EndnotePrefix.Length : 0), NumberStyles.Integer, CultureInfo.CurrentCulture, out id);
    }
}

/// <summary>
/// <see cref="StoryResolver.TryBlocks"/> for one operation that resolves many places: the notes are listed by id on the first question about a note, so a place costs the same however many notes the document has. It holds
/// the notes as they were then: make one for each operation, undo or redo, and keep none across a change of the notes.
/// </summary>
internal sealed class StoryLookup(WordDocument document)
{
    private Dictionary<int, Note>? _footnotes;
    private Dictionary<int, Note>? _endnotes;

    public IList<Block>? TryBlocks(StoryRef story)
    {
        if (story.Kind != StoryKind.Note)
        {
            return StoryResolver.TryBlocks(document, story);
        }

        if (!StoryResolver.TryNoteId(story, out var endnote, out var id))
        {
            return null;
        }

        var notes = endnote ? _endnotes ??= ById(document.Endnotes) : _footnotes ??= ById(document.Footnotes);
        return notes.TryGetValue(id, out var note) ? note.Content.Blocks : null;
    }

    /// <summary>The notes of a part by id, the first of an id as <see cref="NoteCollection.Find"/> answers; empty for no part.</summary>
    public static Dictionary<int, Note> ById(NoteCollection? notes)
    {
        var byId = new Dictionary<int, Note>(notes?.Notes.Count ?? 0);
        if (notes is not null)
        {
            foreach (var note in notes.Notes)
            {
                byId.TryAdd(note.Id, note);
            }
        }

        return byId;
    }
}
