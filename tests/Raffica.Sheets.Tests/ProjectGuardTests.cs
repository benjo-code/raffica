using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests;

public sealed class ProjectGuardTests
{
    private const string Model = "Raffica.Sheets.Model";
    private const string Xlsx = "Raffica.Sheets.Xlsx";
    private const string Csv = "Raffica.Sheets.Csv";
    private const string Engine = "Raffica.Sheets.Engine";
    private const string Editing = "Raffica.Sheets.Editing";
    private const string Grid = "Raffica.Sheets.Grid";

    private static readonly Assembly s_model = typeof(CellRef).Assembly;
    private static readonly Assembly s_xlsx = Assembly.Load(Xlsx);
    private static readonly Assembly s_csv = Assembly.Load(Csv);
    private static readonly Assembly s_engine = Assembly.Load(Engine);
    private static readonly Assembly s_editing = Assembly.Load(Editing);
    private static readonly Assembly s_grid = Assembly.Load(Grid);
    private static readonly Assembly[] s_libraries = [s_model, s_xlsx, s_csv, s_engine, s_editing, s_grid];

    private static readonly string[] s_csvProjects = [Model];
    private static readonly string[] s_engineProjects = [Model];
    private static readonly string[] s_editingProjects = [Engine, Model];
    private static readonly string[] s_gridProjects = ["Raffica.Fonts", Engine, Model];
    private static readonly string[] s_xlsxProjects = ["Raffica.Core", Model];
    private static readonly string[] s_xlsxPackages = ["DocumentFormat.OpenXml"];
    private static readonly string[] s_projectFolders = ["src", "tests", "bench"];

    private static readonly Regex s_networkOrProcess = new(@"\b(HttpClient|HttpClientHandler|WebRequest|HttpWebRequest|WebClient|TcpClient|TcpListener|UdpClient|Socket|ProcessStartInfo)\b|\bProcess\s*\.\s*Start\b", RegexOptions.CultureInvariant);

