using System.Reflection;
using Avalonia.Platform.Storage;
using Xunit;

namespace Raffica.Hosting.Tests;

public sealed class PickerStartTests
{
    /// <summary>A folder object no test calls into: only its identity is looked at.</summary>
    public class FolderProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new NotSupportedException();
    }

    private static IStorageFolder NewFolder() => DispatchProxy.Create<IStorageFolder, FolderProxy>();

    [Fact]
    public async Task AFolderThatIsNotThereGivesNoStartLocationAndIsNotOpened()
    {
        var opened = 0;

        var start = await PickerStart.ResolveAsync(
            "missing",
            _ => false,
            _ =>
            {
                opened++;
                return Task.FromResult<IStorageFolder?>(NewFolder());
            });

        Assert.Null(start);
        Assert.Equal(0, opened);
    }

    [Fact]
    public async Task AFolderThatIsThereGivesTheStartLocationOfTheProvider()
    {
        var folder = NewFolder();
        string? asked = null;

        var start = await PickerStart.ResolveAsync(
            "present",
            _ => true,
            path =>
            {
                asked = path;
                return Task.FromResult<IStorageFolder?>(folder);
            });

        Assert.Same(folder, start);
        Assert.Equal("present", asked);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task NoFolderGivesNoStartLocationWithoutAnyCheck(string? folder)
    {
        var calls = 0;

        var start = await PickerStart.ResolveAsync(
            folder,
            _ =>
            {
                calls++;
                return true;
            },
            _ =>
            {
                calls++;
                return Task.FromResult<IStorageFolder?>(NewFolder());
            });

        Assert.Null(start);
        Assert.Equal(0, calls);
    }
}
