using System.Collections.ObjectModel;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Xunit;

namespace Raffica.SheetsApp.Tests.Reading;

public sealed class ViewFactsTests
{
    // What is asked about a view and what is said to be known of it are the same cells.
    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(0, 0, 2, 0)]
    [InlineData(0, 0, 0, 3)]
    [InlineData(1, 1, 3, 2)]
    [InlineData(0, 0, 8, 8)]
    public void TheCellsThatAreKnownAreThoseThatWereAskedAbout(int fromRow, int fromCol, int toRow, int toCol)
    {
        var frozen = (new CellRef(fromRow, fromCol), new CellRef(toRow, toCol));
        var facts = new ViewFacts(new CellRange(new CellRef(5, 6), new CellRef(9, 8)), ReadOnlyDictionary<CellRef, CellMark>.Empty);
        var parts = ViewFacts.Parts(facts.Area, frozen);
        for (var row = 0; row < 12; row++)
        {
            for (var col = 0; col < 12; col++)
            {
                var cell = new CellRef(row, col);
                Assert.Equal((cell, parts.Any(part => part.Contains(cell))), (cell, facts.Tells(cell, frozen)));
                Assert.False(ViewFacts.None.Tells(cell, frozen));
                Assert.True(ViewFacts.AllCurrent.Tells(cell, frozen));
            }
        }

        Assert.Equal((false, false, true), (facts.IsAllCurrent, ViewFacts.None.IsAllCurrent, ViewFacts.AllCurrent.IsAllCurrent));
    }
}
