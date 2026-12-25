using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Raffica.Sheets;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.SheetsApp.Tests;

/// <summary>The strings of Sheets: the same keys in both languages, a typed property for each, and the wording rules of the suite.</summary>
public sealed class TranslationTests
{
    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly Regex s_duForm = new(
        @"\b(du|dich|dir|dein\w*)\b|\b(wähle|gib|öffne|beende|verwirf|wende|lass|klicke|drücke|schließe|speichere|prüfe|versuche|gehe|starte|markiere|zeige)\b", IgnoreCase);

    private static readonly Regex s_british = new(
        @"\b\w*(colour|centre|behaviour|favour|honour|labour|neighbour|licence|cancell|organis|recognis|metre|grey|catalogue|dialogue|analyse|whilst|labell|modell|initialis|customis|normalis|serialis|summaris|utilis|visualis)\w*\b", IgnoreCase);

    private static List<(string Name, string Value)> Values(string language) =>
        [.. XDocument.Load(Path.Combine(TestData.Root, "src", "Raffica.Sheets", "Resources", $"Strings.{language}.resx"))
            .Root!.Elements("data")
            .Select(d => (Name: (string)d.Attribute("name")!, Value: (string?)d.Element("value") ?? string.Empty))];

    private static string[] Keys(string language) => [.. Values(language).Select(v => v.Name).Order(StringComparer.Ordinal)];

    [Fact]
    public void BothLanguagesHaveTheSameKeysAndATypedPropertyForEach()
    {
        var english = Keys("en");
        Assert.Equal(english, Keys("de"));
        Assert.Equal(english.Length, english.Distinct().Count());
        var properties = typeof(SheetsStrings).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(p => p.PropertyType == typeof(string)).ToList();
        Assert.Equal(english, properties.Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.All(properties, p => Assert.False(string.IsNullOrWhiteSpace((string?)p.GetValue(null))));
        Assert.Throws<InvalidOperationException>(() => SheetsStrings.Get("NoSuchKey"));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    public void TextsAreFilledTrimmedAndWriteTheEllipsisAsOneCharacter(string language)
    {
        Assert.All(Values(language), v =>
        {
            Assert.True(v.Value.Length > 0 && v.Value.Trim() == v.Value, v.Name);
            Assert.DoesNotMatch(@"\s…|\.\.\.", v.Value);
        });
    }

    [Fact]
    public void TheWordingFollowsTheRulesOfTheSuite()
    {
        Assert.DoesNotContain(Values("de"), v => s_duForm.IsMatch(v.Value));
        Assert.DoesNotContain(Values("de"), v => v.Value.Contains('"', StringComparison.Ordinal) || Regex.IsMatch(v.Value, @"[”‚‘’]|\w (ohne|um|anstatt|statt) zu\b"));
        Assert.DoesNotContain(Values("en"), v => s_british.IsMatch(v.Value) || Regex.IsMatch(v.Value, "[„“”‚‘’]"));
    }

    // The words the suite uses for a document tab and a sheet.
    [Fact]
    public void OneGermanWordForOneThing() =>
        Assert.DoesNotContain(Values("de"), v => Regex.IsMatch(v.Value, @"Tabellenblätter|Arbeitsblatt|\bReiter\b|\bDokument"));
}
