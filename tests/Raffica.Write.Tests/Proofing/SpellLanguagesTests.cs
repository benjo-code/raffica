using System.Globalization;
using Raffica.Write.Proofing;
using Xunit;

namespace Raffica.Write.Tests.Proofing;

public sealed class SpellLanguagesTests
{
    private static readonly CultureInfo s_en = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo s_de = CultureInfo.GetCultureInfo("de");

    private static readonly (string? Tag, string Ui, SpellDictionaryId? Expected)[] s_table =
    [
        ("en-GB", "en", SpellDictionaryId.EnglishGb),
        ("en-AU", "en", SpellDictionaryId.EnglishGb),
        ("en-NZ", "en", SpellDictionaryId.EnglishGb),
        ("en-IE", "en", SpellDictionaryId.EnglishGb),
        ("en-ZA", "en", SpellDictionaryId.EnglishGb),
        ("en-IN", "en", SpellDictionaryId.EnglishGb),
        ("EN-gb", "de", SpellDictionaryId.EnglishGb),
        ("en_GB", "de", SpellDictionaryId.EnglishGb),
        ("en-US", "de", SpellDictionaryId.EnglishUs),
        ("en-CA", "de", SpellDictionaryId.EnglishUs),
        ("en", "de", SpellDictionaryId.EnglishUs),
        ("de", "en", SpellDictionaryId.German),
        ("de-DE", "en", SpellDictionaryId.German),
        ("de-AT", "en", SpellDictionaryId.German),
        ("de-CH", "en", SpellDictionaryId.German),
        ("zxx", "en", null),
        ("fr-FR", "en", null),
        ("fr", "de", null),
        ("x", "en", null),
        ("-", "en", null),
        (null, "de", SpellDictionaryId.German),
        (null, "en", SpellDictionaryId.EnglishUs),
        (string.Empty, "de", SpellDictionaryId.German),
        ("  ", "en", SpellDictionaryId.EnglishUs),
        (null, "fr", null),
        (string.Empty, "", null),
        ("en-x-in", "de", SpellDictionaryId.EnglishUs),
        ("en-Latn-GB", "de", SpellDictionaryId.EnglishGb),
        ("en-Latn-x-gb", "de", SpellDictionaryId.EnglishUs),
    ];

    [Fact]
    public void TheMappingFollowsTheDesign()
    {
        foreach (var (tag, ui, expected) in s_table)
        {
            Assert.True(expected == SpellLanguages.For(tag, CultureInfo.GetCultureInfo(ui)), $"tag '{tag}', ui '{ui}'");
        }
    }

    [Fact]
    public void ABritishUiLanguageWithNoRunLanguageIsBritish()
    {
        Assert.Equal(SpellDictionaryId.EnglishGb, SpellLanguages.For(null, CultureInfo.GetCultureInfo("en-GB")));
        Assert.Equal(SpellDictionaryId.EnglishUs, SpellLanguages.For(null, s_en));
        Assert.Equal(SpellDictionaryId.German, SpellLanguages.For(null, s_de));
    }
}
