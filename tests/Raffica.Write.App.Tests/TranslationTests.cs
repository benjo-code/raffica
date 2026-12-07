using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Raffica.WriteApp.Tests;

/// <summary>The strings of Write: the same keys in both languages, a typed property for each, and the wording rules of the other projects (<c>WordingStyleTests</c>, <c>GermanRegisterTests</c> of the PDF app).</summary>
public sealed class TranslationTests
{
    private static readonly Regex s_duForm = new(
        @"\b(du|dich|dir|dein\w*)\b|\b(wähle|gib|öffne|beende|verwirf|wende|lass|klicke|drücke|schließe|speichere|prüfe|versuche|gehe|starte|markiere|zeige)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex s_british = new(
        @"\b\w*(colour|centre|behaviour|favour|honour|labour|neighbour|licence|cancell|organis|recognis|metre|grey|catalogue|dialogue|artefact|analyse|judgement|whilst|programme|travell|labell|modell|initialis|customis|minimis|maximis|normalis|synchronis|serialis|summaris|utilis|visualis|finalis|authoris|categoris|optimis|realis|prioritis|sanitis|standardis|localis)\w*\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static List<(string Name, string Value)> Values(string language) =>
        [.. XDocument.Load(RepoPaths.Combine("src", "Raffica.Write", "Resources", $"Strings.{language}.resx"))
            .Root!.Elements("data")
            .Select(d => (Name: (string)d.Attribute("name")!, Value: (string?)d.Element("value") ?? string.Empty))];

    private static string[] Keys(string language) => [.. Values(language).Select(v => v.Name).Order(StringComparer.Ordinal)];

    [Fact]
    public void BothLanguagesHaveTheSameKeys()
    {
        var english = Keys("en");
        Assert.NotEmpty(english);
        Assert.Equal(english, Keys("de"));
        Assert.Equal(english.Length, english.Distinct().Count());
    }

    [Fact]
    public void EveryKeyHasATypedPropertyThatResolvesAndIsFilledInBothLanguages()
    {
        var properties = typeof(WriteStrings).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(p => p.PropertyType == typeof(string)).ToList();

        // The open error texts are reached through ForOpenError (one key per enum member, pinned by OpenErrorWordingTests), the save failures through ForSaveFailure and
        // ForSaveCheck (pinned by SaveWordingTests), the wording of the formatting pane's rows through FormattingRowWording (pinned by EveryKnownElementHasWordingInBothLanguages).
        var typed = properties.Select(p => p.Name)
            .Concat(Keys("en").Where(k => k.StartsWith("OpenError", StringComparison.Ordinal) || k.StartsWith("SaveFail", StringComparison.Ordinal) || k.StartsWith("FmtRow", StringComparison.Ordinal)))
            .Distinct().Order(StringComparer.Ordinal);
        Assert.Equal(Keys("en"), typed.ToArray());
        Assert.All(properties, p => Assert.False(string.IsNullOrWhiteSpace((string?)p.GetValue(null))));
        Assert.All(Values("de"), v => Assert.False(string.IsNullOrWhiteSpace(v.Value), v.Name));
    }

    [Fact]
    public void AMissingKeyThrows() => Assert.Throws<InvalidOperationException>(() => WriteStrings.Get("NoSuchKey"));

    [Fact]
    public void GermanUsesSieAndNeverDu()
    {
        var hits = Values("de").Where(v => s_duForm.IsMatch(v.Value)).Select(v => $"{v.Name}: {v.Value}").ToList();
        Assert.True(hits.Count == 0, "German texts in the du form (use Sie):" + Environment.NewLine + string.Join(Environment.NewLine, hits));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    public void TheEllipsisIsOneCharacterDirectlyAfterTheWord(string language)
    {
        var hits = Values(language).Where(v => Regex.IsMatch(v.Value, @"\s…|\.\.\.")).Select(v => v.Name).ToList();
        Assert.True(hits.Count == 0, "The ellipsis is \"…\" (U+2026) directly after the word: " + string.Join(", ", hits));
    }

    [Fact]
    public void EnglishUsesUsSpellingAndStraightQuotes()
    {
        Assert.DoesNotContain(Values("en"), v => s_british.IsMatch(v.Value));
        Assert.DoesNotContain(Values("en"), v => Regex.IsMatch(v.Value, "[„“”‚‘’]"));
    }

    [Fact]
    public void GermanQuotesAreLowHighAndInfinitiveClausesHaveACommaBefore()
    {
        // As the PDF app's WordingStyleTests: no straight quote, every opening mark closed, and none of the English closing or single marks in a German text.
        Assert.DoesNotContain(Values("de"), v => v.Value.Contains('"', StringComparison.Ordinal) || v.Value.Count(c => c == '„') != v.Value.Count(c => c == '“') || Regex.IsMatch(v.Value, "[”‚‘’]"));
        Assert.DoesNotContain(Values("de"), v => Regex.IsMatch(v.Value, @"\w (ohne|um|anstatt|statt) zu\b"));
    }

    // The term table of the German pass (milestone 4.8, Task 9): one German word for each thing the UI names, the variants that were found in the file next to it. A row is the concept, the word the UI uses and a pattern for the
    // words it must not use (a deliberately narrow list: a word is here because a text of the file once used it). Add a row when a new text brings a second word for a thing that already has one.
    private static readonly (string Concept, string Term, string Forbidden)[] s_terms =
    [
        ("caret (Word: Einfügemarke)", "Einfügemarke", @"Schreibmarke|\bCursor\b|Textcursor"),
        ("section break", "Abschnittswechsel", @"Abschnittsumbruch|Abschnittsumbrüche|Abschnittsmarkierung"),
        ("page number", "Seitenzahl", @"Seitennummer(?!ier)"),
        ("page setup", "Seiteneinrichtung", @"Seitenaufbau|Seitenlayout"),
        ("links of the ribbon", "Links", @"Verknüpfung"),
        ("bookmark", "Textmarke", @"Lesezeichen|Sprungmarke"),
        ("comment", "Kommentar", @"Bemerkung|Notiz|Randnotiz"),
        ("tracked changes", "Änderungsverfolgung", @"Nachverfolgung|Änderungen nachverfolgen|Änderungen verfolgen|Überarbeitungsmodus|Revisionen?\b"),
        ("footnote", "Fußnote", @"Fussnote|Fußnotiz|Fuß-Note"),
        ("table of contents", "Inhaltsverzeichnis", @"Inhaltsübersicht|Inhaltsangabe"),
        ("header and footer", "Kopfzeile", @"Kopftext|Fußtext|Seitenkopf|Seitenfuß"),
        ("paragraph and character style", "Formatvorlage", @"Absatzvorlage|Zeichenvorlage|\bStile?\b|Stilvorlage"),
        ("content control", "Inhaltssteuerelement", @"Inhaltskontrolle|Inhaltsfeld"),
        ("heading", "Überschrift", @"Titelzeile|Kapitelüberschrift"),
    ];

    // The one place where the word "Tab" is the document tab; a ribbon tab is a "Registerkarte" (the Layout tab, the Table tab).
    private static readonly string[] s_documentTabKeys = ["MenuCloseTab", "DescNew", "CmdCloseTab", "SaveFailOpenElsewhere"];

    [Fact]
    public void GermanTermsAreUsedConsistently()
    {
        var german = Values("de");
        var problems = new List<string>();
        foreach (var (concept, term, forbidden) in s_terms)
        {
            Assert.True(german.Any(v => v.Value.Contains(term, StringComparison.Ordinal)), $"no German text uses the term of the table for {concept}: {term}");
            var pattern = new Regex(forbidden, RegexOptions.CultureInvariant);
            problems.AddRange(german.Where(v => pattern.IsMatch(v.Value)).Select(v => $"{concept}: {v.Name}: {v.Value}"));
        }

        // A ribbon tab is a "Registerkarte" and only a document tab is a "Tab".
        var tab = new Regex(@"\bTab\b", RegexOptions.CultureInvariant);
        problems.AddRange(german.Where(v => tab.IsMatch(v.Value) && !s_documentTabKeys.Contains(v.Name)).Select(v => $"Registerkarte, not Tab: {v.Name}: {v.Value}"));

        Assert.True(problems.Count == 0, "German texts that use another word than the term table (Docs/DECISIONS.md, \"Raffica Write: the German wording pass (M4.8)\"):" + Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void ThePaneRowAndTheCommandOfOneThingHaveOneGermanName()
    {
        // The formatting pane lists what the ribbon sets, so a row and its command carry the same name; so do the section list and the commands of the Layout tab.
        string De(string key) => Values("de").Single(v => v.Name == key).Value;
        Assert.Equal(De("CmdFormatKeepNext"), De("FmtRowPKeepNext"));
        Assert.Equal(De("CmdFormatKeepLines"), De("FmtRowPKeepLines"));
        Assert.Equal(De("CmdFormatPageBreakBefore"), De("FmtRowPPageBreakBefore"));
        Assert.Equal(De("CmdFormatWidowControl"), De("FmtRowPWidowControl"));
        Assert.Equal(De("CmdDifferentFirstPage"), De("SectionFirstPage"));
        Assert.Equal(De("CmdPageSetup"), De("GroupPageSetup"));
        Assert.Equal(De("FieldsBarDismiss"), De("TrackingBarDismiss"));
        Assert.Equal(De("FieldsBarDismiss"), De("RtlNoteDismiss"));
        Assert.Contains("Seiteneinrichtung", De("SectionChangePageSetup"), StringComparison.Ordinal);
    }

    [Fact]
    public void ATextHasNoSurroundingSpace()
    {
        foreach (var language in new[] { "en", "de" })
        {
            Assert.All(Values(language), v => Assert.Equal(v.Value.Trim(), v.Value));
        }
    }

    [Fact]
    public void TheSizeOfATableInTheGridNamesNoPluralNounBehindACountThatIsOftenOne()
    {
        // Found by the hosted live pass (German, Linux): the table grid said "Tabelle mit 1 Spalten und 1 Zeilen" for the first cell. The text takes the two counts and a plural noun
        // only where the count cannot be one; the size is a number pair.
        var german = Values("de").Single(v => v.Name == "TableGridName").Value;
        Assert.DoesNotMatch(@"\{[01]\}\s+(Spalten|Zeilen)", german);
        Assert.Contains("{0}", german, StringComparison.Ordinal);
        Assert.Contains("{1}", german, StringComparison.Ordinal);
    }
}
