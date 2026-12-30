using Avalonia.Input;
using Raffica.Sheets.Grid;

namespace Raffica.Sheets.Editing;

/// <summary>How the keys act on an entry that is open.</summary>
internal enum EntryMode
{
    /// <summary>Something is typed over the cell: the arrows end it.</summary>
    Enter,

    /// <summary>The text is edited, after F2 or a click into it: the arrows move in it.</summary>
    Edit,

    /// <summary>The reference at the caret was chosen in the cells, and another choice takes its place.</summary>
    Point,
}

/// <summary>Where the input goes when an entry ends.</summary>
internal enum EntryEnd
{
    Down,
    Up,
    Right,
    Left,

    /// <summary>Nowhere.</summary>
    Stay,

    /// <summary>Nowhere, and the text goes into every selected cell.</summary>
    Fill,
}

internal enum EntryStep
{
    /// <summary>The key belongs to the text box.</summary>
    None,
    End,
    Cancel,

    /// <summary>A line break in the text.</summary>
    Break,

    /// <summary>The next form of the reference at the caret.</summary>
    Cycle,

    /// <summary>From typing to editing and back.</summary>
    Switch,

    /// <summary>A move in the cells: it chooses a reference, or ends the entry and then moves.</summary>
    Move,
}

/// <summary>What a key press asks of an entry.</summary>
internal readonly record struct EntryAction(EntryStep Step, EntryEnd End = EntryEnd.Stay, GridMove Move = default);

/// <summary>What the text of an entry begins with that a key opens.</summary>
internal enum EntryOpening
{
    /// <summary>The content of the cell.</summary>
    Edit,

    /// <summary>Nothing.</summary>
    Empty,
}

/// <summary>The keys of an entry, as Excel has them. Those of the grid are in <see cref="GridKeys"/>, those of commands in the catalog of the window.</summary>
internal static class EntryKeys
{
    private const KeyModifiers Relevant = KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta;
    private const KeyModifiers AltGr = KeyModifiers.Control | KeyModifiers.Alt;

    /// <param name="symbol">The character of the key press: with it Ctrl and Alt are AltGr.</param>
    /// <param name="macOs">Whether Cmd stands for Ctrl.</param>
    public static EntryAction For(Key key, KeyModifiers modifiers, string? symbol, EntryMode mode, bool macOs)
    {
        modifiers &= Relevant;
        if (IsTyped(modifiers, symbol))
        {
            return default;
        }

        switch (key)
        {
            case Key.Enter:
                return modifiers switch
                {
                    KeyModifiers.None => new EntryAction(EntryStep.End, EntryEnd.Down),
                    KeyModifiers.Shift => new EntryAction(EntryStep.End, EntryEnd.Up),
                    KeyModifiers.Alt => new EntryAction(EntryStep.Break),
                    AltGr when macOs => new EntryAction(EntryStep.Break),
                    KeyModifiers.Control => new EntryAction(EntryStep.End, EntryEnd.Fill),
                    KeyModifiers.Meta when macOs => new EntryAction(EntryStep.End, EntryEnd.Fill),
                    _ => new EntryAction(EntryStep.End),
                };
            case Key.Tab:
                return modifiers switch
                {
                    KeyModifiers.None => new EntryAction(EntryStep.End, EntryEnd.Right),
                    KeyModifiers.Shift => new EntryAction(EntryStep.End, EntryEnd.Left),
                    _ => default,
                };
            case Key.Escape:
                return new EntryAction(EntryStep.Cancel);
            case Key.F4 when modifiers == KeyModifiers.None:
                return new EntryAction(EntryStep.Cycle);
            case Key.F2 when modifiers == KeyModifiers.None:
                return new EntryAction(EntryStep.Switch);
            case Key.Space:
                return default;
            default:
                return mode != EntryMode.Edit && GridKeys.For(key, modifiers, macOs) is { } move ? new EntryAction(EntryStep.Move, Move: move) : default;
        }
    }

    /// <summary>What a key press in the cells opens an entry with, null for one that opens none. A typed character comes as text and not here.</summary>
    public static EntryOpening? Opens(Key key, KeyModifiers modifiers, string? symbol, bool macOs)
    {
        modifiers &= Relevant;
        return IsTyped(modifiers, symbol) ? null : (key, modifiers) switch
        {
            (Key.F2, KeyModifiers.None) => EntryOpening.Edit,
            (Key.U, KeyModifiers.Control) when macOs => EntryOpening.Edit,
            (Key.Back, KeyModifiers.None) => EntryOpening.Empty,
            _ => null,
        };
    }

    private static bool IsTyped(KeyModifiers modifiers, string? symbol) => (modifiers & AltGr) == AltGr && symbol is { Length: > 0 } && !char.IsControl(symbol[0]);
}
