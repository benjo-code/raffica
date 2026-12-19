using Raffica.Core.Settings;
using Raffica.Core.Viewing;
using Xunit;

namespace Raffica.Hosting.Tests;

public sealed class RecentServiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("raffica-recent-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string RecentFilePath => Path.Combine(_folder, "recent.json");

    private RecentService Create() => new(new RecentFilesStore(RecentFilePath));

    private static RememberedView View(int page) =>
        new(new ViewState(new PageAnchor(page, 0.25), 0), 1.5, ZoomMode.Free, PageLayoutMode.Continuous);

    private string PathOf(string name) => Path.Combine(_folder, name);

    [Fact]
    public async Task RecentListSurvivesARestart()
    {
        var first = Create();
        await first.LoadAsync();
        first.Touch(PathOf("a.pdf"));
        first.Touch(PathOf("b.pdf"));
        await first.FlushAsync();

        var second = Create();
        await second.LoadAsync();

        var list = second.ForStartView();
        Assert.Equal(["b.pdf", "a.pdf"], list.Select(f => f.Name));
        Assert.All(list, f => Assert.Equal(_folder, f.Folder));
    }

    [Fact]
    public async Task CorruptFileGivesAnEmptyList()
    {
        File.WriteAllText(RecentFilePath, "{ this is not json");
        var service = Create();
        await service.LoadAsync();
        Assert.Empty(service.ForStartView());
        Assert.Empty(service.ForPalette(10));
    }

    [Fact]
    public async Task OversizedFileGivesAnEmptyList()
    {
        File.WriteAllText(RecentFilePath, new string(' ', 2 * 1024 * 1024));
        var service = Create();
        await service.LoadAsync();
        Assert.Empty(service.ForStartView());
    }

    [Fact]
    public async Task PositionIsRememberedPerFile()
    {
        var first = Create();
        await first.LoadAsync();
        first.Remember(PathOf("a.pdf"), View(3));
        first.Remember(PathOf("b.pdf"), View(7));
        first.Touch(PathOf("a.pdf"));
        await first.FlushAsync();

        var second = Create();
        await second.LoadAsync();

        Assert.Equal(3, second.ViewOf(PathOf("a.pdf"))!.View.Anchor.Page);
        Assert.Equal(7, second.ViewOf(PathOf("b.pdf"))!.View.Anchor.Page);
        Assert.Null(second.ViewOf(PathOf("c.pdf")));
    }

    [Fact]
    public async Task NothingIsReadBeforeLoadAsync()
    {
        var seed = Create();
        await seed.LoadAsync();
        seed.Touch(PathOf("a.pdf"));
        await seed.FlushAsync();

        var service = Create();
        Assert.Empty(service.ForStartView());
        Assert.Null(service.ViewOf(PathOf("a.pdf")));

        // Even a change before the load does not read the file; it is applied once the list is there.
        service.Touch(PathOf("b.pdf"));
        Assert.Empty(service.ForStartView());

        await service.LoadAsync();
        Assert.Equal(["b.pdf", "a.pdf"], service.ForStartView().Select(f => f.Name));
    }

    [Fact]
    public async Task ClearAndRemoveWork()
    {
        var service = Create();
        await service.LoadAsync();
        service.Touch(PathOf("a.pdf"));
        service.Touch(PathOf("b.pdf"));
        service.Remove(PathOf("a.pdf"));
        Assert.Equal(["b.pdf"], service.ForStartView().Select(f => f.Name));

        service.Clear();
        Assert.Empty(service.ForStartView());
        await service.FlushAsync();

        var again = Create();
        await again.LoadAsync();
        Assert.Empty(again.ForStartView());
    }

    [Fact]
    public async Task ThePaletteIsCutToTheRequestedCountAndTheStartViewIsNot()
    {
        var service = Create();
        await service.LoadAsync();
        for (var i = 0; i < 12; i++)
        {
            service.Touch(PathOf($"f{i}.pdf"));
        }

        Assert.Equal(12, service.ForStartView().Count);
        Assert.Equal(10, service.ForPalette(10).Count);
        Assert.Equal("f11.pdf", service.ForStartView()[0].Name);
    }

    [Fact]
    public async Task ForStartViewHoldsEveryEntryWithItsPin()
    {
        var service = Create();
        await service.LoadAsync();
        for (var i = 0; i < 12; i++)
        {
            service.Touch(PathOf($"f{i}.pdf"));
        }

        Assert.True(service.SetPinned(PathOf("f3.pdf"), true));

        var list = service.ForStartView();
        Assert.Equal(12, list.Count);
        Assert.Equal("f11.pdf", list[0].Name);
        Assert.Equal(["f3.pdf"], list.Where(f => f.Pinned).Select(f => f.Name));
        Assert.Equal(PathOf("f3.pdf"), list.Single(f => f.Pinned).Path);
    }

    [Fact]
    public async Task SetPinnedIsWrittenAndRaisesChanged()
    {
        var first = Create();
        await first.LoadAsync();
        first.Touch(PathOf("a.pdf"));
        first.Touch(PathOf("b.pdf"));
        var changed = 0;
        first.Changed += () => changed++;

        Assert.True(first.SetPinned(PathOf("a.pdf"), true));
        await first.FlushAsync();

        Assert.Equal(1, changed);
        var second = Create();
        await second.LoadAsync();
        Assert.Equal(["a.pdf"], second.ForStartView().Where(f => f.Pinned).Select(f => f.Name));

        // An unknown file is refused and changes nothing.
        changed = 0;
        Assert.False(first.SetPinned(PathOf("unknown.pdf"), true));
        Assert.Equal(0, changed);
    }

    [Fact]
    public async Task APinBeyondTheLimitIsRefusedAndChangesNothing()
    {
        var service = Create();
        await service.LoadAsync();
        for (var i = 0; i <= RecentFiles.MaxPinned; i++)
        {
            service.Touch(PathOf($"f{i}.pdf"));
        }

        for (var i = 0; i < RecentFiles.MaxPinned; i++)
        {
            Assert.True(service.SetPinned(PathOf($"f{i}.pdf"), true));
        }

        var changed = 0;
        service.Changed += () => changed++;

        Assert.False(service.SetPinned(PathOf($"f{RecentFiles.MaxPinned}.pdf"), true));

        Assert.Equal(0, changed);
        Assert.Equal(RecentFiles.MaxPinned, service.ForStartView().Count(f => f.Pinned));
        Assert.DoesNotContain(service.ForStartView(), f => f.Pinned && f.Name == $"f{RecentFiles.MaxPinned}.pdf");
    }

    [Fact]
    public async Task APinBeforeTheLoadIsAppliedAfterIt()
    {
        var seed = Create();
        await seed.LoadAsync();
        seed.Touch(PathOf("a.pdf"));
        seed.Touch(PathOf("b.pdf"));
        await seed.FlushAsync();

        var service = Create();
        Assert.True(service.SetPinned(PathOf("a.pdf"), true));
        Assert.Empty(service.ForStartView());

        await service.LoadAsync();
        await service.FlushAsync();

        Assert.Equal(["a.pdf"], service.ForStartView().Where(f => f.Pinned).Select(f => f.Name));
        var again = Create();
        await again.LoadAsync();
        Assert.Equal(["a.pdf"], again.ForStartView().Where(f => f.Pinned).Select(f => f.Name));
    }
}
