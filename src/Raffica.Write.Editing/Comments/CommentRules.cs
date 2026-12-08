using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>The rules of the comment operations that need no editor: which stories take a comment, what the text may be and which word a caret without a selection comments.</summary>
internal static class CommentRules
{
    /// <summary>The refusal for a position in a story other than the body, or null for the body.</summary>
    public static CommentRefusal? ForStory(StoryRef story) => story.Kind switch
    {
        StoryKind.Body => null,
        StoryKind.HeaderFooter => CommentRefusal.InHeaderOrFooter,
        StoryKind.Note => CommentRefusal.InNote,
        _ => CommentRefusal.InComment,
    };

    /// <summary>True for a text that holds nothing but white space (or nothing) once what a comment cannot carry is taken out (control characters, what XML cannot hold): no comment, reply or new text is made of it.</summary>
    public static bool IsEmptyText(string? text) => text is null || TextBoundaries.Lines(text).All(string.IsNullOrWhiteSpace);

    /// <summary>A character of a word, as the comment on a caret takes it: letters, digits, the underscore and the marks that belong to a letter. A blank, punctuation and an object (a picture, a field result's unit) are not.</summary>
    public static bool IsWordCharacter(char c)
    {
        if (char.IsLetterOrDigit(c) || c == '_')
        {
            return true;
        }

        var category = char.GetUnicodeCategory(c);
        return category is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark;
    }

    /// <summary>
    /// The word a caret at <paramref name="offset"/> of <paramref name="text"/> comments, as Word takes it (<c>Docs/write-word-check.md</c>, "Comments"): the word the caret touches (at its start, inside it or at its end);
    /// else the last word before the caret. Null when the text has no word at or before the caret.
    /// </summary>
    public static (int Start, int End)? WordAt(string text, int offset)
    {
        ArgumentNullException.ThrowIfNull(text);
        offset = Math.Clamp(offset, 0, text.Length);
        bool Word(int i) => i >= 0 && i < text.Length && IsWordCharacter(text[i]);
        int anchor;
        if (Word(offset))
        {
            anchor = offset;
        }
        else if (Word(offset - 1))
        {
            anchor = offset - 1;
        }
        else
        {
            anchor = offset - 1;
            while (anchor >= 0 && !Word(anchor))
            {
                anchor--;
            }

            if (anchor < 0)
            {
                return null;
            }
        }

        var start = anchor;
        while (Word(start - 1))
        {
            start--;
        }

        var end = anchor + 1;
        while (Word(end))
        {
            end++;
        }

        return (start, end);
    }

    /// <summary>The last word of a text, or null.</summary>
    public static (int Start, int End)? LastWord(string text) => WordAt(text, text.Length);
}
