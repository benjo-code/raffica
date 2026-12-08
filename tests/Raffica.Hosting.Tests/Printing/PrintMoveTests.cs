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

    [Fact]
    public void TheFailedPagesTextTheJobProgressAndTheAskAreSharedNotCopied()
    {
        var root = RepoRoot();
        var hosting = Path.Combine(root, "src", "Raffica.Hosting", "Printing");
        Assert.True(File.Exists(Path.Combine(hosting, "PrintFailures.cs")));
        Assert.True(File.Exists(Path.Combine(hosting, "PrintJobProgress.cs")));
        Assert.Contains("Task<PrintTicket?> AskAsync(IPrintDestinations", File.ReadAllText(Path.Combine(hosting, "PrintPresenter.cs")), StringComparison.Ordinal);

        // The strings live in the shell, in both languages, and in neither app.
        foreach (var language in new[] { "en", "de" })
        {
            var shell = File.ReadAllText(Path.Combine(root, "src", "Raffica.Shell", "Resources", $"Strings.{language}.resx"));
            Assert.Contains("name=\"PrintFailedPagesFormat\"", shell, StringComparison.Ordinal);
            Assert.Contains("name=\"PrintFailedMoreFormat\"", shell, StringComparison.Ordinal);
        }

        foreach (var app in new[] { "Raffica.Pdf", "Raffica.Write" })
        {
            var folder = Path.Combine(root, "src", app);
            foreach (var file in Directory.GetFiles(folder, "Strings.*.resx", SearchOption.AllDirectories).Where(NotBuildOutput))
            {
                var text = File.ReadAllText(file);
                Assert.DoesNotContain("name=\"PrintFailedPagesFormat\"", text, StringComparison.Ordinal);
                Assert.DoesNotContain("name=\"PrintFailedMoreFormat\"", text, StringComparison.Ordinal);
            }

            foreach (var file in Directory.GetFiles(Path.Combine(folder, "Printing"), "*.cs", SearchOption.AllDirectories).Where(NotBuildOutput))
            {
                var text = File.ReadAllText(file);
                Assert.DoesNotContain("FailedPagesText", text, StringComparison.Ordinal);
                Assert.DoesNotContain("class JobProgress", text, StringComparison.Ordinal);
                Assert.DoesNotContain("new PrintCardInput(", text, StringComparison.Ordinal);
            }
        }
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
