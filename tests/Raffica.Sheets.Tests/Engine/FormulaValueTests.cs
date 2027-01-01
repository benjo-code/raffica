using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

public sealed class FormulaValueTests
{
    [Fact]
    public void TheDefaultIsAnEmptyScalar()
    {
        FormulaValue value = default;
        Assert.Equal(FormulaValueKind.Scalar, value.Kind);
        Assert.Equal(CellKind.Empty, value.Scalar.Kind);
    }

    [Fact]
    public void EachKindHoldsItsContent()
    {
        var range = new CellRange(new CellRef(1, 2), new CellRef(3, 4));
        var reference = FormulaValue.OfReference(Nth(2), range);
        Assert.Equal((FormulaValueKind.Reference, Nth(2), range), (reference.Kind, reference.Sheet, reference.Range));
        Assert.Equal(CellValue.Num(1), FormulaValue.Of(CellValue.Num(1)).Scalar);
        Assert.Equal(CellError.Calc, FormulaValue.Error(CellError.Calc).Scalar.Error);
        Assert.Equal(FormulaValueKind.Omitted, FormulaValue.Omitted.Kind);
        Assert.True(ValueArray.TryCreate(2, 3, out var array));
        Assert.Same(array, FormulaValue.Of(array).Array);
    }

    [Fact]
    public void AnotherKindIsNotReadAsOne()
    {
        Assert.Throws<InvalidOperationException>(() => FormulaValue.Omitted.Scalar);
        Assert.Throws<InvalidOperationException>(() => FormulaValue.Omitted.Array);
        Assert.Throws<InvalidOperationException>(() => FormulaValue.Omitted.Range);
        Assert.Throws<InvalidOperationException>(() => FormulaValue.Omitted.Sheet);
    }

    [Fact]
    public void AnArrayKeepsItsValuesByRowAndColumn()
    {
        Assert.True(ValueArray.TryCreate(2, 3, out var array));
        array[1, 2] = CellValue.Num(7);
        Assert.Equal((2, 3), (array.Rows, array.Columns));
        Assert.Equal(CellValue.Num(7), array[1, 2]);
        Assert.Equal(CellKind.Empty, array[0, 0].Kind);
        Assert.Throws<ArgumentOutOfRangeException>(() => array[0, 3]);
    }

    [Theory]
    [InlineData(10_000_001, 1)]
    [InlineData(1_048_576, 16_384)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public void AnArrayOverTheLimitIsNotMade(int rows, int columns)
    {
        Assert.False(ValueArray.TryCreate(rows, columns, out var array));
        Assert.Null(array);
    }

    [Fact]
    public void AnEmptyArrayIsAMistake() => Assert.Throws<ArgumentOutOfRangeException>(() => ValueArray.TryCreate(0, 1, out _));
}
