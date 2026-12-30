using System.Globalization;
using System.Text;
using Avalonia.Input;

namespace Raffica.Shell.Localization;

/// <summary>
/// Writes shortcuts the way the UI language and the platform read them: <c>Ctrl+K</c> in English, <c>Strg+K</c> in German
/// (<c>Umschalt</c>, <c>Entf</c>, <c>Eingabe</c>), and on macOS symbols without a separator in both languages
/// (<c>⌃⌥⇧⌘K</c>: Ctrl, Option, Shift, Command, in this order whatever order a text names them; elsewhere the order of the
/// text stays). A name that is not known passes through unchanged. The names come from
/// the string resources (<c>KeyCtrl</c>, <c>KeyShift</c>, <c>KeyAlt</c>, <c>KeyCmd</c>, <c>KeyOption</c>, <c>KeyEsc</c>,
/// <c>KeyDelete</c>, <c>KeyEnter</c>); no reflection.
/// </summary>
public static class KeyNames
{
    private const string MacCtrl = "⌃";
    private const string MacShift = "⇧";

    /// <summary>The modifier an app uses for its everyday commands: Command on macOS, Ctrl elsewhere.</summary>
    public static KeyModifiers CommandModifier => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>The gesture as text for the platform of the process.</summary>
    public static string Format(KeyGesture gesture, CultureInfo ui) => Format(gesture, ui, OperatingSystem.IsMacOS());

    /// <summary>A shortcut written with English names (<c>Ctrl+Shift+E</c>) as text for the platform of the process.</summary>
    public static string Format(string shortcut, CultureInfo ui) => Format(shortcut, ui, OperatingSystem.IsMacOS());

    internal static string Format(KeyGesture gesture, CultureInfo ui, bool macOs)
    {
        ArgumentNullException.ThrowIfNull(gesture);
        var parts = new List<string>(5);
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        // The colon is this key with Shift, and its name says so.
        var isColon = gesture is { Key: Key.OemSemicolon } && gesture.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Shift) && !isColon)
        {
            parts.Add("Shift");
        }

        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Meta))
        {
            parts.Add("Meta");
        }

        if (gesture.Key != Key.None)
        {
            parts.Add(isColon ? ":" : KeyToken(gesture.Key));
        }

        return Join(parts, ui, macOs);
    }

    /// <summary>A shortcut written with English names as text for the given platform, whatever platform the process runs on (the help card, tests).</summary>
    public static string Format(string shortcut, CultureInfo ui, bool macOs)
    {
        ArgumentNullException.ThrowIfNull(shortcut);
        if (shortcut.Length == 0)
        {
            return string.Empty;
        }

        return Join(Tokens(shortcut), ui, macOs);
    }

    /// <summary>
    /// A shortcut written with English names as a gesture, which <see cref="Format(KeyGesture, CultureInfo)"/> writes like the text itself; null when it names no key or one that is not known. A digit is the key of that
    /// digit (<see cref="KeyGesture.Parse"/> reads it as the number of a key).
    /// </summary>
    public static KeyGesture? Parse(string shortcut)
    {
        ArgumentNullException.ThrowIfNull(shortcut);
        var modifiers = KeyModifiers.None;
        var key = Key.None;
        foreach (var token in Tokens(shortcut))
        {
            var modifier = MacPlace(token) switch
            {
                0 => KeyModifiers.Control,
                1 => KeyModifiers.Alt,
                2 => KeyModifiers.Shift,
                3 => KeyModifiers.Meta,
                _ => KeyModifiers.None,
            };
            if (modifier != KeyModifiers.None)
            {
                modifiers |= modifier;
            }
            else if (key != Key.None || (key = KeyOf(token)) == Key.None)
            {
                return null;
            }
            else if (token == ":")
            {
                modifiers |= KeyModifiers.Shift;
            }
        }

        return key == Key.None ? null : new KeyGesture(key, modifiers);
    }

    private static List<string> Tokens(string shortcut)
    {
        // "Ctrl++" ends in the plus key itself.
        var plusKey = shortcut.EndsWith('+');
        var parts = (plusKey ? shortcut[..^1] : shortcut).Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        if (plusKey)
        {
            parts.Add("+");
        }

        return parts;
    }

    private static string Join(List<string> parts, CultureInfo ui, bool macOs)
    {
        var text = new StringBuilder();
        foreach (var part in macOs ? parts.OrderBy(MacPlace) : parts.AsEnumerable())
        {
            if (text.Length > 0 && !macOs)
            {
                text.Append('+');
            }

            text.Append(Name(part, ui, macOs));
        }

        return text.ToString();
    }

    // The one order macOS writes modifiers in (⌃⌥⇧⌘); everything else follows them in the order it came (the sort is stable).
    private static int MacPlace(string token) => token.ToLowerInvariant() switch
    {
        "ctrl" or "control" => 0,
        "alt" or "option" => 1,
        "shift" => 2,
        "meta" or "cmd" or "command" => 3,
        _ => 4,
    };

    private static string Name(string token, CultureInfo ui, bool macOs) => token.ToLowerInvariant() switch
    {
        "ctrl" or "control" => macOs ? MacCtrl : ShellStrings.GetIn("KeyCtrl", ui),
        "shift" => macOs ? MacShift : ShellStrings.GetIn("KeyShift", ui),
        "alt" or "option" => ShellStrings.GetIn(macOs ? "KeyOption" : "KeyAlt", ui),
        "meta" or "cmd" or "command" => macOs ? ShellStrings.GetIn("KeyCmd", ui) : token,
        "esc" or "escape" => ShellStrings.GetIn("KeyEsc", ui),
        "delete" or "del" => ShellStrings.GetIn("KeyDelete", ui),
        "enter" or "return" => ShellStrings.GetIn("KeyEnter", ui),
        _ => token,
    };

    private static string KeyToken(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        Key.OemPlus => "+",
        Key.OemMinus => "-",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemSemicolon => ";",
        Key.OemOpenBrackets => "[",
        Key.OemCloseBrackets => "]",

        // These keys have two names in the enumeration; which one ToString takes is open.
        Key.PageUp => "PageUp",
        Key.PageDown => "PageDown",
        Key.Enter => "Enter",
        _ => key.ToString(),
    };

    // The key a token of a shortcut text names: the reverse of KeyToken, with the other names of the keys that Name knows.
    private static Key KeyOf(string token) => token.ToLowerInvariant() switch
    {
        [>= '0' and <= '9' and var digit] => Key.D0 + (digit - '0'),
        "+" => Key.OemPlus,
        "-" => Key.OemMinus,
        "," => Key.OemComma,
        "." => Key.OemPeriod,
        ";" or ":" => Key.OemSemicolon,
        "[" => Key.OemOpenBrackets,
        "]" => Key.OemCloseBrackets,
        "esc" => Key.Escape,
        "del" => Key.Delete,
        _ => !char.IsAsciiDigit(token[0]) && Enum.TryParse<Key>(token, ignoreCase: true, out var key) ? key : Key.None,
    };
}
