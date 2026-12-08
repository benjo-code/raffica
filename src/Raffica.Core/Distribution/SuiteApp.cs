using Raffica.Core.Updates;

namespace Raffica.Core.Distribution;

/// <summary>
/// What distinguishes one app of the suite from another where it meets the system and the release: names, file type,
/// registration, folders and the kinds of its files in the update manifest. The values of <see cref="Pdf"/> are what
/// installed copies of Raffica PDF have written, so they never change.
/// </summary>
public sealed record SuiteApp
{
    /// <summary>The name shown to the user.</summary>
    public required string ProductName { get; init; }

    /// <summary>The name of the executable without extension; also the window class on X11.</summary>
    public required string ExecutableName { get; init; }

    /// <summary>The file extension of the app's documents, with the dot.</summary>
    public required string Extension { get; init; }

    /// <summary>The MIME type of the documents.</summary>
    public required string MimeType { get; init; }

    /// <summary>The uniform type identifier of the documents on macOS.</summary>
    public required string MacContentType { get; init; }

    /// <summary>The bundle identifier on macOS.</summary>
    public required string BundleId { get; init; }

    /// <summary>The name of the Linux package, folder, desktop file and icon.</summary>
    public required string LinuxName { get; init; }

    /// <summary>The Windows ProgId of the documents.</summary>
    public required string ProgId { get; init; }

    /// <summary>The name Windows shows for the document type.</summary>
    public required string DocumentName { get; init; }

    /// <summary>One line about the app, in English.</summary>
    public required string Description { get; init; }

    /// <summary>One line about the app, in German.</summary>
    public required string DescriptionDe { get; init; }

    /// <summary>The kind of program, in English.</summary>
    public required string GenericName { get; init; }

    /// <summary>The kind of program, in German.</summary>
    public required string GenericNameDe { get; init; }

    /// <summary>The categories of the desktop entry.</summary>
    public required string Categories { get; init; }

    /// <summary>The registry key of the Windows capabilities, below <c>Software\Raffica</c>.</summary>
    public required string CapabilitiesKey { get; init; }

    /// <summary>The name in <c>RegisteredApplications</c> and the capabilities.</summary>
    public required string RegisteredName { get; init; }

    /// <summary>The folder name of the update helper.</summary>
    public required string UpdaterFolder { get; init; }

    /// <summary>The folder of the update files below the config folder; empty: the config folder itself.</summary>
    public required string UpdateSubfolder { get; init; }

    /// <summary>The manifest kind of the AppImage.</summary>
    public required string AppImageKind { get; init; }

    /// <summary>The manifest kind of the Apple Silicon disk image.</summary>
    public required string MacArm64Kind { get; init; }

    /// <summary>The manifest kind of the Intel disk image.</summary>
    public required string MacX64Kind { get; init; }

    /// <summary>Raffica PDF.</summary>
    public static SuiteApp Pdf { get; } = new()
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
        AppImageKind = UpdateFileKinds.LinuxAppImage,
        MacArm64Kind = UpdateFileKinds.MacOsArm64Dmg,
        MacX64Kind = UpdateFileKinds.MacOsX64Dmg,
    };

    /// <summary>Raffica Write.</summary>
    public static SuiteApp Write { get; } = new()
    {
        ProductName = "Raffica Write",
        ExecutableName = "RafficaWrite",
        Extension = ".docx",
        MimeType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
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
        AppImageKind = UpdateFileKinds.LinuxWriteAppImage,
        MacArm64Kind = UpdateFileKinds.MacOsWriteArm64Dmg,
        MacX64Kind = UpdateFileKinds.MacOsWriteX64Dmg,
    };

    /// <summary>The folder the Debian package installs the program into.</summary>
    public string DebDirectory => "/usr/lib/" + LinuxName + "/";

    /// <summary>The folder of the app's update files below <paramref name="configDirectory"/>.</summary>
    public string UpdateDirectory(string configDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(configDirectory);
        return UpdateSubfolder.Length == 0 ? configDirectory : Path.Combine(configDirectory, UpdateSubfolder);
    }
}