    private static string[] References(Assembly assembly) =>
        [.. assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty)];

    private static IEnumerable<string> RafficaReferences(Assembly assembly) =>
        References(assembly).Where(n => n.StartsWith("Raffica.", StringComparison.Ordinal));

    private static string[] ItemsOf(string project, string item) =>
        [.. XDocument.Load(project).Descendants(item)
            .Select(r => (string)r.Attribute("Include")!)
            .Select(include => item == "ProjectReference" ? Path.GetFileNameWithoutExtension(include.Replace('\\', '/')) : include)
            .Order(StringComparer.Ordinal)];

    private static string ProjectFile(string name) => Path.Combine(TestData.Root, "src", name, name + ".csproj");

    // The compiler drops a reference no code uses, so an assembly check alone misses a project that only declares it: each test reads the project file too.
    [Fact]
    public void ModelReferencesNoRafficaAssembly()
    {
        Assert.Empty(RafficaReferences(s_model));
        Assert.Empty(ItemsOf(ProjectFile(Model), "ProjectReference"));
        Assert.Empty(ItemsOf(ProjectFile(Model), "PackageReference"));
    }

    [Fact]
    public void CsvReferencesOnlyModel()
    {
        Assert.All(RafficaReferences(s_csv), n => Assert.Contains(n, s_csvProjects));
        Assert.Equal(s_csvProjects, ItemsOf(ProjectFile(Csv), "ProjectReference"));
        Assert.Empty(ItemsOf(ProjectFile(Csv), "PackageReference"));
    }

    [Fact]
    public void EngineReferencesOnlyModel()
    {
        Assert.All(RafficaReferences(s_engine), n => Assert.Contains(n, s_engineProjects));
        Assert.Equal(s_engineProjects, ItemsOf(ProjectFile(Engine), "ProjectReference"));
        Assert.Empty(ItemsOf(ProjectFile(Engine), "PackageReference"));
    }

    [Fact]
    public void EditingReferencesOnlyModelAndEngine()
    {
        Assert.All(RafficaReferences(s_editing), n => Assert.Contains(n, s_editingProjects));
        Assert.Equal(s_editingProjects, ItemsOf(ProjectFile(Editing), "ProjectReference"));
        Assert.Empty(ItemsOf(ProjectFile(Editing), "PackageReference"));
    }

    [Fact]
    public void GridReferencesOnlyModelEngineAndFonts()
    {
        Assert.All(RafficaReferences(s_grid), n => Assert.Contains(n, s_gridProjects));
        Assert.Equal(s_gridProjects, ItemsOf(ProjectFile(Grid), "ProjectReference"));
        Assert.Empty(ItemsOf(ProjectFile(Grid), "PackageReference"));
    }

    [Fact]
    public void XlsxReferencesOnlyModelAndCore()
    {
        Assert.All(RafficaReferences(s_xlsx), n => Assert.Contains(n, s_xlsxProjects));
        Assert.Equal(s_xlsxProjects, ItemsOf(ProjectFile(Xlsx), "ProjectReference"));
        Assert.Equal(s_xlsxPackages, ItemsOf(ProjectFile(Xlsx), "PackageReference"));
    }

    [Fact]
    public void NoSheetsLibraryReferencesAvalonia()
    {
        Assert.All(s_libraries, assembly => Assert.DoesNotContain(References(assembly), n => n.Contains("Avalonia", StringComparison.Ordinal)));
    }

    [Fact]
    public void OnlyTheSheetsAppTestsAndBenchReferenceTheSheetsLibraries()
    {
        var root = TestData.Root;
        var referencing = s_projectFolders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.csproj", SearchOption.AllDirectories)
                .Where(project => ItemsOf(project, "ProjectReference").Any(n => n.StartsWith("Raffica.Sheets", StringComparison.Ordinal)))
                .Select(project => (Folder: folder, Name: Path.GetFileNameWithoutExtension(project))))
            .ToList();

        // This project does reference them, so a scan that finds nothing is broken, not clean.
        Assert.Contains(("tests", "Raffica.Sheets.Tests"), referencing);

        // The libraries reference each other as the tests above pin it; besides them only the Sheets app uses them.
        Assert.All(referencing.Where(r => r.Folder == "src"), r => Assert.True(r.Name is Csv or Xlsx or Engine or Editing or Grid or "Raffica.Sheets", r.Name + " references a Sheets library"));
    }

    [Fact]
    public void AllSheetsLibrariesAreAotCompatible()
    {
        Assert.All(s_libraries, assembly =>
            Assert.Contains(assembly.GetCustomAttributes<AssemblyMetadataAttribute>(), a => a.Key == "IsTrimmable" && a.Value == "True"));
    }

    private static List<string> NetworkOrProcessUses(string root)
    {
        var found = new List<string>();
        foreach (var folder in Directory.GetDirectories(Path.Combine(root, "src"), "Raffica.Sheets*"))
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                var parts = file[folder.Length..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (parts.Contains("obj") || parts.Contains("bin"))
                {
                    continue;
                }

                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (!lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal) && s_networkOrProcess.IsMatch(lines[i]))
                    {
                        found.Add(Path.GetRelativePath(root, file) + ":" + (i + 1).ToString(CultureInfo.InvariantCulture));
                    }
                }
            }
        }

        return found;
    }

    // A workbook can never make Sheets fetch or run anything: no Sheets project builds a network or process type, without exception.
    [Fact]
    public void NoSheetsProjectCreatesNetworkOrProcessTypes()
    {
        Assert.Empty(NetworkOrProcessUses(TestData.Root));
    }

    [Fact]
    public void ThePolicyScanFindsAPlantedNetworkType()
    {
        using var folder = new TempFolder();
        var project = Path.Combine(folder.Path, "src", "Raffica.Sheets.Planted");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "Planted.cs"), "// Process.Start in a comment is no use\nclass P { void M() { using var c = new System.Net.Http.HttpClient(); } }\nclass Q { void M() { System.Diagnostics.Process.Start(\"x\"); } }\n");

        var planted = Path.Combine("src", "Raffica.Sheets.Planted", "Planted.cs");
        Assert.Equal([planted + ":2", planted + ":3"], NetworkOrProcessUses(folder.Path));
    }
}
