using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Raffica.TestSupport;
using Raffica.Write.Proofing;
using Raffica.Write.Tests.Editing;
using Xunit;

namespace Raffica.Write.Tests.Proofing;

/// <summary>Runs alone: the opened-streams probe is process-wide, so no other test class may open a dictionary at the same time (<see cref="WallClockGroup"/>).</summary>
[Collection(WallClockGroup.Name)]
public sealed partial class SpellDictionariesTests
{
    private static readonly SpellDictionaryId[] s_all = [SpellDictionaryId.EnglishUs, SpellDictionaryId.EnglishGb, SpellDictionaryId.German];
    private static readonly string[] s_allowedReferences = ["Raffica.Write.Model", "Raffica.Core"];

    private static string StemOf(SpellDictionaryId id) => id switch
    {
        SpellDictionaryId.EnglishUs => "en_US",
        SpellDictionaryId.EnglishGb => "en_GB",
        _ => "de_DE_frami",
    };

    // The table rows of third-party/dictionaries/README.md: | `file` | ... | `sha-256` |
    [GeneratedRegex(@"^\|\s*`(?<file>[^`]+)`\s*\|.*\|\s*`(?<hash>[0-9a-f]{64})`\s*\|\s*$", RegexOptions.Multiline)]
    private static partial Regex ReadmeRow();

    [GeneratedRegex(@"<ProjectReference\s+Include=""(?<path>[^""]+)""")]
    private static partial Regex ProjectReference();

    private static string Hash(Stream stream)
    {
        using (stream)
        {
            return Convert.ToHexStringLower(SHA256.HashData(stream));
        }
    }

    [Fact]
    public void EveryDictionaryIsEmbeddedAndItsHashMatchesTheReadme()
    {
        var readme = File.ReadAllText(Path.Combine(TestData.Root, "third-party", "dictionaries", "README.md"));
        var rows = ReadmeRow().Matches(readme).ToDictionary(m => m.Groups["file"].Value, m => m.Groups["hash"].Value, StringComparer.Ordinal);
        var onDisk = Path.Combine(TestData.Root, "src", "Raffica.Write.Proofing", "Dictionaries");
        foreach (var id in s_all)
        {
            var stem = StemOf(id);
            Assert.True(rows.TryGetValue(stem + ".dic", out var dic), stem + ".dic is not in the README table");
            Assert.True(rows.TryGetValue(stem + ".aff", out var aff), stem + ".aff is not in the README table");
            Assert.Equal(dic, Hash(SpellDictionaries.OpenDic(id)));
            Assert.Equal(aff, Hash(SpellDictionaries.OpenAff(id)));
            // The file in the source tree is the embedded file.
            Assert.Equal(dic, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(onDisk, stem + ".dic")))));
            Assert.Equal(aff, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(onDisk, stem + ".aff")))));
        }
    }

    [Fact]
    public void EveryDictionaryHasAnEnglishDisplayName()
    {
        Assert.Equal("English (United States)", SpellDictionaries.DisplayName(SpellDictionaryId.EnglishUs));
        Assert.Equal("English (United Kingdom)", SpellDictionaries.DisplayName(SpellDictionaryId.EnglishGb));
        Assert.Equal("German", SpellDictionaries.DisplayName(SpellDictionaryId.German));
        Assert.Throws<ArgumentOutOfRangeException>(() => SpellDictionaries.OpenDic((SpellDictionaryId)99));
    }

    [Fact]
    public void NothingIsLoadedBeforeTheFirstOpen()
    {
        // Naming the dictionaries and their display names opens no stream; each open counts exactly one.
        var before = SpellDictionaries.StreamsOpened;
        _ = SpellDictionaries.DisplayName(SpellDictionaryId.German);
        _ = SpellDictionaryId.EnglishUs.ToString();
        Assert.Equal(before, SpellDictionaries.StreamsOpened);
        using (SpellDictionaries.OpenDic(SpellDictionaryId.EnglishUs))
        {
            Assert.Equal(before + 1, SpellDictionaries.StreamsOpened);
        }

        using (SpellDictionaries.OpenAff(SpellDictionaryId.EnglishUs))
        {
            Assert.Equal(before + 2, SpellDictionaries.StreamsOpened);
        }
    }

    [Fact]
    public void TheProofingProjectReferencesOnlyModelAndCore()
    {
        var assembly = typeof(SpellDictionaries).Assembly;
        var refs = assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToArray();
        Assert.All(refs.Where(n => n.StartsWith("Raffica.", StringComparison.Ordinal)), n => Assert.Contains(n, s_allowedReferences));
        Assert.DoesNotContain(refs, n => n.StartsWith("Avalonia", StringComparison.Ordinal));

        // The compiler drops a reference that nothing uses, so the project file is the guard that holds from the first day.
        var project = File.ReadAllText(Path.Combine(TestData.Root, "src", "Raffica.Write.Proofing", "Raffica.Write.Proofing.csproj"));
        var projectRefs = ProjectReference().Matches(project).Select(m => Path.GetFileNameWithoutExtension(m.Groups["path"].Value.Replace('\\', '/'))).ToArray();
        Assert.All(projectRefs, n => Assert.Contains(n, s_allowedReferences));
        Assert.Contains("WeCantSpell.Hunspell", project, StringComparison.Ordinal);
    }

    [Fact]
    public void NoOtherWriteLibraryReferencesProofing()
    {
        foreach (var name in new[] { "Raffica.Write.Model", "Raffica.Write.Docx", "Raffica.Write.Layout", "Raffica.Write.Editing" })
        {
            Assert.DoesNotContain(Assembly.Load(name).GetReferencedAssemblies(), a => a.Name == "Raffica.Write.Proofing");
            var project = File.ReadAllText(Path.Combine(TestData.Root, "src", name, name + ".csproj"));
            Assert.DoesNotContain("Raffica.Write.Proofing", project, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheLicenceRecordHasAnEntryPerDictionaryAndThePackage()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestData.Root, "third-party", "licenses.json")));
        var entries = doc.RootElement.GetProperty("entries").EnumerateArray().ToDictionary(e => e.GetProperty("id").GetString()!, e => e, StringComparer.Ordinal);
        foreach (var id in new[] { "Hunspell dictionary: American English (en_US)", "Hunspell dictionary: British English (en_GB)", "Hunspell dictionary: German (de_DE_frami)", "WeCantSpell.Hunspell" })
        {
            Assert.True(entries.TryGetValue(id, out var entry), id + " is not in licenses.json");
            Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("license").GetString()));
            Assert.True(File.Exists(Path.Combine(TestData.Root, entry.GetProperty("licenseFile").GetString()!)), id + ": licence file missing");
        }

        Assert.Equal("7.0.1", entries["WeCantSpell.Hunspell"].GetProperty("version").GetString());
        Assert.StartsWith("MPL-1.1 OR GPL-2.0-or-later OR LGPL-2.1-or-later", entries["WeCantSpell.Hunspell"].GetProperty("license").GetString(), StringComparison.Ordinal);
        var pinned = File.ReadAllText(Path.Combine(TestData.Root, "Directory.Packages.props"));
        Assert.Contains("<PackageVersion Include=\"WeCantSpell.Hunspell\" Version=\"7.0.1\" />", pinned, StringComparison.Ordinal);
    }
}
