using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Input;

namespace Raffica.Hosting.Input;

/// <summary>
/// The character of a key on the keyboard of the user, for shortcuts that are a character and no key, such as Ctrl and the semicolon. A key event says it itself on Linux and macOS; on Windows
/// it says none while Ctrl is held, so the layout is asked.
/// </summary>
internal static partial class KeyboardLayout
{
    private const uint ToCharacter = 2;

    // The state that VkKeyScanEx gives in its upper byte.
    private const int WithShift = 1;

    /// <summary>What a key press types, without the modifiers of a shortcut; null when nobody knows.</summary>
    /// <param name="candidates">The characters that somebody asks for. Any other one comes as the key types it without Shift, which tells that it is none of these.</param>
    public static string? SymbolOf(KeyEventArgs e, string candidates)
    {
        ArgumentNullException.ThrowIfNull(e);
        return e.KeySymbol is { Length: > 0 } symbol && !char.IsControl(symbol[0]) ? symbol
            : OperatingSystem.IsWindows() ? SymbolOf(e.Key, e.KeyModifiers.HasFlag(KeyModifiers.Shift), candidates)
            : null;
    }

    /// <summary>What a key types on the keyboard that the thread has now; null for a key that types nothing.</summary>
    [SupportedOSPlatform("windows")]
    internal static string? SymbolOf(Key key, bool shift, string candidates)
    {
        if (VirtualKeyOf(key) is not { } code)
        {
            return null;
        }

        var layout = GetKeyboardLayout(0);
        foreach (var candidate in candidates)
        {
            var typed = VkKeyScanEx(candidate, layout);
            if (typed != -1 && (typed & 0xFF) == code && ((typed >> 8) & 0xFF) == (shift ? WithShift : 0))
            {
                return candidate.ToString();
            }
        }

        // The top bit says that it is a dead key.
        var plain = (char)(MapVirtualKeyEx(code, ToCharacter, layout) & 0xFFFF);
        return plain == 0 ? null : plain.ToString();
    }

    private static uint? VirtualKeyOf(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => (uint)(0x30 + (key - Key.D0)),
        >= Key.A and <= Key.Z => (uint)(0x41 + (key - Key.A)),
        Key.OemSemicolon => 0xBA,
        Key.OemPlus => 0xBB,
        Key.OemComma => 0xBC,
        Key.OemMinus => 0xBD,
        Key.OemPeriod => 0xBE,
        Key.OemQuestion => 0xBF,
        Key.OemTilde => 0xC0,
        Key.OemOpenBrackets => 0xDB,
        Key.OemPipe => 0xDC,
        Key.OemCloseBrackets => 0xDD,
        Key.OemQuotes => 0xDE,
        Key.Oem8 => 0xDF,
        Key.OemBackslash => 0xE2,
        _ => null,
    };

    [LibraryImport("user32.dll", EntryPoint = "VkKeyScanExW")]
    private static partial short VkKeyScanEx(ushort character, nint layout);

    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
    private static partial uint MapVirtualKeyEx(uint code, uint kind, nint layout);

    [LibraryImport("user32.dll")]
    private static partial nint GetKeyboardLayout(uint thread);
}
