using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Model;

public sealed class CellRefTests
{
    [Theory]
    [InlineData("A1", 0, 0)]
    [InlineData("B3", 2, 1)]
    [InlineData("Z1", 0, 25)]
    [InlineData("AA10", 9, 26)]
    [InlineData("ZZ1", 0, 701)]
    [InlineData("AAA1", 0, 702)]
    [InlineData("XFD1048576", 1_048_575, 16_383)]
    public void A1RoundTrips(string a1, int row, int col)
    {
        Assert.True(CellRef.TryParse(a1, out var cell));
        Assert.Equal(new CellRef(row, col), cell);
        Assert.Equal(a1, cell.ToString());
    }

    [Theory]
    [InlineData("XFE1")]
    [InlineData("A0")]
    [InlineData("A01")]
    [InlineData("A1048577")]
    [InlineData("A99999999999")]
    [InlineData("AAAAAAAAAA1")]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("1")]
    [InlineData("1A")]
    [InlineData("A1B")]
    [InlineData("A 1")]
    [InlineData("$A$1")]
    [InlineData("Ä1")]
    [InlineData("A١")]
    public void WhatIsNoCellOfASheetIsRejected(string a1)
    {
        Assert.False(CellRef.TryParse(a1, out var cell));
        Assert.Equal(default, cell);
        Assert.False(CellRange.TryParse(a1, out _));
    }

    [Fact]
    public void LowerCaseLettersAreRead()
    {
        Assert.True(CellRef.TryParse("xfd7", out var cell));
        Assert.Equal("XFD7", cell.ToString());
    }

    [Theory]
    [InlineData("A1:C4", "A1:C4")]
    [InlineData("B2", "B2")]
    [InlineData("B2:B2", "B2")]
    [InlineData("C4:A1", "A1:C4")]
    [InlineData("A4:C1", "A1:C4")]
    public void ARangeRoundTripsWithItsCornersInOrder(string text, string expected)
    {
        Assert.True(CellRange.TryParse(text, out var range));
        Assert.Equal(expected, range.ToString());
    }

    [Theory]
    [InlineData("A1:")]
    [InlineData(":A1")]
    [InlineData("A1:B2:C3")]
    [InlineData("A:C")]
    [InlineData("A1:XFE1")]
    public void WhatIsNoRangeIsRejected(string text)
    {
        Assert.False(CellRange.TryParse(text, out _));
    }

    [Fact]
    public void ARangeContainsItsCornersAndNothingOutside()
    {
        var range = new CellRange(new CellRef(1, 1), new CellRef(3, 2));

        Assert.True(range.Contains(new CellRef(1, 1)));
        Assert.True(range.Contains(new CellRef(3, 2)));
        Assert.False(range.Contains(new CellRef(0, 1)));
        Assert.False(range.Contains(new CellRef(4, 1)));
        Assert.False(range.Contains(new CellRef(1, 0)));
        Assert.False(range.Contains(new CellRef(1, 3)));
    }
}
