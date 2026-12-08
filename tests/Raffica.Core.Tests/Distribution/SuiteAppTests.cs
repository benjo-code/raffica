using Raffica.Core.Distribution;
using Raffica.Core.Updates;
using Xunit;

namespace Raffica.Core.Tests.Distribution;

public sealed class SuiteAppTests
{
    private const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    [Fact]
    public void PdfIsDescribedAsItWasInstalled() =>
        Assert.Equal(
            new SuiteApp
            {
                ProductName = "Raffica PDF",
                ExecutableName = "RafficaPdf",
                Extension = ".pdf",
                MimeType = "application/pdf",
                MacContentType = "com.adobe.pdf",
                BundleId = "io.github.benjo-code.raffica.pdf",
                LinuxName = "raffica-pdf",
                ProgId = "Raffica.PDF",
                DocumentName = "Raffica PDF Document",
                Description = "Fast, offline PDF viewer",
                DescriptionDe = "Schneller PDF-Betrachter ohne Netzwerk",
                GenericName = "PDF Viewer",
                GenericNameDe = "PDF-Betrachter",
                Categories = "Office;Viewer;",
                CapabilitiesKey = @"Software\Raffica\Capabilities",
                RegisteredName = "Raffica",
                UpdaterFolder = "updater",
                UpdateSubfolder = "",
                AppImageKind = "linux-appimage",
                MacArm64Kind = "macos-arm64-dmg",
                MacX64Kind = "macos-x64-dmg",
            },
            SuiteApp.Pdf);

    [Fact]
    public void WriteIsDescribed() =>
        Assert.Equal(
            new SuiteApp
            {
                ProductName = "Raffica Write",
                ExecutableName = "RafficaWrite",
                Extension = ".docx",
                MimeType = Docx,
                MacContentType = "org.openxmlformats.wordprocessingml.document",
                BundleId = "io.github.benjo-code.raffica.write",
                LinuxName = "raffica-write",
                ProgId = "Raffica.DOCX",
                DocumentName = "Raffica Write Document",
                Description = "Fast, offline word processor",
                DescriptionDe = "Schnelle Textverarbeitung",
                GenericName = "Word Processor",
                GenericNameDe = "Textverarbeitung",
                Categories = "Office;WordProcessor;",
                CapabilitiesKey = @"Software\Raffica\Write\Capabilities",
                RegisteredName = "Raffica Write",
                UpdaterFolder = "updater-write",
                UpdateSubfolder = "write-update",
                AppImageKind = "linux-write-appimage",
                MacArm64Kind = "macos-write-arm64-dmg",
                MacX64Kind = "macos-write-x64-dmg",
            },
            SuiteApp.Write);

    [Fact]
    public void TheSixOldKindsComeFirstThenTheFourOfWrite() =>
        Assert.Equal(
            [
                "win-x64-setup", "win-x64-portable", "linux-appimage", "linux-deb", "macos-arm64-dmg", "macos-x64-dmg",
                "linux-write-appimage", "linux-write-deb", "macos-write-arm64-dmg", "macos-write-x64-dmg",
            ],
            UpdateFileKinds.All);

