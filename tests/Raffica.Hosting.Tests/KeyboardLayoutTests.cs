using Avalonia.Input;
using Raffica.Hosting.Input;
using Xunit;

namespace Raffica.Hosting.Tests;

public sealed class KeyboardLayoutTests
{
    private const string Candidates = ";:";

    [Fact]
    public void TheCharacterOfTheEventCountsUnlessItIsAControlCharacter()
    {
        Assert.Equal(";", KeyboardLayout.SymbolOf(Event(Key.OemComma, ";"), Candidates));

        // Ctrl and a letter are a control character, which nobody typed.
        if (!OperatingSystem.IsWindows())
        {
            Assert.Null(KeyboardLayout.SymbolOf(Event(Key.OemComma, "\u001b"), Candidates));
            Assert.Null(KeyboardLayout.SymbolOf(Event(Key.OemComma, null), Candidates));
        }
    }

    // Whatever keyboard the machine has: exactly one of its keys types each of these, and the others say something else or nothing.
    [Theory]
    [InlineData(";")]
    [InlineData(":")]
    public void OnWindowsTheLayoutSaysWhichKeyTypesACharacter(string character)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Only Windows asks the layout.");
            return;
        }

        var found = 0;
        foreach (var key in Enum.GetValues<Key>().Distinct())
        {
            found += KeyboardLayout.SymbolOf(key, shift: false, Candidates) == character ? 1 : 0;
            found += KeyboardLayout.SymbolOf(key, shift: true, Candidates) == character ? 1 : 0;
        }

        Assert.Equal(1, found);
        Assert.Null(KeyboardLayout.SymbolOf(Key.F5, shift: false, Candidates));
        Assert.Equal("A", KeyboardLayout.SymbolOf(Key.A, shift: false, Candidates));
    }

    private static KeyEventArgs Event(Key key, string? symbol) => new() { Key = key, KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift, KeySymbol = symbol };
}
