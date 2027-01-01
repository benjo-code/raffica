using Avalonia.Input;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Grid;
using Xunit;

namespace Raffica.SheetsApp.Tests.Editing;

public sealed class EntryKeysTests
{
    private const KeyModifiers AltGr = KeyModifiers.Control | KeyModifiers.Alt;

    [Theory]
    [InlineData(Key.Enter, KeyModifiers.None, nameof(EntryEnd.Down))]
    [InlineData(Key.Enter, KeyModifiers.Shift, nameof(EntryEnd.Up))]
    [InlineData(Key.Tab, KeyModifiers.None, nameof(EntryEnd.Right))]
    [InlineData(Key.Tab, KeyModifiers.Shift, nameof(EntryEnd.Left))]
    [InlineData(Key.Enter, KeyModifiers.Control, nameof(EntryEnd.Fill))]
    [InlineData(Key.Enter, KeyModifiers.Control | KeyModifiers.Shift, nameof(EntryEnd.Stay))]
    public void EnterAndTabEndAnEntryInEveryMode(Key key, KeyModifiers modifiers, string end)
    {
        foreach (var mode in Enum.GetValues<EntryMode>())
        {
            Assert.Equal(new EntryAction(EntryStep.End, Enum.Parse<EntryEnd>(end)), EntryKeys.For(key, modifiers, null, mode, macOs: false));
        }
    }

    [Theory]
    [InlineData(Key.Escape, KeyModifiers.None, nameof(EntryStep.Cancel))]
    [InlineData(Key.Enter, KeyModifiers.Alt, nameof(EntryStep.Break))]
    [InlineData(Key.F4, KeyModifiers.None, nameof(EntryStep.Cycle))]
    [InlineData(Key.F2, KeyModifiers.None, nameof(EntryStep.Switch))]
    [InlineData(Key.A, KeyModifiers.None, nameof(EntryStep.None))]
    [InlineData(Key.A, KeyModifiers.Control, nameof(EntryStep.None))]
    [InlineData(Key.F4, KeyModifiers.Alt, nameof(EntryStep.None))]
    [InlineData(Key.Tab, KeyModifiers.Control, nameof(EntryStep.None))]
    [InlineData(Key.Delete, KeyModifiers.None, nameof(EntryStep.None))]
    public void TheOtherKeysOfAnEntry(Key key, KeyModifiers modifiers, string step)
    {
        foreach (var mode in Enum.GetValues<EntryMode>())
        {
            Assert.Equal(step, EntryKeys.For(key, modifiers, null, mode, macOs: false).Step.ToString());
        }
    }

    [Theory]
    [InlineData(Key.Left, KeyModifiers.None, NavigationKey.Left)]
    [InlineData(Key.Down, KeyModifiers.Shift, NavigationKey.Down)]
    [InlineData(Key.Right, KeyModifiers.Control, NavigationKey.Right)]
    [InlineData(Key.Home, KeyModifiers.None, NavigationKey.Home)]
    [InlineData(Key.PageDown, KeyModifiers.None, NavigationKey.PageDown)]
    public void ArrowsMoveInTheCellsUnlessTheTextIsEdited(Key key, KeyModifiers modifiers, NavigationKey to)
    {
        var move = new GridMove(to, modifiers.HasFlag(KeyModifiers.Shift), modifiers.HasFlag(KeyModifiers.Control));
        Assert.Equal(new EntryAction(EntryStep.Move, Move: move), EntryKeys.For(key, modifiers, null, EntryMode.Enter, macOs: false));
        Assert.Equal(new EntryAction(EntryStep.Move, Move: move), EntryKeys.For(key, modifiers, null, EntryMode.Point, macOs: false));
        Assert.Equal(EntryStep.None, EntryKeys.For(key, modifiers, null, EntryMode.Edit, macOs: false).Step);
    }

    [Fact]
    public void SpaceIsTyped()
    {
        Assert.Equal(EntryStep.None, EntryKeys.For(Key.Space, KeyModifiers.Shift, " ", EntryMode.Enter, macOs: false).Step);
        Assert.Equal(EntryStep.None, EntryKeys.For(Key.Space, KeyModifiers.Control, null, EntryMode.Enter, macOs: false).Step);
    }

    [Theory]
    [InlineData(Key.Q, "@")]
    [InlineData(Key.E, "€")]
    [InlineData(Key.Enter, "x")]
    [InlineData(Key.Left, "x")]
    public void WhatAltGrTypesIsNoKey(Key key, string symbol)
    {
        Assert.Equal(EntryStep.None, EntryKeys.For(key, AltGr, symbol, EntryMode.Enter, macOs: false).Step);
        Assert.Null(EntryKeys.Opens(key, AltGr, symbol, macOs: false));
    }

    // A key without a character comes with a control character as its symbol on some systems.
    [Fact]
    public void AControlCharacterIsNoTypedOne() =>
        Assert.Equal(EntryStep.End, EntryKeys.For(Key.Enter, AltGr, "\r", EntryMode.Enter, macOs: false).Step);

    [Fact]
    public void OnAMacCommandStandsForControl()
    {
        Assert.Equal(EntryEnd.Fill, EntryKeys.For(Key.Enter, KeyModifiers.Meta, null, EntryMode.Enter, macOs: true).End);
        Assert.Equal(EntryEnd.Fill, EntryKeys.For(Key.Enter, KeyModifiers.Control, null, EntryMode.Enter, macOs: true).End);
        Assert.Equal(EntryStep.Break, EntryKeys.For(Key.Enter, KeyModifiers.Alt, "\r", EntryMode.Enter, macOs: true).Step);
        Assert.Equal(EntryStep.Break, EntryKeys.For(Key.Enter, KeyModifiers.Control | KeyModifiers.Alt, "\r", EntryMode.Enter, macOs: true).Step);
        Assert.True(EntryKeys.For(Key.Right, KeyModifiers.Meta, null, EntryMode.Enter, macOs: true).Move.Control);
        Assert.Equal(EntryOpening.Edit, EntryKeys.Opens(Key.U, KeyModifiers.Control, null, macOs: true));
    }

    [Theory]
    [InlineData(Key.F2, KeyModifiers.None, nameof(EntryOpening.Edit))]
    [InlineData(Key.Back, KeyModifiers.None, nameof(EntryOpening.Empty))]
    [InlineData(Key.F2, KeyModifiers.Shift, null)]
    [InlineData(Key.Back, KeyModifiers.Alt, null)]
    [InlineData(Key.U, KeyModifiers.Control, null)]
    [InlineData(Key.Delete, KeyModifiers.None, null)]
    public void TheKeysThatOpenAnEntry(Key key, KeyModifiers modifiers, string? opening) =>
        Assert.Equal(opening, EntryKeys.Opens(key, modifiers, null, macOs: false)?.ToString());

    [Fact]
    public void NoKeyThatOpensAnEntryDoesAnythingElse()
    {
        foreach (var (key, modifiers, macOs) in new[] { (Key.F2, KeyModifiers.None, false), (Key.Back, KeyModifiers.None, false), (Key.U, KeyModifiers.Control, true) })
        {
            Assert.NotNull(EntryKeys.Opens(key, modifiers, null, macOs));
            Assert.Null(GridKeys.For(key, modifiers, macOs));

            // F2 is the command for it too.
            var command = Raffica.Sheets.Commands.SheetsCommandCatalog.Find(key, modifiers, macOs ? KeyModifiers.Meta : KeyModifiers.Control);
            Assert.Equal(key == Key.F2 ? Raffica.Sheets.Commands.SheetsCommandIds.EditCell : null, command?.Id);
        }
    }
}
