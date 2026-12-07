using System.Globalization;
using System.Text;
using Raffica.Write;
using Raffica.Write.Model;
using Raffica.Write.Viewing;
using Xunit;

namespace Raffica.WriteApp.Tests.Viewing;

/// <summary>What a screen reader is told after a caret move (milestone 4.8, Task 8): the pure describer over the paragraph projection.</summary>
public sealed class CaretAnnouncerTests
{
    private static readonly string[] s_keys =
    [
        "AnnounceSpace", "AnnounceTab", "AnnounceLineBreak", "AnnounceParagraphEnd", "AnnounceObject", "AnnounceBlank", "AnnounceSelectedFormat", "AnnounceUnselectedFormat",
    ];

    // A paragraph whose text is the given string; a tab and a line break become their own content, a hidden run is marked by the test host.
    private static ParagraphProjection Projection(string text, IProjectionHost? host = null, params (int Start, int Length)[] hidden)
    {
        var paragraph = new Paragraph();
        var run = new Run();
        var builder = new StringBuilder();
        void Flush()
        {
            if (builder.Length > 0)
            {
                run.Content.Add(new TextContent(builder.ToString()));
                builder.Clear();
            }
        }

        foreach (var c in text)
        {
            switch (c)
            {
                case '\t':
                    Flush();
                    run.Content.Add(new TabContent());
                    break;
                case '\n':
                    Flush();
                    run.Content.Add(new BreakContent(BreakKind.TextWrapping));
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        Flush();
        paragraph.Inlines.Add(run);
        return ParagraphProjection.Build(paragraph, host ?? ProjectionHost.Plain);
    }

    [Fact]
    public void ArrowRightAnnouncesTheCharacterPassed()
    {
        var text = Projection("hello");
        Assert.Equal("e", CaretAnnouncer.Describe(MoveKind.Character, text, 1, text, 2, selecting: false));

        // Left passes the character before the caret.
        Assert.Equal("e", CaretAnnouncer.Describe(MoveKind.Character, text, 2, text, 1, selecting: false));
    }

    [Fact]
    public void ASpaceATabAndALineBreakAreSpokenByName()
    {
        var text = Projection("a b\tc\nd");
        Assert.Equal(WriteStrings.AnnounceSpace, CaretAnnouncer.Describe(MoveKind.Character, text, 1, text, 2, selecting: false));
        Assert.Equal(WriteStrings.AnnounceTab, CaretAnnouncer.Describe(MoveKind.Character, text, 3, text, 4, selecting: false));
        Assert.Equal(WriteStrings.AnnounceLineBreak, CaretAnnouncer.Describe(MoveKind.Character, text, 5, text, 6, selecting: false));
    }

    [Fact]
    public void CtrlRightAnnouncesTheWord()
    {
        var text = Projection("alpha beta gamma");
        Assert.Equal("alpha", CaretAnnouncer.Describe(MoveKind.Word, text, 0, text, 6, selecting: false));
        Assert.Equal("beta", CaretAnnouncer.Describe(MoveKind.Word, text, 6, text, 11, selecting: false));

        // Left over a word says that word too.
        Assert.Equal("beta", CaretAnnouncer.Describe(MoveKind.Word, text, 11, text, 6, selecting: false));
    }

    [Fact]
    public void DownAnnouncesTheNewLine()
    {
        var text = Projection("first line second line");

        // The line of the new position, as the layout drew it (11 to 22), not the whole paragraph.
        Assert.Equal("second line", CaretAnnouncer.Describe(MoveKind.Line, text, 3, text, 14, selecting: false, line: (11, 22)));

        // Into another paragraph: the line of it.
        var next = Projection("Next paragraph");
        Assert.Equal("Next paragraph", CaretAnnouncer.Describe(MoveKind.Line, text, 3, next, 3, selecting: false, line: (0, 14)));

        // An empty line is "blank".
        var empty = Projection(string.Empty);
        Assert.Equal(WriteStrings.AnnounceBlank, CaretAnnouncer.Describe(MoveKind.Line, text, 3, empty, 0, selecting: false, line: (0, 0)));
    }

    [Fact]
    public void ShiftRightAnnouncesSelectedWithTheText()
    {
        var text = Projection("hello");
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceSelectedFormat, "l"), CaretAnnouncer.Describe(MoveKind.Character, text, 2, text, 3, selecting: true));

        var words = Projection("alpha beta gamma");
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceSelectedFormat, "alpha"), CaretAnnouncer.Describe(MoveKind.Word, words, 0, words, 6, selecting: true));

        // A selection that gets shorter says so.
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceUnselectedFormat, "l"), CaretAnnouncer.Describe(MoveKind.Character, text, 3, text, 2, selecting: false, unselecting: true));

        // A space that is selected is named, not spoken as nothing.
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceSelectedFormat, WriteStrings.AnnounceSpace), CaretAnnouncer.Describe(MoveKind.Character, words, 5, words, 6, selecting: true));
    }

    [Fact]
    public void ASelectionLongerThanTheCapIsCut()
    {
        var long600 = Projection(new string('a', 600));
        var said = CaretAnnouncer.Describe(MoveKind.Line, long600, 0, long600, 600, selecting: true);
        Assert.NotNull(said);
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceSelectedFormat, new string('a', 500)), said);

        // The cut never splits a surrogate pair.
        var pairs = Projection(string.Concat(Enumerable.Repeat("\U0001F600", 300)));
        var cut = CaretAnnouncer.Describe(MoveKind.Line, pairs, 0, pairs, 600, selecting: true)!;
        var spoken = cut[(WriteStrings.AnnounceSelectedFormat.IndexOf("{0}", StringComparison.Ordinal))..];
        Assert.True(spoken.Length <= 500);
        Assert.False(char.IsHighSurrogate(spoken[^1]));
        Assert.Equal(0, spoken.Length % 2);

        // A paragraph read whole is cut too.
        Assert.Equal(500, CaretAnnouncer.Describe(MoveKind.Paragraph, long600, 5, long600, 0, selecting: false)!.Length);
    }

    [Fact]
    public void TheEndOfAParagraphIsAnnouncedAsTheParagraphEnd()
    {
        var first = Projection("abc");
        var second = Projection("def");

        // Right at the end of a paragraph passes the paragraph end; so does Left at the start of the next one.
        Assert.Equal(WriteStrings.AnnounceParagraphEnd, CaretAnnouncer.Describe(MoveKind.Character, first, 3, second, 0, selecting: false));
        Assert.Equal(WriteStrings.AnnounceParagraphEnd, CaretAnnouncer.Describe(MoveKind.Character, second, 0, first, 3, selecting: false));

        // A selection that crosses it says so with the same name.
        Assert.Equal(WriteStrings.Fill(WriteStrings.AnnounceSelectedFormat, WriteStrings.AnnounceParagraphEnd), CaretAnnouncer.Describe(MoveKind.Character, first, 3, second, 0, selecting: true));
    }

    [Fact]
    public void AMoveParagraphOrDocumentAnnouncesTheParagraphReached()
    {
        var first = Projection("abc");
        var second = Projection("Second paragraph");
        Assert.Equal("Second paragraph", CaretAnnouncer.Describe(MoveKind.Paragraph, first, 1, second, 0, selecting: false));
        Assert.Equal("abc", CaretAnnouncer.Describe(MoveKind.Document, second, 4, first, 0, selecting: false));
        Assert.Equal(WriteStrings.AnnounceBlank, CaretAnnouncer.Describe(MoveKind.Paragraph, first, 1, Projection(string.Empty), 0, selecting: false));
    }

    [Fact]
    public void NothingMovedMeansNothingToSay()
    {
        var text = Projection("hello");
        Assert.Null(CaretAnnouncer.Describe(MoveKind.Character, text, 2, text, 2, selecting: false));
        Assert.Null(CaretAnnouncer.Describe(MoveKind.Character, text, 2, text, 2, selecting: true));
    }

    [Fact]
    public void HiddenTextIsNotSpokenAndAnObjectIsNamed()
    {
        // The projection is the one text definition: the hidden words have no length, so the character after "ab" is the one after them.
        var paragraph = new Paragraph();
        var shown = new Run();
        shown.Content.Add(new TextContent("ab"));
        var hiddenRun = new Run();
        hiddenRun.Content.Add(new TextContent("SECRET"));
        var rest = new Run();
        rest.Content.Add(new TextContent("cd"));
        paragraph.Inlines.Add(shown);
        paragraph.Inlines.Add(hiddenRun);
        paragraph.Inlines.Add(rest);
        var projection = ParagraphProjection.Build(paragraph, new HidingHost(hiddenRun));
        Assert.Equal("abcd", projection.Text);
        Assert.Equal("c", CaretAnnouncer.Describe(MoveKind.Character, projection, 2, projection, 3, selecting: false));
        Assert.DoesNotContain("SECRET", CaretAnnouncer.Describe(MoveKind.Paragraph, projection, 4, projection, 0, selecting: false)!, StringComparison.Ordinal);

        var withObject = Projection("a" + ParagraphProjection.ObjectChar + "b");
        Assert.Equal(WriteStrings.AnnounceObject, CaretAnnouncer.Describe(MoveKind.Character, withObject, 1, withObject, 2, selecting: false));
    }

    [Fact]
    public void AnUnpairedSurrogateIsSpokenAsTheReplacementCharacter()
    {
        var text = Projection("ab\uD83Dcd\uDE00ef");
        var said = CaretAnnouncer.Describe(MoveKind.Paragraph, text, 3, text, 0, selecting: false)!;
        Assert.Equal("ab�cd�ef", said);

        // A valid pair stays, one lone surrogate on its own is the replacement character.
        var pair = Projection("a\U0001F600b");
        Assert.Equal("a\U0001F600b", CaretAnnouncer.Describe(MoveKind.Paragraph, pair, 2, pair, 0, selecting: false));
        var lone = Projection("x\uD83D");
        Assert.Equal("�", CaretAnnouncer.Describe(MoveKind.Character, lone, 1, lone, 2, selecting: false));
    }

    [Fact]
    public void TheStringsExistInBothLanguages()
    {
        var english = CultureInfo.GetCultureInfo("en");
        var german = CultureInfo.GetCultureInfo("de");
        foreach (var key in s_keys)
        {
            var en = WriteStrings.GetIn(key, english);
            var de = WriteStrings.GetIn(key, german);
            Assert.False(string.IsNullOrWhiteSpace(en), key);
            Assert.False(string.IsNullOrWhiteSpace(de), key);
            Assert.NotEqual(en, de);
        }

        // The two templates take the text in both languages.
        foreach (var culture in new[] { english, german })
        {
            Assert.Contains("{0}", WriteStrings.GetIn("AnnounceSelectedFormat", culture), StringComparison.Ordinal);
            Assert.Contains("{0}", WriteStrings.GetIn("AnnounceUnselectedFormat", culture), StringComparison.Ordinal);
        }
    }

    private sealed class HidingHost(Run hidden) : IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => ReferenceEquals(run, hidden);
    }
}
