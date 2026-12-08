using Avalonia.Input;

namespace Raffica.Shell.Frame;

/// <summary>A shortcut that macOS keeps for itself, with what it does there.</summary>
public sealed record ReservedShortcut(Key Key, KeyModifiers Modifiers, string Meaning);

/// <summary>
/// The shortcuts macOS reserves (the app never gets them, or taking them would surprise the user). Every app audits its command catalog and its
/// search key against this list so that neither lands on one.
/// </summary>
public static class ReservedShortcuts
{
    private const KeyModifiers Cmd = KeyModifiers.Meta;
    private const KeyModifiers Shift = KeyModifiers.Shift;
    private const KeyModifiers Alt = KeyModifiers.Alt;
    private const KeyModifiers Ctrl = KeyModifiers.Control;

    /// <summary>The reserved shortcuts on macOS.</summary>
    public static IReadOnlyList<ReservedShortcut> MacOs { get; } =
    [
        new(Key.H, Cmd, "Hide the app"),
        new(Key.H, Alt | Cmd, "Hide the other apps"),
        new(Key.M, Cmd, "Minimize the window"),
        new(Key.Q, Cmd, "Quit the app"),
        new(Key.Q, Shift | Cmd, "Log out"),
        new(Key.Tab, Cmd, "Switch app"),
        new(Key.Space, Cmd, "Spotlight"),
        new(Key.OemTilde, Cmd, "Switch window of the app"),
        new(Key.F, Ctrl | Cmd, "Full screen"),
        new(Key.D3, Shift | Cmd, "Screenshot of the screen"),
        new(Key.D4, Shift | Cmd, "Screenshot of a selection"),
        new(Key.D5, Shift | Cmd, "Screenshot and recording options"),
    ];

    /// <summary>Whether the key with exactly these modifiers is one of the shortcuts macOS reserves.</summary>
    public static bool IsReserved(Key key, KeyModifiers modifiers) => MacOs.Any(r => r.Key == key && r.Modifiers == modifiers);
}
