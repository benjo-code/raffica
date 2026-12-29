using System.Text.RegularExpressions;
using System.Xml.Linq;
using Raffica.Hosting;
using Raffica.Sheets;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.SheetsApp.Tests;

public sealed class SheetsProjectTests
{
    private static readonly string[] s_mayReference =
    [
        "Raffica.Core",
        "Raffica.Distribution",
        "Raffica.Fonts",
        "Raffica.Hosting",
        "Raffica.Sheets.Csv",
        "Raffica.Sheets.Editing",
        "Raffica.Sheets.Engine",
        "Raffica.Sheets.Grid",
        "Raffica.Sheets.Model",
        "Raffica.Sheets.Xlsx",
        "Raffica.Shell",
    ];

    private static string Folder => Path.Combine(TestData.Root, "src", "Raffica.Sheets");

    private static XDocument Project => XDocument.Load(Path.Combine(Folder, "Raffica.Sheets.csproj"));

    [Fact]
    public void TheAppReferencesOnlyTheSharedProjectsAndTheSheetsLibraries()
    {
        var references = Project.Descendants("ProjectReference").Select(r => Path.GetFileNameWithoutExtension(((string)r.Attribute("Include")!).Replace('\\', '/')));
        Assert.Equal(s_mayReference, references.Order(StringComparer.Ordinal));

        // The compiler leaves out what the code does not use, so the assembly shows a part of the list and never more.
        var assembly = typeof(SheetsWindow).Assembly;
        var used = assembly.GetReferencedAssemblies().Select(a => a.Name!).Where(n => n.StartsWith("Raffica", StringComparison.Ordinal)).ToList();
        Assert.Contains("Raffica.Shell", used);
        Assert.All(used, n => Assert.Contains(n, s_mayReference));
    }

    [Fact]
    public void TheProjectIsTheSheetsAppOfTheSolution()
    {
        var project = Project;
        string Property(string name) => (string)project.Descendants(name).Single();
        Assert.Equal("RafficaSheets", Property("AssemblyName"));
        Assert.Equal("Raffica Sheets", Property("Product"));
        Assert.Equal("true", Property("PublishAot"));
        Assert.Equal("WinExe", Property("OutputType"));
        Assert.True(File.Exists(Path.Combine(Folder, Property("ApplicationIcon"))));
        var solution = File.ReadAllText(Path.Combine(TestData.Root, "Raffica.slnx"));
        Assert.Contains("Raffica.Sheets.csproj", solution, StringComparison.Ordinal);
        Assert.Contains("Raffica.Sheets.App.Tests.csproj", solution, StringComparison.Ordinal);
    }

    // The packages of PDFium come in through Core; the native library does not belong into the folder of this app.
    [Fact]
    public void ThePdfLibraryIsNotShipped()
    {
        var packages = Project.Descendants("PackageReference").Where(p => ((string)p.Attribute("Include")!).StartsWith("bblanchon.PDFium", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, packages.Count);
        Assert.All(packages, p => Assert.Equal("native", (string?)p.Attribute("ExcludeAssets")));
    }

    [Fact]
    public void ProgramStartsWithTheAppContextWorkaround()
    {
        var lines = File.ReadAllLines(Path.Combine(Folder, "Program.cs"));
        var main = Array.FindIndex(lines, l => l.Contains("static int Main(", StringComparison.Ordinal));
        Assert.True(main >= 0, "Program.Main not found");
        var first = lines.Skip(main + 1).Select(l => l.Trim()).First(l => l.Length > 0 && l != "{" && !l.StartsWith("//", StringComparison.Ordinal));
        Assert.Equal("_ = AppContext.GetData(\"System.GC.Server\");", first);
    }

    [Fact]
    public void SheetsKeepsItsFilesAndItsInstanceApartFromTheOtherApps()
    {
        foreach (var other in new[] { AppFiles.Pdf, AppFiles.Write })
        {
            Assert.NotEqual(other.InstanceName(null), AppFiles.Sheets.InstanceName(null));
            Assert.NotEqual(other.InstanceName("s.json"), AppFiles.Sheets.InstanceName("s.json"));
            Assert.NotEqual(other.ShellPathFor(null), AppFiles.Sheets.ShellPathFor(null));
            Assert.NotEqual(other.RecentPathFor(null), AppFiles.Sheets.RecentPathFor(null));
            Assert.NotEqual(other.AppSettingsPathFor(null), AppFiles.Sheets.AppSettingsPathFor(null));
        }
    }

    // The update flow, the offer to become the default app and the crash guard are not part of the app yet.
    [Fact]
    public void NothingOfUpdatesOrTheDefaultAppIsUsed()
    {
        var uses = new Regex(@"Raffica\.Distribution\.(Updating|DefaultApp|Platform)|UpdateFlow|HttpClient", RegexOptions.CultureInvariant);
        var files = Directory.EnumerateFiles(Folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f[Folder.Length..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p is "bin" or "obj"))
            .ToList();
        Assert.True(files.Count > 10, $"{files.Count} source files");
        Assert.DoesNotContain(files, f => uses.IsMatch(File.ReadAllText(f)));
    }

    [Theory]
    [InlineData("TabView", "en", "View")]
    [InlineData("TabView", "de", "Ansicht")]
    [InlineData("Cancel", "de", "Abbrechen")]
    public void PrintStringPrintsAStringOfTheAppOrOfTheShell(string key, string lang, string expected)
    {
        var output = new StringWriter();
        Assert.Equal(0, Program.PrintString(key, lang, output, new StringWriter()));
        Assert.Equal(expected, output.ToString().Trim());
    }

    [Fact]
    public void PrintStringReportsAnUnknownKey()
    {
        var error = new StringWriter();
        Assert.Equal(1, Program.PrintString("NoSuchKey", "en", new StringWriter(), error));
        Assert.Contains("NoSuchKey", error.ToString(), StringComparison.Ordinal);
    }
}
