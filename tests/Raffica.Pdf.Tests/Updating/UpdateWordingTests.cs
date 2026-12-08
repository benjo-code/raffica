using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Raffica.Core.Distribution;
using Raffica.Core.Updates;
using Raffica.Distribution;
using Raffica.Distribution.Updating;
using Xunit;

namespace Raffica.Pdf.Tests.Updating;

public sealed class UpdateWordingTests
{
    private static readonly string[] Languages = ["en", "de"];

    // Whole words only. The update UI says what was checked (signature, size, SHA-256), never that an update is "safe".
    private static readonly Regex Overpromise = new(
        @"\b(safe|safely|safer|secure|secured|securely|guaranteed|guarantee|trusted|trustworthy|risk-free|virus-free"
        + @"|sicher|sichere|sicheres|sicherer|sicherlich|sicherheit|garantiert|garantie|vertrauenswürdig|risikofrei|virenfrei)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static IEnumerable<string> Failures() => typeof(UpdateFailure)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f is { IsLiteral: true, IsInitOnly: false } && f.FieldType == typeof(string))
        .Select(f => (string)f.GetRawConstantValue()!);

    [Fact]
    public void EveryUpdateFailureHasWordingInBothLanguages()
    {
        var codes = Failures().ToList();

        // Core has eight codes today; the test fails when one is added without wording (KeyOf throws for a code it does not know).
        Assert.True(codes.Count >= 8, codes.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var code in codes)
        {
            var texts = Languages.Select(language => UpdateWording.ForFailure(code, CultureInfo.GetCultureInfo(language))).ToList();
            Assert.All(texts, text => Assert.False(string.IsNullOrWhiteSpace(text), code));
            Assert.NotEqual(texts[0], texts[1]);
            Assert.All(texts, text => Assert.DoesNotContain(code, text, StringComparison.OrdinalIgnoreCase));
            Assert.All(texts, text => Assert.DoesNotContain("{", text, StringComparison.Ordinal));
        }

        // A code nobody worded is refused loudly, not shown as its raw text.
        Assert.Throws<ArgumentOutOfRangeException>(() => UpdateWording.ForFailure("a-new-failure", DistributionStrings.Culture));
    }

    [Fact]
    public void TheRejectedSentenceDoesNotBlameTheSignatureAlone()
    {
        // "Rejected" is also a malformed, unsupported or unsafe-named manifest after a good signature: the sentence says what happened, not which check.
        foreach (var language in Languages)
        {
            var text = UpdateWording.ForFailure(UpdateFailure.Rejected, CultureInfo.GetCultureInfo(language));
            Assert.DoesNotContain("signature", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("signatur", text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(language == "en" ? "not accepted" : "nicht akzeptiert", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ThePhraseOfTheApplierWinsOverTheSentenceOfTheCode()
    {
        var failed = new UpdateState(UpdateStage.Failed, new UpdateVersion(0, 2, 0), null, 0, UpdateFailure.InstallFailed);

        Assert.Equal("In the words of the applier.", UpdateWording.ForFailure(failed, "In the words of the applier."));
        Assert.Equal(UpdateWording.ForFailure(UpdateFailure.InstallFailed, DistributionStrings.Culture), UpdateWording.ForFailure(failed, null));
        Assert.Equal(UpdateWording.ForFailure(UpdateFailure.InstallFailed, DistributionStrings.Culture), UpdateWording.ForFailure(failed, "  "));
    }

    [Fact]
    public void NoUiTextOverpromisesUpdates()
    {
        // Found by name, so a new update string is covered without a list to keep: the shared texts and what the PDF app itself says about updates.
        string[] prefixes = ["Update", "CmdCheckForUpdates"];
        var keys = new[] { typeof(DistributionStrings), typeof(PdfStrings) }
            .SelectMany(table => table.GetProperties()
                .Where(p => p.PropertyType == typeof(string) && prefixes.Any(prefix => p.Name.StartsWith(prefix, StringComparison.Ordinal)))
                .Select(p => (Table: table, p.Name)))
            .ToList();
        Assert.True(keys.Count >= 28, keys.Count.ToString(CultureInfo.InvariantCulture));
        Assert.Contains(keys, k => k.Table == typeof(PdfStrings));
        foreach (var language in Languages)
        {
            var info = CultureInfo.GetCultureInfo(language);
            foreach (var (table, key) in keys)
            {
                var text = table == typeof(PdfStrings) ? PdfStrings.GetIn(key, info) : DistributionStrings.GetIn(key, info);
                Assert.False(string.IsNullOrWhiteSpace(text), $"{key} in {language}");
                Assert.False(Overpromise.IsMatch(text), $"{key} in {language}: {text}");
            }
        }

        // The pattern flags the claims and lets the honest wording through.
        Assert.Matches(Overpromise, "This update is safe.");
        Assert.Matches(Overpromise, "Sicher aktualisieren");
        Assert.DoesNotMatch(Overpromise, DistributionStrings.GetIn("UpdateCheckedNote", CultureInfo.GetCultureInfo("en")));

        // The offer says what is checked.
        var note = DistributionStrings.GetIn("UpdateCheckedNote", CultureInfo.GetCultureInfo("en"));
        Assert.Contains("signature", note, StringComparison.Ordinal);
        Assert.Contains("SHA-256", note, StringComparison.Ordinal);
        Assert.Contains("size", note, StringComparison.Ordinal);
    }

    // The texts moved into the shared library take the app's name as a value; with Raffica PDF filled in they read as they did in the PDF app.
    [Theory]
    [InlineData("en", "UpdateMessageFormat", "Raffica PDF 0.2.0 is available. You have version 0.1.0.")]
    [InlineData("de", "UpdateMessageFormat", "Raffica PDF 0.2.0 ist verfügbar. Sie verwenden Version 0.1.0.")]
    [InlineData("en", "UpdateProgressTitle", "Updating Raffica PDF")]
    [InlineData("de", "UpdateProgressTitle", "Raffica PDF wird aktualisiert")]
    [InlineData("en", "UpdateUpToDateFormat", "Raffica PDF is up to date (version 0.2.0).")]
    [InlineData("de", "UpdateUpToDateFormat", "Raffica PDF ist auf dem neuesten Stand (Version 0.2.0).")]
    [InlineData("en", "UpdateButtonNameFormat", "Update available: Raffica PDF 0.2.0")]
    [InlineData("de", "UpdateButtonNameFormat", "Update verfügbar: Raffica PDF 0.2.0")]
    public void TheTextsThatNameTheAppReadAsBefore(string language, string key, string expected)
    {
        var template = DistributionStrings.GetIn(key, CultureInfo.GetCultureInfo(language));
        var name = SuiteApp.Pdf.ProductName;
        var text = key switch
        {
            "UpdateMessageFormat" => DistributionStrings.Fill(template, name, "0.2.0", "0.1.0"),
            "UpdateProgressTitle" => DistributionStrings.Fill(template, name),
            _ => DistributionStrings.Fill(template, name, "0.2.0"),
        };

        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData("en", "Move Raffica PDF to the Applications folder")]
    [InlineData("de", "Verschieben Sie Raffica PDF in den Ordner")]
    public void TheMoveInstructionNamesTheApp(string language, string expected) =>
        Assert.Contains(expected, UpdateWording.ForApplier(SuiteApp.Pdf, UpdateApplyProblem.RunsFromDownload, CultureInfo.GetCultureInfo(language)), StringComparison.Ordinal);
}
