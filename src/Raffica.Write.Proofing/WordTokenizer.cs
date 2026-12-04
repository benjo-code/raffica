using System.Buffers;
using System.Globalization;
using System.Text;
using Raffica.Write.Model;

namespace Raffica.Write.Proofing;

/// <summary>A word to check: <paramref name="Start"/> and <paramref name="End"/> are projection offsets (half-open, soft hyphens and zero-width characters inside included), <paramref name="Text"/> is the word for the lookup (NFC, no ignorable characters, one hyphen).</summary>
internal sealed record SpellWord(int Start, int End, string Text, string? Language);

/// <summary>
/// Finds the words a paragraph's visible text offers to the spell checker. Offsets are those of the <see cref="ParagraphProjection"/> (the layout's flat text).
/// <list type="bullet">
/// <item>Only text pieces are read. A tab, a break, a picture, a reference and every field result (the projection makes them atomic pieces) end a word; a word is never assembled over them.</item>
/// <item>Neighbouring text pieces of the same effective language are one stretch of text, so a word split over runs is one word; a change of language ends it.</item>
/// <item>A word that overlaps a run with <c>noProof</c> or has a piece with no length (hidden text) strictly inside it is skipped as a whole, never checked in part (hidden text at the edge of a word is not seen: the word is checked as it shows).</item>
/// <item>Skipped: a word with a digit or an underscore, an all-capital word of two or more letters, a word of one letter, a word longer than <see cref="SpellChecker.MaxWordLength"/>, a word with a letter outside the Latin script (the dictionaries cannot judge it), and every whitespace-separated chunk with <c>://</c>, <c>www.</c> or <c>@</c>.</item>
/// <item>An apostrophe (U+0027, U+2019, U+02BC) or a hyphen (U+002D, U+2010, U+2011) stays inside a word when a letter stands on both sides; at an edge or doubled it ends the word and is not part of it (<c>'quoted'</c> is <c>quoted</c>, <c>dogs'</c> is <c>dogs</c>). The hyphens of the lookup text are U+002D. <c>rock'n'roll</c> is one word and goes to the engine.</item>
/// <item>A soft hyphen and every other format character (zero-width space, joiners, direction marks) inside a word are in the range and not in the text; a combining mark stays with its letter. A lone surrogate, an emoji, a symbol and punctuation end a word. <c>iPhone</c> and <c>McDonald</c> are words.</item>
/// </list>
/// The scan is linear and allocates only for words that may be offered.
/// </summary>
internal static class WordTokenizer
{
    private const char TypographicApostrophe = (char)0x2019;
    private const int ModifierApostrophe = 0x02BC;

