using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using Raffica.Distribution;
using Xunit;

namespace Raffica.Pdf.Tests;

public sealed class TranslationTests
{
    private static string[] Keys(string language, string project = "Raffica.Pdf") =>
        XDocument.Load(RepoPaths.Combine("src", project, "Resources", $"Strings.{language}.resx"))
            .Root!.Elements("data")
            .Select(d => (string)d.Attribute("name")!)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static List<PropertyInfo> TextProperties(Type table) =>
        table.GetProperties(BindingFlags.Public | BindingFlags.Static).Where(p => p.PropertyType == typeof(string)).ToList();

    [Fact]
    public void BothLanguagesHaveTheSameKeys()
    {
        var english = Keys("en");
        Assert.NotEmpty(english);
        Assert.Equal(english, Keys("de"));
        Assert.Equal(english.Length, english.Distinct().Count());
    }

    [Fact]
    public void EveryKeyHasATypedPropertyThatResolves()
    {
        var properties = TextProperties(typeof(PdfStrings));
        Assert.Equal(Keys("en"), properties.Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.All(properties, p => Assert.False(string.IsNullOrWhiteSpace((string?)p.GetValue(null))));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    public void EverySharedKeyHasATypedPropertyThatResolves(string language)
    {
        var keys = Keys(language, "Raffica.Distribution");
        Assert.NotEmpty(keys);
        var properties = TextProperties(typeof(DistributionStrings));
        Assert.Equal(keys, properties.Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());
        DistributionStrings.Culture = CultureInfo.GetCultureInfo(language);
        Assert.All(properties, p => Assert.False(string.IsNullOrWhiteSpace((string?)p.GetValue(null))));
    }

    [Fact]
    public void AMissingKeyThrows() => Assert.Throws<InvalidOperationException>(() => PdfStrings.Get("NoSuchKey"));
}
