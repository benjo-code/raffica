using Raffica.Hosting.Printing;
using Xunit;

namespace Raffica.Hosting.Tests.Printing;

public sealed class PrintMoveTests
{
    private static readonly string[] MovedNames =
    [
        "PlatformPrintServices.cs",
        "Gdi.cs",
        "DevMode.cs",
        "PrintDialogNative.cs",
        "WindowsPrintService.cs",
        "PrintCard.cs",
    ];

    [Fact]
    public void ThePrintPlatformLivesInHosting()
    {
        Assert.Same(typeof(AppFiles).Assembly, typeof(PrintCard).Assembly);

        var root = RepoRoot();
        var pdf = Path.Combine(root, "src", "Raffica.Pdf");
        var hosting = Path.Combine(root, "src", "Raffica.Hosting", "Printing");

        foreach (var name in MovedNames)
        {
            Assert.DoesNotContain(Directory.GetFiles(pdf, name, SearchOption.AllDirectories).Where(NotBuildOutput), _ => true);
            Assert.NotEmpty(Directory.GetFiles(hosting, name, SearchOption.AllDirectories));
        }

        Assert.DoesNotContain(Directory.GetFiles(pdf, "Cups*.cs", SearchOption.AllDirectories).Where(NotBuildOutput), _ => true);
        Assert.Equal(4, Directory.GetFiles(hosting, "Cups*.cs", SearchOption.AllDirectories).Length);
    }

    private static bool NotBuildOutput(string path) =>
        !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
        && !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Raffica.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Raffica.slnx not found above the test output.");
    }
}