    private static readonly System.Xml.Linq.XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>The rule of the app's runner for <c>noProof</c>: the direct property of the run only (a style's is not read), and <c>w:val="0"</c> or <c>false</c> or <c>off</c> means not set.</summary>
    internal static bool IsNoProof(Run run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Properties.Get(W + "noProof") is not { } element)
        {
            return false;
        }

        var value = (string?)element.Attribute(W + "val");
        return value is null || value is "1" or "true" or "on";
    }

    public static IReadOnlyList<SpellWord> Words(ParagraphProjection projection, Func<Run, string?> languageOf, Func<Run, bool> noProof)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(languageOf);
        ArgumentNullException.ThrowIfNull(noProof);

        var text = projection.Text;
        var words = new List<SpellWord>();
        var poison = new List<(int Start, int End)>();
        var segStart = -1;
        var segEnd = -1;
        string? segLanguage = null;

        foreach (var piece in projection.Pieces)
        {
            if (piece.Length == 0)
            {
                // An empty text (a run with "") is nothing; hidden text and other pieces with no room cut the word.
                if (piece is not TextPiece { Content: TextContent { Text.Length: 0 } })
                {
                    poison.Add((piece.Start, piece.Start));
                }

                continue;
            }

            if (piece is not TextPiece)
            {
                Flush();
                continue;
            }

            var language = piece.Run is null ? null : languageOf(piece.Run);
            if (piece.Run is not null && noProof(piece.Run))
            {
                poison.Add((piece.Start, piece.End));
            }

            if (segStart >= 0 && piece.Start == segEnd && string.Equals(language, segLanguage, StringComparison.Ordinal))
            {
                segEnd = piece.End;
            }
            else
            {
                Flush();
                segStart = piece.Start;
                segEnd = piece.End;
                segLanguage = language;
            }
        }

        Flush();

        if (poison.Count == 0)
        {
            return words;
        }

        var kept = new List<SpellWord>(words.Count);
        var p = 0;
        foreach (var word in words)
        {
            while (p < poison.Count && poison[p].End <= word.Start)
            {
                p++;
            }

            if (p < poison.Count && poison[p].Start < word.End && (poison[p].End > poison[p].Start || poison[p].Start > word.Start))
            {
                continue;
            }

            kept.Add(word);
        }

        return kept;

        void Flush()
        {
            if (segStart >= 0)
            {
                ScanStretch(text, segStart, segEnd, segLanguage, words);
                segStart = -1;
            }
        }
    }

    private static void ScanStretch(string text, int from, int to, string? language, List<SpellWord> words)
    {
        var i = from;
        while (i < to)
        {
            while (i < to && char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            var chunkStart = i;
            while (i < to && !char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            if (i > chunkStart && !IsAddress(text.AsSpan(chunkStart, i - chunkStart)))
            {
                ScanChunk(text, chunkStart, i, language, words);
            }
        }
    }

    private static bool IsAddress(ReadOnlySpan<char> chunk) =>
        chunk.Contains('@') || chunk.Contains("://", StringComparison.Ordinal) || chunk.Contains("www.", StringComparison.OrdinalIgnoreCase);

    private static void ScanChunk(string text, int from, int to, string? language, List<SpellWord> words)
    {
        var word = new Pending();
        var i = from;
        while (i < to)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(i, to - i), out var rune, out var length) != OperationStatus.Done)
            {
                Emit(ref word, language, words);
                i++;
                continue;
            }

            var category = Rune.GetUnicodeCategory(rune);
            if (IsConnector(rune))
            {
                if (word is { Active: true, LastWasLetter: true } && NextIsLetter(text, i + length, to))
                {
                    word.Connector(rune, i + length);
                }
                else
                {
                    Emit(ref word, language, words);
                }
            }
            else if (Rune.IsLetter(rune))
            {
                word.Begin(i);
                word.Letter(rune, i + length, IsLatin(rune), Rune.IsUpper(rune));
            }
            else if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
            {
                if (word.Active)
                {
                    word.Mark(rune, i + length);
                }
            }
            else if (Rune.IsNumber(rune) || rune.Value == '_')
            {
                word.Begin(i);
                word.Digit(i + length);
            }
            else if (category == UnicodeCategory.Format)
            {
                // Inside a word it is in the range and not in the text; at an edge it is nothing.
            }
            else
            {
                Emit(ref word, language, words);
            }

            i += length;
        }

        Emit(ref word, language, words);
    }

    private static void Emit(ref Pending word, string? language, List<SpellWord> words)
    {
        if (word.Accepted && word.Build() is { } built)
        {
            words.Add(new SpellWord(word.Start, word.End, built, language));
        }

        word = new Pending();
    }

    private static bool IsConnector(Rune rune) => rune.Value is '\'' or TypographicApostrophe or '-' or 0x2010 or 0x2011 or ModifierApostrophe;

    private static bool NextIsLetter(string text, int index, int to)
    {
        while (index < to)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(index, to - index), out var rune, out var length) != OperationStatus.Done)
            {
                return false;
            }

            if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.Format)
            {
                return Rune.IsLetter(rune);
            }

            index += length;
        }

        return false;
    }

    // Latin, Latin-1, Latin Extended A and B, and Latin Extended Additional: what the shipped dictionaries can judge.
    private static bool IsLatin(Rune rune) => rune.Value < 0x250 || rune.Value is >= 0x1E00 and <= 0x1EFF;

    private struct Pending
    {
        private StringBuilder? _text;
        private int _kept;
        private int _letters;
        private bool _upper;
        private bool _foreign;
        private bool _digits;

        public bool Active { get; private set; }

        public bool LastWasLetter { get; private set; }

        public int Start { get; private set; }

        public int End { get; private set; }

        /// <summary>True when nothing so far rules the word out (the length is judged in <see cref="Build"/>).</summary>
        public readonly bool Accepted => Active && !_foreign && !_digits && _letters >= 2 && !_upper && _kept <= SpellChecker.MaxWordLength;

        public void Begin(int start)
        {
            if (!Active)
            {
                Active = true;
                Start = start;
                _upper = true;
            }
        }

        public void Letter(Rune rune, int end, bool latin, bool upper)
        {
            _letters++;
            _foreign |= !latin;
            _upper &= upper;
            LastWasLetter = true;
            Append(rune, end);
        }

        public void Mark(Rune rune, int end) => Append(rune, end);

        public void Digit(int end)
        {
            _digits = true;
            LastWasLetter = false;
            Extend(end);
        }

        public void Connector(Rune rune, int end)
        {
            LastWasLetter = false;
            Append(rune.Value is 0x2010 or 0x2011 ? new Rune('-') : rune.Value == ModifierApostrophe ? new Rune('\'') : rune, end);
        }

        // The text is built only while the word can still be offered: a pasted run of a million letters allocates nothing.
        public readonly string? Build() => _text?.ToString().Normalize(NormalizationForm.FormC);

        private void Append(Rune rune, int end)
        {
            Extend(end);
            if (_digits || _foreign || _kept > SpellChecker.MaxWordLength)
            {
                return;
            }

            _kept++;
            _text ??= new StringBuilder();
            _text.Append(rune.ToString());
        }

        private void Extend(int end) => End = end;
    }
}
