using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Headless.XUnit;
using Xunit;

namespace Raffica.Shell.Tests.Tokens;

/// <summary>
/// A colour key that code or AXAML looks up by name must exist: a renamed or removed token would otherwise leave a control
/// without its colour and no compiler would notice (B1 plan, review focus 1).
/// </summary>
public sealed partial class TokenKeyUseTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string[] Themes = ["Light", "Dark", "HighContrast"];

    [Fact]
    public void NoCodeLooksUpAKeyThatDoesNotExist()
    {
        var themes = Themes.Select(TokenKeys).ToList();
        var local = LocallyDefinedKeys();
        var runTime = ShellTheme.RunTimeKeys.ToHashSet(StringComparer.Ordinal);
        var failures = new List<string>();

        foreach (var (file, key) in Uses())
        {
            bool Defined(string k) =>
                runTime.Contains(k) || local.Contains(k) || themes.All(t => t.Contains(k));

            bool DefinedAsPrefix(string prefix) =>
                themes.All(t => t.Any(k => k.StartsWith(prefix, StringComparison.Ordinal)));

            var ok = key.EndsWith('.') ? DefinedAsPrefix(key) : Defined(key);
            if (!ok)
            {
                failures.Add($"{file}: {key}");
            }
        }

        Assert.Empty(failures.Distinct());
    }

    [Fact]
    public void TheScanFindsTheUsesItIsMeantToFind()
    {
        var uses = Uses().Select(u => u.Key).ToHashSet(StringComparer.Ordinal); // distinct keys

        // A DynamicResource in a control theme, a literal in code and a prefix that code completes.
        Assert.Contains("Raffica.Brush.Border.Control", uses);
        Assert.Contains("Raffica.Color.Ink.", uses);
        Assert.True(uses.Count > 30, uses.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [AvaloniaFact]
    public void EveryRunTimeKeyIsSetByTheTheme()
    {
        var app = Application.Current!;
        foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
        {
            foreach (var highContrast in new[] { false, true })
            {
                ShellTheme.Apply(app, mode, AppInk.Write, forceHighContrast: highContrast);
                foreach (var key in ShellTheme.RunTimeKeys)
                {
                    Assert.True(app.TryGetResource(key, app.ActualThemeVariant, out _), $"{key} ({mode}, high contrast {highContrast})");
                }
            }
        }

        ShellTheme.Apply(app, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
    }

    private static IEnumerable<(string File, string Key)> Uses()
    {
        var src = RepoPaths.Combine("src");
        foreach (var path in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories))
        {
            var ext = Path.GetExtension(path);
            if (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            var text = ext switch
            {
                ".axaml" or ".cs" => File.ReadAllText(path),
                _ => null,
            };
            if (text is null)
            {
                continue;
            }

            var pattern = ext == ".axaml" ? ResourceReference() : StringLiteral();
            foreach (Match m in pattern.Matches(text))
            {
                yield return (Path.GetRelativePath(src, path), m.Groups["key"].Value);
            }
        }
    }

    /// <summary>The Color and Brush keys of one theme dictionary, with their full names.</summary>
    private static HashSet<string> TokenKeys(string theme)
    {
        var colors = TokenFile.Load(theme).Keys.Select(k => "Raffica.Color." + k);
        var brushes = TokenFile.LoadBrushes(theme).Keys.Select(k => "Raffica.Brush." + k);
        return colors.Concat(brushes).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Colour keys an app or the gallery defines itself (not theme tokens), such as a brush of its own resources.</summary>
    private static HashSet<string> LocallyDefinedKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var src = RepoPaths.Combine("src");
        foreach (var path in Directory.EnumerateFiles(src, "*.axaml", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(path).StartsWith("Tokens", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var e in XDocument.Load(path).Descendants())
            {
                if ((string?)e.Attribute(X + "Key") is { } key && (key.StartsWith("Raffica.Brush.", StringComparison.Ordinal) || key.StartsWith("Raffica.Color.", StringComparison.Ordinal)))
                {
                    keys.Add(key);
                }
            }
        }

        return keys;
    }

    [GeneratedRegex(@"\{(?:DynamicResource|StaticResource)\s+(?<key>Raffica\.(?:Brush|Color)\.[A-Za-z0-9.]+)\}")]
    private static partial Regex ResourceReference();

    [GeneratedRegex(@"""(?<key>Raffica\.(?:Brush|Color)\.[A-Za-z0-9.]*)""")]
    private static partial Regex StringLiteral();
}
