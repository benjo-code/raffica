using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Raffica.Core.Updates;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Core.Tests.Updates;

/// <summary>
/// The release job writes and signs the manifest with <c>tools/package.cs</c> (<c>update-manifest</c>,
/// <c>update-sign</c>); the app must accept exactly that. <c>testdata/updates</c> holds the tool's output for fixed
/// inputs, signed once with a throwaway key whose private half was discarded. The other half of the chain is
/// <c>package.cs selftest</c>: it checks that <c>update-manifest</c> still writes exactly these bytes and that its
/// <c>update-verify</c> accepts them with the key below, which it reads from this file like <c>UpdateTrust.cs</c>.
/// No process is started here.
/// </summary>
public sealed class ReleaseToolTests
{
    /// <summary>The key of the test vector, as <c>package.cs update-keygen</c> printed it. Never trusted by the app.</summary>
    private static readonly UpdateKey[] VectorKeys =
    [
        new UpdateKey(
            "release-tool-vector",
            Convert.FromBase64String("MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEIs1BJ9DNry+vMtFEZSmNg5vnR6iVtUCRJOcO8ktGqjNNKRgmd8H+Ar7Z3qHd/vumiKaTsTNuO1ael55uh2FqNw==")),
    ];

    private static byte[] Manifest() => File.ReadAllBytes(Path.Combine(TestData.Root, "testdata", "updates", "update-manifest.json"));

    private static string Signature() => File.ReadAllText(Path.Combine(TestData.Root, "testdata", "updates", "update-manifest.json.sig"), Encoding.UTF8);

    [Fact]
    public void TheManifestOfTheReleaseToolVerifiesInTheApp()
    {
        var result = ManifestVerifier.Verify(Manifest(), Signature(), VectorKeys, new UpdateVersion(0, 1, 0));

        Assert.Null(result.Rejection);
        var manifest = Assert.IsType<UpdateManifest>(result.Manifest);
        Assert.Equal("0.2.0", manifest.Version);
        Assert.Equal(
            [
                (UpdateFileKinds.WindowsSetup, "RafficaPdf-0.2.0-win-x64-setup.exe", 41_234_567L),
                (UpdateFileKinds.WindowsPortable, "RafficaPdf-0.2.0-win-x64-portable.zip", 43_210_987L),
                (UpdateFileKinds.LinuxAppImage, "RafficaPdf-0.2.0-x86_64.AppImage", 52_345_678L),
                (UpdateFileKinds.LinuxDeb, "raffica-pdf_0.2.0_amd64.deb", 38_765_432L),
            ],
            manifest.Files.Select(file => (file.Kind, file.Name, file.Size)).ToList());
        Assert.All(manifest.Files, file => Assert.Equal(64, file.Sha256.Length));
    }

    [Fact]
    public void AChangedByteOfTheReleaseToolsManifestIsRejected()
    {
        var bytes = Manifest();
        var at = Array.IndexOf(bytes, (byte)'7');
        bytes[at] = (byte)'8';

        var result = ManifestVerifier.Verify(bytes, Signature(), VectorKeys, new UpdateVersion(0, 1, 0));

        Assert.Equal(ManifestRejection.BadSignature, result.Rejection);
    }

    /// <summary>The kind list of the copies installed from the v0.2.0 tag (<c>UpdateFileKinds.All</c> there); v0.1.0 knew the first four.</summary>
    private static readonly string[] KindsOfVersion020 =
        ["win-x64-setup", "win-x64-portable", "linux-appimage", "linux-deb", "macos-arm64-dmg", "macos-x64-dmg"];

    /// <summary>The kinds and release file names of a tool, read from its source (a script cannot be referenced).</summary>
    private static List<(string Kind, string Name)> KindsOfTool(string tool, string version) =>
        [.. Regex.Matches(
                File.ReadAllText(Path.Combine(TestData.Root, "tools", tool)),
                @"\(""(?<kind>[a-z0-9-]+)"", v => \$""(?<name>[^""]+)""")
            .Select(m => (m.Groups["kind"].Value, m.Groups["name"].Value.Replace("{v}", version, StringComparison.Ordinal)))];

    [Fact]
    public void TheToolsListTheKindsOfTheApp()
    {
        var release = KindsOfTool("package.cs", "0.3.0");

        Assert.Equal(UpdateFileKinds.All, release.Select(f => f.Kind));
        Assert.Equal(release, KindsOfTool("update-testserver.cs", "0.3.0"));
    }

    [Fact]
    public void AnOldClientStillAcceptsTheNewManifest()
    {
        var names = KindsOfTool("package.cs", "0.3.0");
        Assert.Equal(10, names.Count);
        var json = "{\"format\":1,\"version\":\"0.3.0\",\"files\":[" + string.Join(",", names.Select(f =>
            $"{{\"kind\":\"{f.Kind}\",\"name\":\"{f.Name}\",\"size\":1073741824,\"sha256\":\"{new string('a', 64)}\"}}")) + "]}";
        var manifest = Encoding.UTF8.GetBytes(json);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signature = "throwaway:" + Convert.ToBase64String(
            key.SignData(manifest, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

        // Target-typed on purpose: package.cs update-verify reads the keys of the vector out of this file's text.
        UpdateKey trusted = new("throwaway", key.ExportSubjectPublicKeyInfo());
        var result = ManifestVerifier.Verify(manifest, signature, [trusted], new UpdateVersion(0, 2, 0));

        // The verifier of v0.1.0 and v0.2.0 is this one with a shorter kind list; it skips what it does not know.
        Assert.Null(result.Rejection);
        var accepted = Assert.IsType<UpdateManifest>(result.Manifest);
        Assert.Equal(10, accepted.Files.Count);
        var old = KindsOfVersion020.Select(kind => accepted.FileOfKind(kind)?.Name).ToList();
        Assert.Equal(
            [
                "Raffica-0.3.0-win-x64-setup.exe", "Raffica-0.3.0-win-x64-portable.zip", "RafficaPdf-0.3.0-x86_64.AppImage",
                "raffica-pdf_0.3.0_amd64.deb", "RafficaPdf-0.3.0-macos-arm64.dmg", "RafficaPdf-0.3.0-macos-x64.dmg",
            ],
            old);

        // Those copies read at most 1 MiB of the manifest.
        Assert.InRange(manifest.Length, 1, 1024 * 1024);
    }

    [Fact]
    public void TheShippedKeysDoNotTrustTheTestVector()
    {
        var result = ManifestVerifier.Verify(Manifest(), Signature(), UpdateTrust.Keys, new UpdateVersion(0, 1, 0));

        Assert.Equal(ManifestRejection.UnknownKey, result.Rejection);
    }
}
