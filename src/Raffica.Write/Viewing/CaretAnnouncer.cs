using System.Text;
using Raffica.Write.Layout;
using Raffica.Write.Model;

namespace Raffica.Write.Viewing;

/// <summary>What a caret move passed over, for the words a screen reader says.</summary>
internal enum MoveKind
{
    Character,
    Word,
    Line,
    Paragraph,
    Document,
}

/// <summary>
/// The words a screen reader says after the caret moved (milestone 4.8): pure, over the paragraph projection (the one text definition: hidden text has no length in it, and ghost text of a
/// tracked deletion is not in it), so what is said is what the user can reach with the caret. Nothing here reads the model or the layout; the caller says where the caret was and where it is.
/// </summary>
/// <remarks>
/// A move by one character says the character that was passed; a space, a tab, a line break, the end of a paragraph and an object (a picture, a note mark) are said by name (strings in both
/// languages). A move by a word says the word passed, a move by a line the line the caret is now on (its extent as the layout drew it), a move by a paragraph or to an edge of the document the
/// paragraph reached. A move that selects says "selected" with the text it added (one that takes text out of the selection says "unselected"). What is said is at most
/// <see cref="MaxLength"/> characters, cut where a surrogate pair would be split. A move that moved nothing says nothing (null).
/// </remarks>
internal static class CaretAnnouncer
{
    /// <summary>The most characters of a document's text that one announcement holds.</summary>
    internal const int MaxLength = 500;

    internal static MoveKind KindOf(CaretMove move) => move switch
    {
        CaretMove.WordLeft or CaretMove.WordRight => MoveKind.Word,
        CaretMove.LineStart or CaretMove.LineEnd or CaretMove.Up or CaretMove.Down or CaretMove.PageUp or CaretMove.PageDown => MoveKind.Line,
        CaretMove.ParagraphStart or CaretMove.ParagraphEnd => MoveKind.Paragraph,
        CaretMove.DocumentStart or CaretMove.DocumentEnd => MoveKind.Document,
        _ => MoveKind.Character,
    };

    /// <summary>
    /// The announcement for a move from <paramref name="offsetBefore"/> in <paramref name="before"/> to <paramref name="offsetAfter"/> in <paramref name="after"/> (the same object when the
    /// caret stayed in its paragraph), or null when there is nothing to say. <paramref name="selecting"/>: the move extended the selection; <paramref name="unselecting"/>: it made the selection
    /// shorter. <paramref name="line"/> is the extent of the line the caret is on now in <paramref name="after"/> (offsets of its text), used by a move by a line.
    /// </summary>
    internal static string? Describe(
        MoveKind kind,
        ParagraphProjection before,
        int offsetBefore,
        ParagraphProjection after,
        int offsetAfter,
        bool selecting,
        bool unselecting = false,
        (int Start, int End)? line = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var sameParagraph = ReferenceEquals(before, after);
        if (sameParagraph && offsetBefore == offsetAfter)
        {
            return null;
        }

        string? spoken;
        if (!sameParagraph && (kind == MoveKind.Character || selecting || unselecting))
        {
            // A character move or a selecting move across paragraphs passes the end of a paragraph.
            spoken = WriteStrings.AnnounceParagraphEnd;
        }
        else if (selecting || unselecting)
        {
            spoken = Words(Between(before, offsetBefore, offsetAfter), before, offsetBefore, offsetAfter);
        }
        else
        {
            spoken = kind switch
            {
                MoveKind.Character => Between(before, offsetBefore, offsetAfter),
                MoveKind.Word => sameParagraph ? Words(Between(before, offsetBefore, offsetAfter), before, offsetBefore, offsetAfter) : WordAt(after, offsetAfter),
                MoveKind.Line => LineOf(after, offsetAfter, line),
                _ => Whole(after),
            };
        }

        if (spoken is null)
        {
            return null;
        }

        if (selecting)
        {
            return WriteStrings.Fill(WriteStrings.AnnounceSelectedFormat, spoken);
        }

        return unselecting ? WriteStrings.Fill(WriteStrings.AnnounceUnselectedFormat, spoken) : spoken;
    }

    // The text between two offsets of a paragraph, as it is spoken: one character by its name, more as text (cut to the cap).
    private static string? Between(ParagraphProjection text, int a, int b)
    {
        var (start, end) = (Math.Clamp(Math.Min(a, b), 0, text.Text.Length), Math.Clamp(Math.Max(a, b), 0, text.Text.Length));
        return start == end ? null : Speak(text.Text.AsSpan(start, end - start));
    }

    // A move by a word says the word, not the space after it; a space on its own (a move over spaces) is named.
    private static string? Words(string? passed, ParagraphProjection text, int a, int b)
    {
        if (passed is null)
        {
            return null;
        }

        var (start, end) = (Math.Clamp(Math.Min(a, b), 0, text.Text.Length), Math.Clamp(Math.Max(a, b), 0, text.Text.Length));
        var raw = text.Text.AsSpan(start, end - start).Trim();
        return raw.IsEmpty ? passed : Speak(raw);
    }

    // The word the caret stands in front of (or after, at the end of the paragraph).
    private static string? WordAt(ParagraphProjection text, int offset)
    {
        var all = text.Text;
        var at = Math.Clamp(offset, 0, all.Length);
        var (start, end) = (at, at);
        while (end < all.Length && !char.IsWhiteSpace(all[end]))
        {
            end++;
        }

        if (end == start)
        {
            while (start > 0 && !char.IsWhiteSpace(all[start - 1]))
            {
                start--;
            }
        }

        return start == end ? Blank() : Speak(all.AsSpan(start, end - start));
    }

    private static string? LineOf(ParagraphProjection text, int offset, (int Start, int End)? line)
    {
        if (line is not { } extent)
        {
            return Whole(text);
        }

        var all = text.Text;
        var start = Math.Clamp(extent.Start, 0, all.Length);
        var end = Math.Clamp(extent.End, start, all.Length);
        var spoken = all.AsSpan(start, end - start).Trim();
        return spoken.IsEmpty ? Blank() : Speak(spoken);
    }

    private static string? Whole(ParagraphProjection text) => text.Text.Length == 0 ? Blank() : Speak(text.Text);

    private static string Blank() => WriteStrings.AnnounceBlank;

    // Says a stretch of text: one character by its name when it has one, else the text with the characters that cannot be read replaced, cut to the cap.
    private static string? Speak(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return null;
        }

        if (text.Length == 1 && NameOf(text[0]) is { } name)
        {
            return name;
        }

        var builder = new StringBuilder(Math.Min(text.Length, MaxLength + 16));
        var count = 0;
        for (var i = 0; i < text.Length && count < MaxLength; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                if (count + 2 > MaxLength)
                {
                    break;
                }

                builder.Append(c).Append(text[++i]);
                count += 2;
                continue;
            }

            // A surrogate that has no partner would reach the reader's name string as an invalid character.
            var named = c == ParagraphProjection.ObjectChar ? WriteStrings.AnnounceObject : c is '\t' or '\n' ? " " : char.IsSurrogate(c) ? "�" : null;
            builder.Append(named ?? c.ToString());
            count++;
        }

        var result = builder.ToString();
        return string.IsNullOrWhiteSpace(result) ? WriteStrings.AnnounceSpace : result;
    }

    private static string? NameOf(char c) => c switch
    {
        ' ' or ' ' => WriteStrings.AnnounceSpace,
        '\t' => WriteStrings.AnnounceTab,
        '\n' => WriteStrings.AnnounceLineBreak,
        ParagraphProjection.ObjectChar => WriteStrings.AnnounceObject,
        _ => null,
    };
}
