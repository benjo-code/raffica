using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>
/// Arguments that are left out, in every place of every function: none of them may end in an exception. What Excel gives for them is in testdata/sheets-functions. And
/// what happens when a function throws all the same.
/// </summary>
public sealed class OmittedArgumentTests
{
    // Left out, left out by a function that passes it on, and the empty value that is left of an empty cell.
    private static readonly string[] s_omitted = ["", "IF(TRUE,)", "IFERROR(1/0,)", "(IF(TRUE,))", "+IF(TRUE,)", "@IF(TRUE,)", "+D9", "D9", "IF({1,0},,)"];

    // What stands in the other places: a number, a text, an error, arrays and ranges.
    private static readonly string[] s_others = ["1", "\"a\"", "#DIV/0!", "{1,2}", "{1;2}", "{1,2;3,4}", "A1", "A1:A3", "A1:B3", "+D9", ""];

    // The formula alone, and where a function or operator takes it.
    private static readonly string[] s_around =
        ["{0}", "SUM({0},1)", "{0}+1", "-{0}", "ROWS({0})", "INDEX({0},1)", "MATCH(1,{0},0)", "XMATCH(1,{0})", "XLOOKUP(1,{0},{0})", "VLOOKUP(1,{0},1)", "IFERROR({0},{0})", "IF(TRUE,{0})", "FILTER({0},{0},{0})"];

    [Fact]
    public void NoFunctionThrowsForAnArgumentThatIsLeftOut()
    {
        var book = CalcBook.With(("A1", 1), ("A2", 2), ("A3", "a"), ("B1", 3), ("B2", true));
        var evaluator = book.Evaluator;
        var (formulas, functions, throwing) = (0, 0, new SortedSet<string>(StringComparer.Ordinal));
        foreach (var function in FunctionTable.All)
        {
            var counts = Enumerable.Range(function.MinArguments, Math.Min(function.MaxArguments, function.MinArguments + 4) - function.MinArguments + 1)
                .Where(count => count > 0 && FunctionTable.Takes(function, count))
                .ToList();
            functions += counts.Count > 0 ? 1 : 0;
            foreach (var (count, place, omitted, other) in
                from count in counts
                from place in Enumerable.Range(-1, count + 1)
                from omitted in s_omitted
                from other in place < 0 ? s_others[..1] : s_others
                select (count, place, omitted, other))
            {
                // Place -1 is all of them.
                var call = $"{function.Name}({string.Join(',', Enumerable.Range(0, count).Select(i => place < 0 || i == place ? omitted : other))})";
                foreach (var around in s_around)
                {
                    foreach (var isArray in (ReadOnlySpan<bool>)[true, false])
                    {
                        var before = evaluator.Failures;
                        evaluator.Evaluate(Nth(0), new CellRef(20, 5), string.Format(CultureInfo.InvariantCulture, around, call), isArray);
                        formulas++;
                        if (evaluator.Failures > before)
                        {
                            throwing.Add($"{function.Name}, {count} arguments, place {place}, in {around}");
                        }
                    }
                }
            }
        }

        Assert.True(throwing.Count == 0, $"{throwing.Count} throw:\n" + string.Join('\n', throwing.Take(50)));

        // All but NOW and TODAY, which take nothing.
        Assert.Equal(FunctionTable.All.Count - 2, functions);
        Assert.InRange(formulas, 100_000, int.MaxValue);
    }

    /// <summary>The formulas of the review of 5.3.1: after one of them the workbook could not be calculated any more.</summary>
    [Theory]
    [InlineData("MATCH(1,)", "#NA")]
    [InlineData("XMATCH(1,)", "#Value")]
    [InlineData("XLOOKUP(1,,A1)", "#Value")]
    [InlineData("VLOOKUP(1,,2)", "#NA")]
    [InlineData("INDEX(,1)", "#Value")]
    public void AnArrayThatIsLeftOutHasAValueAndTheRestIsCalculated(string formula, string expected)
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=" + formula).Fill("C1", "=A1+1").Open();

