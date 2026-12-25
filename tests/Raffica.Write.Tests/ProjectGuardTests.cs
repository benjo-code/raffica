using System.Reflection;
using Raffica.Write.Model;
using Xunit;

namespace Raffica.Write.Tests;

public sealed class ProjectGuardTests
{
    private static readonly Assembly s_model = typeof(OoxmlElement).Assembly;
    private static readonly Assembly s_docx = Assembly.Load("Raffica.Write.Docx");

    private static readonly Assembly s_layout = Assembly.Load("Raffica.Write.Layout");

    private static readonly Assembly s_fonts = Assembly.Load("Raffica.Fonts");

    private static readonly string[] s_allowedLayoutRafficaReferences = ["Raffica.Fonts", "Raffica.Write.Model"];
    private static readonly string[] s_expectedDocxReferences = ["Raffica.Core", "Raffica.Write.Model"];
    private static readonly string[] s_expectedDistributionReferences = ["Raffica.Core", "Raffica.Hosting", "Raffica.Shell"];
    private static readonly string[] s_projectFolders = ["src", "tests", "bench"];

    private static string[] References(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToArray();

    [Fact]
    public void ModelReferencesNoRafficaAssembly()
    {
        Assert.DoesNotContain(References(s_model), n => n.StartsWith("Raffica.", StringComparison.Ordinal) || n.StartsWith("Avalonia", StringComparison.Ordinal));
    }

    [Fact]
    public void DocxReferencesOnlyModelAndCore()
    {
        var refs = References(s_docx);
        var raffica = refs.Where(n => n.StartsWith("Raffica.", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(s_expectedDocxReferences, raffica);
        Assert.DoesNotContain(refs, n => n.StartsWith("Avalonia", StringComparison.Ordinal) || n == "Raffica.Shell" || n == "Raffica.Pdf" || n == "Raffica.Pdfium");
    }

    [Fact]
    public void LayoutReferencesOnlyModelAmongRafficaAssemblies()
    {
        var refs = References(s_layout);
        Assert.All(refs.Where(n => n.StartsWith("Raffica.", StringComparison.Ordinal)), n => Assert.Contains(n, s_allowedLayoutRafficaReferences));
        Assert.DoesNotContain(refs, n => n.StartsWith("Avalonia", StringComparison.Ordinal) || n is "Raffica.Core" or "Raffica.Write.Docx");
    }

    [Fact]
    public void FontsReferenceNoRafficaAssembly()
    {
        Assert.DoesNotContain(References(s_fonts), n => n.StartsWith("Raffica.", StringComparison.Ordinal) || n.StartsWith("Avalonia", StringComparison.Ordinal));
        var project = Path.Combine(Raffica.TestSupport.TestData.Root, "src", "Raffica.Fonts", "Raffica.Fonts.csproj");
        Assert.Empty(ProjectReferencesOf(project));
    }

    [Fact]
    public void EditingReferencesOnlyModel()
    {
        var refs = References(typeof(Raffica.Write.Editing.TextEditor).Assembly);
        Assert.All(refs.Where(n => n.StartsWith("Raffica.", StringComparison.Ordinal)), n => Assert.Equal("Raffica.Write.Model", n));
        Assert.DoesNotContain(refs, n => n.StartsWith("Avalonia", StringComparison.Ordinal) || n is "Raffica.Core" or "Raffica.Write.Docx" or "Raffica.Write.Layout");
    }

    [Fact]
    public void LayoutStillReferencesNoAvalonia()
    {
        // Besides the framework, the layout library may use Model, Fonts, SkiaSharp and HarfBuzzSharp and nothing else.
        var allowed = new[] { "Raffica.Write.Model", "Raffica.Fonts", "SkiaSharp", "HarfBuzzSharp" };
        var others = References(s_layout).Where(n => !n.StartsWith("System", StringComparison.Ordinal) && !n.StartsWith("Microsoft", StringComparison.Ordinal) && n is not ("netstandard" or "mscorlib" or "WindowsBase"));
        Assert.All(others, n => Assert.Contains(n, allowed));
        Assert.DoesNotContain(References(s_layout), n => n.Contains("Avalonia", StringComparison.Ordinal));
    }

    [Fact]
    public void DocxDoesNotReferenceEditingOrLayout()
    {
        Assert.DoesNotContain(References(s_docx), n => n is "Raffica.Write.Editing" or "Raffica.Write.Layout");
    }

    [Fact]
    public void TheFragmentCodecInterfaceLivesInModelAndDocxImplementsIt()
    {
        // Editing may not reference Docx, so the seam between them is defined in Model (Task 13 of milestone 4.3a).
        var codec = typeof(IFragmentCodec);
        Assert.Same(s_model, codec.Assembly);
        Assert.True(codec.IsInterface);
        Assert.Contains(s_docx.GetTypes(), t => t.IsClass && codec.IsAssignableFrom(t));
        Assert.DoesNotContain(typeof(Raffica.Write.Editing.TextEditor).Assembly.GetTypes(), t => t.IsClass && !t.IsAbstract && codec.IsAssignableFrom(t));
    }

    [Fact]
    public void TheHistoryLimitsAreThoseOfTheDecision()
    {
        // "Raffica Write: the editing engine (M4.3a)" in Docs/DECISIONS.md: 1000 steps and 16 MiB of snapshot estimate.
        Assert.Equal(1000, Raffica.Write.Editing.HistoryLimits.Default.MaxSteps);
        Assert.Equal(16L * 1024 * 1024, Raffica.Write.Editing.HistoryLimits.Default.MaxBytes);
    }

    [Fact]
    public void NoNetworkAssemblyIsReferenced()
    {
        foreach (var assembly in new[] { s_model, s_docx, s_layout, s_fonts })
        {
            Assert.DoesNotContain(References(assembly), n => n == "System.Net.Http" || n == "System.Net.Sockets");
        }
    }

    [Fact]
    public void AllLibrariesAreAotCompatible()
    {
        foreach (var assembly in new[] { s_model, s_docx, s_layout, s_fonts })
        {
            Assert.Contains(assembly.GetCustomAttributes<AssemblyMetadataAttribute>(), a => a.Key == "IsTrimmable" && a.Value == "True");
        }
    }

    // The files that may start a process: the one system launcher (a click on a link, after the card), and the folder launcher (opens the folder of the crash log; it lives in Raffica.Hosting since milestone 4.8).
    // Nothing else of the Write projects or Hosting may build a network or process type: a document can then never make Write fetch or run anything.
    // The CUPS and print services reach their destination through native calls and the GDI API and use none of these types, so they need no entry (the scan proves it). Raffica.Core (update code) is not scanned.
    private static readonly string[] s_launcherFiles =
    [
        Path.Combine("src", "Raffica.Hosting", "SystemLauncher.cs"),
        Path.Combine("src", "Raffica.Hosting", "Crash", "FolderLauncher.cs"),
    ];

    private static readonly System.Text.RegularExpressions.Regex s_networkOrProcess = new(@"\b(HttpClient|HttpClientHandler|WebRequest|HttpWebRequest|WebClient|TcpClient|TcpListener|UdpClient|Socket|ProcessStartInfo)\b|\bProcess\s*\.\s*Start\b", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    internal static IReadOnlyList<string> NetworkOrProcessUses(string root, IEnumerable<string> allowed)
    {
        var allow = allowed.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = new List<string>();
        var folders = Directory.GetDirectories(Path.Combine(root, "src"), "Raffica.Write*").Append(Path.Combine(root, "src", "Raffica.Hosting")).Append(Path.Combine(root, "src", "Raffica.Fonts"));
        foreach (var folder in folders)
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                var parts = file[folder.Length..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (parts.Contains("obj") || parts.Contains("bin") || allow.Contains(Path.GetFullPath(file)))
                {
                    continue;
                }

                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (!lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal) && s_networkOrProcess.IsMatch(lines[i]))
                    {
                        found.Add(Path.GetRelativePath(root, file) + ":" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    }
                }
            }
        }

        return found;
    }

    [Fact]
    public void NoWriteProjectCreatesNetworkOrProcessTypes()
    {
        var root = Raffica.TestSupport.TestData.Root;
        Assert.Empty(NetworkOrProcessUses(root, s_launcherFiles.Select(f => Path.Combine(root, f))));

        // The allow list is alive: every launcher the scan exempts exists and really uses the types (else the exemption would be stale).
        Assert.All(s_launcherFiles, f =>
        {
            Assert.True(File.Exists(Path.Combine(root, f)), f + " is listed but does not exist");
            Assert.Matches(s_networkOrProcess, File.ReadAllText(Path.Combine(root, f)));
        });
    }

    private static string[] ProjectReferencesOf(string project) =>
        [.. System.Xml.Linq.XDocument.Load(project).Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension(((string)r.Attribute("Include")!).Replace('\\', '/')))
            .Order(StringComparer.Ordinal)];

    [Fact]
    public void OnlyTheAppsReferenceDistribution()
    {
        var root = Raffica.TestSupport.TestData.Root;
        var allowed = new[] { "Raffica.Pdf", "Raffica.Write", "Raffica.Sheets", "Raffica.Pdf.Tests", "Raffica.Write.App.Tests" };
        var referencing = s_projectFolders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.csproj", SearchOption.AllDirectories))
            .Where(project => ProjectReferencesOf(project).Contains("Raffica.Distribution"))
            .Select(project => Path.GetFileNameWithoutExtension(project))
            .ToList();

        // The PDF app does reference it, so a scan that finds nothing is broken, not clean.
        Assert.Contains("Raffica.Pdf", referencing);
        Assert.All(referencing, name => Assert.Contains(name, allowed));
    }

    [Fact]
    public void DistributionReferencesOnlyCoreShellAndHosting()
    {
        var project = Path.Combine(Raffica.TestSupport.TestData.Root, "src", "Raffica.Distribution", "Raffica.Distribution.csproj");
        Assert.Equal(s_expectedDistributionReferences, ProjectReferencesOf(project));
    }

    [Fact]
    public void ThePolicyScanFindsAPlantedNetworkType()
    {
        using var folder = new Support.TempFolder();
        var project = Path.Combine(folder.Path, "src", "Raffica.Write.Planted");
        Directory.CreateDirectory(project);
        Directory.CreateDirectory(Path.Combine(folder.Path, "src", "Raffica.Hosting"));
        Directory.CreateDirectory(Path.Combine(folder.Path, "src", "Raffica.Fonts"));
        File.WriteAllText(Path.Combine(project, "Planted.cs"), "// Process.Start in a comment is no use\nclass P { void M() { using var c = new System.Net.Http.HttpClient(); System.Diagnostics.Process.Start(\"x\"); } }\n");
        File.WriteAllText(Path.Combine(folder.Path, "src", "Raffica.Hosting", "SystemLauncher.cs"), "class L { void M() { System.Diagnostics.Process.Start(\"x\"); } }\n");

        var hits = NetworkOrProcessUses(folder.Path, [Path.Combine(folder.Path, "src", "Raffica.Hosting", "SystemLauncher.cs")]);

        Assert.Equal([Path.Combine("src", "Raffica.Write.Planted", "Planted.cs") + ":2"], hits);
    }
}
