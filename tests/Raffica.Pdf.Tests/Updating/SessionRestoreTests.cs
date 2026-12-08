using Raffica.Core.Updates;
using Raffica.Distribution.Updating;
using Xunit;

namespace Raffica.Pdf.Tests.Updating;

public sealed class SessionRestoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("raffica-session-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string SessionFile => Path.Combine(_folder, SessionStore.FileName);

    private string Existing(string name)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, "x");
        return path;
    }

    private void Save(int active, params string[] files) =>
        Assert.True(new SessionStore(SessionFile).TrySave(new SessionSnapshot([new SessionWindow([.. files.Select(f => new SessionTab(f, null))], active)])));

    [Fact]
    public void TheFilesComeInTheirOrderAndTheActiveOneIsNamed()
    {
        var (a, b, c) = (Existing("a.pdf"), Existing("b.pdf"), Existing("c.pdf"));
        Save(1, c, a, b);

        var (files, active) = SessionRestore.Take(_folder, []);

        Assert.Equal([c, a, b], files);
        Assert.Equal(a, active);
    }

    [Fact]
    public void AFileOfTheCommandLineStaysLastAndNoOtherIsNamedActive()
    {
        var (a, b) = (Existing("a.pdf"), Existing("b.pdf"));
        var asked = Path.Combine(_folder, "asked.pdf");
        Save(0, a, b);

        var (files, active) = SessionRestore.Take(_folder, [asked]);

        Assert.Equal([a, b, asked], files);
        Assert.Null(active);
    }

    [Fact]
    public void TheSessionIsReadOnce()
    {
        Save(0, Existing("a.pdf"));

        Assert.Single(SessionRestore.Take(_folder, []).Files);

        Assert.False(File.Exists(SessionFile));
        Assert.Empty(SessionRestore.Take(_folder, []).Files);
    }

    [Fact]
    public void FilesThatAreGoneAreDropped()
    {
        var kept = Existing("kept.pdf");
        Save(1, Path.Combine(_folder, "gone.pdf"), kept);

        var (files, active) = SessionRestore.Take(_folder, []);

        Assert.Equal([kept], files);
        Assert.Equal(kept, active);
    }

    [Fact]
    public void WithoutASessionTheCommandLineIsUnchanged()
    {
        var (files, active) = SessionRestore.Take(_folder, ["x.pdf"]);

        Assert.Equal(["x.pdf"], files);
        Assert.Null(active);
    }
}