        book.Run();

        Assert.Equal($"B1={expected} Current, C1=2 Current", book.Show("B1", "C1"));
    }

    /// <summary>Excel does not take these, so no value can be right.</summary>
    [Theory]
    [InlineData("OFFSET(,1,1)")]
    [InlineData("COUNTIF(,1)")]
    [InlineData("COUNTIFS(A1:A3,1,,1)")]
    [InlineData("SUMIF(,1)")]
    [InlineData("SUMIF(A1:A3,1,)")]
    [InlineData("SUMIFS(,A1:A3,1)")]
    [InlineData("SUBTOTAL(9,)")]
    [InlineData("SUBTOTAL(9,A1:A3,)")]
    public void ARangeThatIsLeftOutIsRefused(string formula)
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=" + formula, 7).Open();

        book.EditAndRun("A1", 2);
        Assert.Equal(CellValue.Err(CellError.Name), CalcBook.With(("A1", 1)).One(formula));

        book.Changed("B1");
        book.Run();
        Assert.Equal("B1=7 Stale", book.Show("B1"));
    }

    [Fact]
    public void AFormulaThatThrowsIsStaleAndTheRestIsCalculated()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=NOW()+A1", 7).Fill("C1", "=B1+1", 8).Fill("D1", "=A1+1", 9).Fill("E1", "=NOW()").Open();
        book.Clock = () => throw new KeyNotFoundException("the text of a cell");
        book.Edit("A1", 2);

        Assert.True(book.Calculator.Run(() => false));

        Assert.Equal("B1=7 Stale, C1=8 Stale, D1=3 Current, E1=#Name Stale", book.Show("B1", "C1", "D1", "E1"));
        Assert.Equal(2, book.Calculator.Failures);
        Assert.False(book.Calculator.CachedValuesAreCurrent);

        // Not forgotten when the formulas are read again, and over once the fault is.
        book.Calculator.Reset();
        Assert.Equal(2, book.Calculator.Failures);
        book.Clock = null;
        book.Edit("A1", 3);
        Assert.True(book.Calculator.Run(() => false));
        Assert.Equal(2, book.Calculator.Failures);
        Assert.Equal(CellState.Current, book.State("C1"));
    }

    [Fact]
    public void AFullCalculationDoesNotTakeTheValueOfAFormulaThatThrewForItsOwn()
    {
        var book = new CalculatedBook().Fill("A1", "=NOW()", 7).Fill("B1", "=A1+1", 8).Open();
        book.Clock = () => throw new InvalidOperationException();
        book.Calculator.MarkAll();

        Assert.True(book.Calculator.Run(() => false));

        Assert.Equal("A1=7 Stale, B1=8 Stale", book.Show("A1", "B1"));
        Assert.Equal(1, book.Calculator.Failures);
    }

    [Fact]
    public void AMemoryThatIsFullAndAFaultOfTheCallerAreNotCaught()
    {
        var book = new CalculatedBook().Fill("A1", "=NOW()", 7).Fill("B1", "=SUM(C1:C99)", 8).Open();
        book.Clock = () => throw new InsufficientMemoryException();
        book.Calculator.MarkAll();
        Assert.Throws<InsufficientMemoryException>(() => book.Calculator.Run(() => false));

        var evaluator = CalcBook.With(("A1", 1)).Evaluator;
        var tree = evaluator.Trees.Of(Nth(0), default, "SUM(A1:A9)");
        Assert.Throws<TimeoutException>(() => evaluator.Calculate(tree, Nth(0), new CellRef(1, 1), false, new AskingWatcher(), out _));
        Assert.Equal(0, evaluator.Failures);
    }

    // A caller whose question whether to pause throws.
    private sealed class AskingWatcher : IReadWatcher
    {
        public bool IsAsked { get; private set; }

        public bool IsInterrupted
        {
            get
            {
                IsAsked = true;
                throw new TimeoutException();
            }
        }

        public void Reads(SheetId sheet, CellRange range)
        {
        }
    }
}
