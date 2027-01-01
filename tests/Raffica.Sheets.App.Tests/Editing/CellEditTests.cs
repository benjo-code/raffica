using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.SheetsApp.Tests.Editing;

public sealed class CellEditTests
{
    [Fact]
    public void EveryChangeIsToldOnceAndAnEqualOneNot()
    {
        var edit = Edit(string.Empty);
        var told = 0;
        edit.Changed += () => told++;
        edit.Set("ab", 1);
        Assert.Equal(("ab", 1, 1), (edit.Text, edit.Caret, told));
        edit.Set("ab", 1);
        Assert.Equal(1, told);
        edit.Caret = 9;
        Assert.Equal((2, 2), (edit.Caret, told));
        edit.Text = "a";
        Assert.Equal((1, 3), (edit.Caret, told));
    }

    [Fact]
    public void AReferenceThatIsPointedAtReplacesTheOneBefore()
    {
        var edit = Edit("=2*");
        Assert.True(edit.WantsReference);
        edit.Point("B2");
        Assert.Equal(("=2*B2", 5, EntryMode.Point), (edit.Text, edit.Caret, edit.Mode));
        edit.Point("B2:C9");
        Assert.Equal(("=2*B2:C9", 8), (edit.Text, edit.Caret));
        Assert.True(edit.WantsReference);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TypingEndsThePointing(bool isEdited)
    {
        var mode = isEdited ? EntryMode.Edit : EntryMode.Enter;
        var edit = Edit("=", mode);
        edit.Point("B2");
        edit.Set("=B2+", 4);
        Assert.Equal((mode, true), (edit.Mode, edit.WantsReference));
        edit.Point("C3");
        Assert.Equal("=B2+C3", edit.Text);

        // A caret that goes elsewhere leaves the reference as it is.
        edit.Caret = 1;
        Assert.Equal((mode, false), (edit.Mode, edit.WantsReference));
    }

    [Fact]
    public void F4OnAPointedRangeTurnsBothOfItsCorners()
    {
        var edit = Edit("=SUM(");
        edit.Point("Data!A1:B2");
        edit.Cycle();
        Assert.Equal(("=SUM(Data!$A$1:$B$2", EntryMode.Point), (edit.Text, edit.Mode));
        edit.Cycle();
        Assert.Equal("=SUM(Data!A$1:B$2", edit.Text);

        // Another place still takes its place.
        edit.Point("C3");
        Assert.Equal("=SUM(C3", edit.Text);
    }

    [Fact]
    public void F2GoesBetweenTypingAndEditing()
    {
        var edit = Edit("a");
        edit.Switch();
        Assert.Equal(EntryMode.Edit, edit.Mode);
        edit.Switch();
        Assert.Equal(EntryMode.Enter, edit.Mode);
        edit.Text = "=";
        edit.Point("A1");
        edit.Switch();
        Assert.Equal((EntryMode.Edit, false), (edit.Mode, edit.WantsReference));
    }

    [Fact]
    public void AnEditedTextStaysEdited()
    {
        var edit = Edit("a");
        edit.EditText();
        edit.EditText();
        Assert.Equal(EntryMode.Edit, edit.Mode);
    }

    [Fact]
    public void PendingEntriesShowTheLastOneOfACellUntilItIsDone()
    {
        var pending = new PendingEntries();
        var (a1, b2) = (new CellRef(0, 0), new CellRef(1, 1));
        var first = pending.Add(Nth(0), [new CellRange(a1, a1)], "1");
        var second = pending.Add(Nth(0), [new CellRange(a1, b2)], "2");
        Assert.Equal(("2", "2", null), (pending.TextAt(Nth(0), a1), pending.TextAt(Nth(0), b2), pending.TextAt(Nth(1), a1)));
        pending.Remove(second);
        Assert.Equal(("1", null), (pending.TextAt(Nth(0), a1), pending.TextAt(Nth(0), b2)));
        pending.Remove(first);
        pending.Remove(first);
        Assert.True(pending.IsEmpty);
    }

    private static CellEdit Edit(string text, EntryMode mode = EntryMode.Enter) => new(Nth(0), default, string.Empty, text, mode);
}
