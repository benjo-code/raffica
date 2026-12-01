using Avalonia.Input;
using Raffica.Shell.Frame;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>The one list of the shortcuts macOS keeps for itself, and the search keys of the frame against it.</summary>
public sealed class ReservedShortcutsTests
{
    private const KeyModifiers Cmd = KeyModifiers.Meta;
    private const KeyModifiers Shift = KeyModifiers.Shift;

    [Fact]
    public void AShortcutIsReservedOnlyWithExactlyTheModifiersOfTheList()
    {
        Assert.NotEmpty(ReservedShortcuts.MacOs);
        Assert.All(ReservedShortcuts.MacOs, r => Assert.True(ReservedShortcuts.IsReserved(r.Key, r.Modifiers), r.Meaning));
        Assert.True(ReservedShortcuts.IsReserved(Key.Q, Cmd));
        Assert.True(ReservedShortcuts.IsReserved(Key.Q, Shift | Cmd));
        Assert.False(ReservedShortcuts.IsReserved(Key.Q, Cmd | KeyModifiers.Alt));
        Assert.False(ReservedShortcuts.IsReserved(Key.Q, KeyModifiers.Control));
        Assert.False(ReservedShortcuts.IsReserved(Key.K, Cmd));
    }

    [Theory]
    [InlineData(SearchShortcut.CtrlK)]
    [InlineData(SearchShortcut.AltQ)]
    public void NoSearchShortcutIsReservedOnMacOs(SearchShortcut shortcut)
    {
        var gesture = FrameKeys.GestureOf(shortcut, Cmd, macOs: true);

        Assert.False(ReservedShortcuts.IsReserved(gesture.Key, gesture.KeyModifiers));
    }
}