    [Fact]
    public void WriteRegistrationSharesNoKeyWithPdf()
    {
        var pdf = FileTypeRegistration.Entries(SuiteApp.Pdf, @"C:\A ä\RafficaPdf.exe");
        var write = FileTypeRegistration.Entries(SuiteApp.Write, @"C:\A ä\RafficaWrite.exe");
        Assert.Empty(pdf.Select(e => (e.KeyPath, e.ValueName)).Intersect(write.Select(e => (e.KeyPath, e.ValueName))));

        // No removal of one app touches a key or value the other wrote (a removed key covers its subkeys).
        foreach (var (mine, other) in new[] { (SuiteApp.Pdf, write), (SuiteApp.Write, pdf) })
        {
            foreach (var r in FileTypeRegistration.Removals(mine).Where(r => !r.OnlyIfEmpty))
            {
                Assert.DoesNotContain(other, e => r.ValueName is null
                    ? e.KeyPath == r.KeyPath || e.KeyPath.StartsWith(r.KeyPath + @"\", StringComparison.OrdinalIgnoreCase)
                    : e.KeyPath == r.KeyPath && e.ValueName == r.ValueName);
            }
        }

        Assert.Contains(write, e => e.KeyPath.EndsWith(@"shell\open\command", StringComparison.Ordinal) && e.Value == "\"C:\\A ä\\RafficaWrite.exe\" \"%1\"");
    }

    [Fact]
    public void BothAppsRemoveTheSharedKeyOnlyWhenItIsEmptyAndLast()
    {
        foreach (var app in new[] { SuiteApp.Pdf, SuiteApp.Write })
        {
            var removals = FileTypeRegistration.Removals(app);
            var shared = Assert.Single(removals, r => r.OnlyIfEmpty);
            Assert.Equal(new RegistryRemoval(@"Software\Raffica", null, OnlyIfEmpty: true), shared);
            Assert.Equal(shared, removals[^1]);
        }

        Assert.Contains(new RegistryRemoval(@"Software\Raffica\Capabilities", null), FileTypeRegistration.Removals(SuiteApp.Pdf));
        Assert.Contains(new RegistryRemoval(@"Software\Raffica\Write", null), FileTypeRegistration.Removals(SuiteApp.Write));
    }

    [Fact]
    public void PdfEntriesAreUnchanged()
    {
        const string exe = @"C:\Apps\Raffica PDF\RafficaPdf.exe";
        const string command = "\"C:\\Apps\\Raffica PDF\\RafficaPdf.exe\" \"%1\"";

        Assert.Equal(
            [
                new RegistryEntry(@"Software\Classes\Raffica.PDF", null, "Raffica PDF Document"),
                new RegistryEntry(@"Software\Classes\Raffica.PDF\DefaultIcon", null, "\"C:\\Apps\\Raffica PDF\\RafficaPdf.exe\",0"),
                new RegistryEntry(@"Software\Classes\Raffica.PDF\shell\open\command", null, command),
                new RegistryEntry(@"Software\Classes\.pdf\OpenWithProgids", "Raffica.PDF", ""),
                new RegistryEntry(@"Software\Classes\Applications\RafficaPdf.exe\shell\open\command", null, command),
                new RegistryEntry(@"Software\Raffica\Capabilities", "ApplicationName", "Raffica"),
                new RegistryEntry(@"Software\Raffica\Capabilities", "ApplicationDescription", "Fast, offline PDF viewer"),
                new RegistryEntry(@"Software\Raffica\Capabilities\FileAssociations", ".pdf", "Raffica.PDF"),
                new RegistryEntry(@"Software\RegisteredApplications", "Raffica", @"Software\Raffica\Capabilities"),
            ],
            FileTypeRegistration.Entries(SuiteApp.Pdf, exe));
    }

    [Fact]
    public void WriteDesktopEntry()
    {
        var lines = DesktopEntry.Render(SuiteApp.Write, "/opt/RafficaWrite", "raffica-write").Split('\n');

        Assert.Contains("Name=Raffica Write", lines);
        Assert.Contains("GenericName=Word Processor", lines);
        Assert.Contains("GenericName[de]=Textverarbeitung", lines);
        Assert.Contains("Comment=Fast, offline word processor", lines);
        Assert.Contains("Comment[de]=Schnelle Textverarbeitung", lines);
        Assert.Contains($"MimeType={Docx};", lines);
        Assert.Contains("StartupWMClass=RafficaWrite", lines);
        Assert.Contains("Categories=Office;WordProcessor;", lines);
    }

    // The packaged .desktop file of Write is exactly what the app itself would write (with the command as Exec).
    [Fact]
    public void ThePackagedWriteDesktopFileIsTheRenderedOne()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Raffica.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var file = Path.Combine(root.FullName, "packaging", "linux", "write", "raffica-write.desktop");

        Assert.Equal(DesktopEntry.Render(SuiteApp.Write, "raffica-write", "raffica-write"), File.ReadAllText(file));
    }

    [Fact]
    public void WriteDebIsDetectedByItsFolder()
    {
        const string path = "/usr/lib/raffica-write/RafficaWrite";
        Assert.Equal("/usr/lib/raffica-write/", SuiteApp.Write.DebDirectory);
        Assert.Equal(PackageForm.Deb, PackageFormDetector.Detect(SuiteApp.Write, false, path, _ => false, _ => null));
        Assert.Equal(PackageForm.Unknown, PackageFormDetector.Detect(SuiteApp.Pdf, false, path, _ => false, _ => null));
    }

    private static UpdateManifest ManifestOf(IEnumerable<string> kinds) =>
        new(1, "0.3.0", kinds.Select(kind => new UpdateFile(kind, "f-" + kind, 10, new string('a', 64))).ToList());

    [Theory]
    [InlineData(PackageForm.WindowsInstaller, "win-x64-setup", "win-x64-setup")]
    [InlineData(PackageForm.AppImage, "linux-appimage", "linux-write-appimage")]
    [InlineData(PackageForm.MacAppArm64, "macos-arm64-dmg", "macos-write-arm64-dmg")]
    [InlineData(PackageForm.MacAppX64, "macos-x64-dmg", "macos-write-x64-dmg")]
    [InlineData(PackageForm.Deb, null, null)]
    [InlineData(PackageForm.WindowsPortable, null, null)]
    public void PickTakesTheFileOfTheApp(PackageForm form, string? pdfKind, string? writeKind)
    {
        var manifest = ManifestOf(UpdateFileKinds.All);

        Assert.Equal(10, manifest.Files.Count);
        Assert.Equal(pdfKind, UpdateChecker.Pick(SuiteApp.Pdf, manifest, form)?.Kind);
        Assert.Equal(writeKind, UpdateChecker.Pick(SuiteApp.Write, manifest, form)?.Kind);
    }

    [Fact]
    public void UpdateDirectoryKeepsPdfWhereItWas()
    {
        var config = Path.Combine(Path.GetTempPath(), "raffica-config");

        Assert.Equal(config, SuiteApp.Pdf.UpdateDirectory(config));
        Assert.Equal(Path.Combine(config, "write-update"), SuiteApp.Write.UpdateDirectory(config));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    public void AFourOrSixKindManifestHasNoWriteFile(int count)
    {
        var manifest = ManifestOf(UpdateFileKinds.All.Take(count));

        Assert.Null(UpdateChecker.Pick(SuiteApp.Write, manifest, PackageForm.AppImage));
        Assert.Null(UpdateChecker.Pick(SuiteApp.Write, manifest, PackageForm.MacAppArm64));
        Assert.Null(UpdateChecker.Pick(SuiteApp.Write, manifest, PackageForm.MacAppX64));
    }
}
