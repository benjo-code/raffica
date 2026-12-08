using System.IO.Compression;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Raffica.Core.Text;
using Raffica.Write;
using Raffica.Write.Model;
using Raffica.Write.Viewing;
using Raffica.WriteApp.Tests.Commands;
using Xunit;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.WriteApp.Tests.Viewing;

/// <summary>
/// The launch policy of milestone 4.8 at the seam the page view owns (<c>PageView.LinkLauncher</c>, which is <c>SystemLauncher.Open</c> in the app): a link from a file opens only when its address is http, https or mailto
/// and only after the card says Open; every other address, and every other relationship of a file (a linked picture, an attached template, an OLE object, a control), launches nothing. Strength: the seam records every
/// call, so a launch by any path through the page view shows; a start by code that bypasses the seam is covered by the source guard <c>ProjectGuardTests.NoWriteProjectCreatesNetworkOrProcessTypes</c>.
/// </summary>
public sealed class PolicyLaunchTests : IDisposable
{
    private const string Line = "Go to the example page now.";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";

    private static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(60);
    private readonly string _folder = Directory.CreateTempSubdirectory("raffica-write-policy-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // The system cleans the temp folder.
        }
    }

    private sealed class Follower
    {
        public List<ExternalLink> Asked { get; } = [];

        public List<Uri> Launched { get; } = [];

        public List<string> Notes { get; } = [];

        public TaskCompletionSource<bool>? Card { get; set; }

        public void Attach(PageView view)
        {
            view.ConfirmOpenLink = link =>
            {
                Asked.Add(link);
                return Card?.Task ?? Task.FromResult(true);
            };
            view.LinkLauncher = Launched.Add;
            view.StructureNote += Notes.Add;
        }
    }

    // A document whose first paragraph is a hyperlink (relationship rIdPolicy) and whose package holds the given extra relationships and entries.
    private string Build(string address, params (string Id, string Type, string Target, bool External)[] extra) =>
        BuildWith([("rIdPolicy", "hyperlink", address, true), .. extra]);

    private string BuildWith((string Id, string Type, string Target, bool External)[] relationships, params (string Name, byte[] Data)[] entries)
    {
        var link = "<w:hyperlink r:id=\"rIdPolicy\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><w:r><w:t xml:space=\"preserve\">" + Line + "</w:t></w:r></w:hyperlink>";
        var path = StyledDocx.Write(_folder, Guid.NewGuid().ToString("N") + ".docx", StyledDocx.StylesWithHeading2, link, "<w:r><w:t>Second paragraph.</w:t></w:r>");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        var entry = archive.GetEntry("word/_rels/document.xml.rels")!;
        string rels;
        using (var reader = new StreamReader(entry.Open()))
        {
            rels = reader.ReadToEnd();
        }

        entry.Delete();
        var added = string.Concat(relationships.Select(r =>
            $"<Relationship Id=\"{r.Id}\" Type=\"{(r.Type.Contains(':', StringComparison.Ordinal) ? r.Type : Rel + r.Type)}\" Target=\"{System.Security.SecurityElement.Escape(r.Target)}\"{(r.External ? " TargetMode=\"External\"" : string.Empty)}/>"));
        rels = rels.Replace("</Relationships>", added + "</Relationships>", StringComparison.Ordinal);
        using (var writer = new StreamWriter(archive.CreateEntry("word/_rels/document.xml.rels").Open()))
        {
            writer.Write(rels);
        }

        if (entries.Length > 0)
        {
            var typesEntry = archive.GetEntry("[Content_Types].xml")!;
            string types;
            using (var reader = new StreamReader(typesEntry.Open()))
            {
                types = reader.ReadToEnd();
            }

            typesEntry.Delete();
            types = types.Replace("</Types>", "<Default Extension=\"bin\" ContentType=\"application/vnd.openxmlformats-officedocument.oleObject\"/></Types>", StringComparison.Ordinal);
            using var typesWriter = new StreamWriter(archive.CreateEntry("[Content_Types].xml").Open());
            typesWriter.Write(types);
        }

        foreach (var (name, data) in entries)
        {
            using var stream = archive.CreateEntry(name).Open();
            stream.Write(data);
        }

        return path;
    }

    private static async Task<ViewHarness> OpenAsync(string path)
    {
        var harness = new ViewHarness(path, 900, 1000);
        harness.View.Runner.LeaseWaitTimeout = GateTimeout;
        harness.View.Runner.Start();
        await ViewHarness.WaitAsync(() => harness.View.Runner.FullModelReady || harness.View.Runner.IsFaulted, 30000);
        Assert.True(harness.View.Runner.FullModelReady);
        var layout = harness.View.Runner.PageLayout;
        await ViewHarness.WaitAsync(() => layout.IsComplete, 30000);
        return harness;
    }

    private static Paragraph P(ViewHarness h, int index) => (Paragraph)h.View.Tab.Docx.Model.Body.Blocks[index];

    private static TextPosition At(ViewHarness h, int paragraph, int offset) => new(StoryRef.Body, P(h, paragraph), offset);

    private static Point Character(ViewHarness h, int paragraph, int offset)
    {
        var left = h.View.CaretBounds(At(h, paragraph, offset))!.Value;
        var right = h.View.CaretBounds(At(h, paragraph, offset + 1))!.Value;
        return new Point((left.X + right.X) / 2, left.Center.Y);
    }

    private static void CommandClick(ViewHarness h, Point point)
    {
        h.View.HandlePress(point, 1, h.View.MacOsKeys ? KeyModifiers.Meta : KeyModifiers.Control, rightButton: false);
        ViewHarness.Pump();
    }

    private static void Park(ViewHarness h)
    {
        var session = h.View.Tab.EnsureEditor();
        session.SetSelection(new TextRange(At(h, 1, 0), At(h, 1, 0)));
        h.View.Focus();
        ViewHarness.Pump();
    }

    [AvaloniaTheory]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("file://host/share/x.docx")]
    [InlineData("javascript:alert(1)")]
    [InlineData(@"\\host\share\x.exe")]
    [InlineData("ms-msdt:/id PCWDiagnostic /skip force")]
    [InlineData("search-ms:query=x")]
    [InlineData("ftp://example.org/x")]
    [InlineData("data:text/html,x")]
    public async Task AnAddressThatIsNotHttpHttpsOrMailtoIsNeverOpenedAndNeverAsked(string address)
    {
        using var h = await OpenAsync(Build(address));
        Park(h);
        var follower = new Follower();
        follower.Attach(h.View);

        CommandClick(h, Character(h, 0, 5));

        Assert.Empty(follower.Asked);
        Assert.Empty(follower.Launched);
        Assert.Equal([WriteStrings.NoteLinkNotOpened], follower.Notes);
    }

    [AvaloniaTheory]
    [InlineData("http://example.org/a")]
    [InlineData("https://example.org/a")]
    [InlineData("mailto:someone@example.org")]
    public async Task AnAcceptedAddressOpensOnlyAfterTheCardAnswersOpen(string address)
    {
        using var h = await OpenAsync(Build(address));
        Park(h);
        var follower = new Follower { Card = new TaskCompletionSource<bool>() };
        follower.Attach(h.View);

        CommandClick(h, Character(h, 0, 5));

        Assert.Equal(address, Assert.Single(follower.Asked).Url);
        Assert.Empty(follower.Launched);

        // Cancel: nothing is opened.
        follower.Card.SetResult(false);
        ViewHarness.Pump();
        Assert.Empty(follower.Launched);

        // Open: exactly that address.
        follower.Card = new TaskCompletionSource<bool>();
        CommandClick(h, Character(h, 0, 6));
        follower.Card.SetResult(true);
        await ViewHarness.WaitAsync(() => follower.Launched.Count > 0);
        Assert.Equal(address, Assert.Single(follower.Launched).OriginalString);
    }

    [AvaloniaFact]
    public async Task AFileWithLinkedPicturesTemplatesAndOleObjectsLaunchesNothingWhenOpenedAndClicked()
    {
        var ole = new byte[64];
        new Random(4242).NextBytes(ole);
        var path = BuildWith(
            [
                ("rIdPolicy", "hyperlink", "file:///C:/Windows/System32/calc.exe", true),
                ("rIdImg", "image", "file:///C:/secret.png", true),
                ("rIdTpl", "attachedTemplate", "file:///C:/template.dotm", true),
                ("rIdFrame", "frame", "http://127.0.0.1:1/frame", true),
                ("rIdOle", "oleObject", "embeddings/oleObject1.bin", false),
                ("rIdSub", "subDocument", "file:///C:/sub.docx", true),
            ],
            ("word/embeddings/oleObject1.bin", ole));
        using var h = await OpenAsync(path);
        Park(h);
        var follower = new Follower();
        follower.Attach(h.View);

        ViewHarness.Pump();
        CommandClick(h, Character(h, 0, 5));
        CommandClick(h, Character(h, 1, 3));

        Assert.Empty(follower.Asked);
        Assert.Empty(follower.Launched);
    }
}
