using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Functions;

/// <summary>What COUNTIF, SUMIF and their like ask of a value: "&gt;=5", "a*", a number. Read from Excel (testdata/sheets-functions).</summary>
internal sealed class Criteria
{
    /// <summary>The most characters of a criterion, its operator included.</summary>
    private const int Longest = 255;

    private readonly CultureInfo _culture;
    private readonly bool _date1904;
    private readonly Test _test;
    private readonly CellKind _kind;
    private readonly double _number;
    private readonly CellError _error;
    private readonly string _text = string.Empty;
    private readonly Predicate<string>? _pattern;

    private Criteria(CultureInfo culture, bool date1904, Test test, CellKind kind, double number = 0, CellError error = CellError.None, string text = "")
    {
        (_culture, _date1904, _test, _kind, _number, _error, _text) = (culture, date1904, test, kind, number, error, text);
        if (kind == CellKind.Text && test is Test.Plain or Test.Equal or Test.NotEqual && text.AsSpan().ContainsAny('*', '?'))
        {
            _pattern = Wildcards.Whole(ExcelCase.ForSearch(text));
        }
    }

    private enum Test
    {
        Plain,
        Equal,
        NotEqual,
        Less,
        LessOrEqual,
        Greater,
        GreaterOrEqual,
    }

    /// <summary>A criterion that is too long to be one: the function gives #VALUE!.</summary>
    public bool IsTooLong { get; private init; }

    /// <summary>The criterion that a value stands for.</summary>
    /// <exception cref="CalculationStoppedException">The criterion may be a date for Excel that Sheets cannot read.</exception>
    public static Criteria Parse(in CellValue criterion, CultureInfo culture, bool date1904 = false)
    {
        switch (criterion.Kind)
        {
            case CellKind.Number:
                return new(culture, date1904, Test.Plain, CellKind.Number, criterion.Number);
            case CellKind.Empty:
                return new(culture, date1904, Test.Plain, CellKind.Number);
            case CellKind.Bool:
                return new(culture, date1904, Test.Plain, CellKind.Bool, criterion.Number);
            case CellKind.Error:
                return new(culture, date1904, Test.Plain, CellKind.Error, error: criterion.Error);
        }

        var text = criterion.Text ?? string.Empty;
        if (text.Length > Longest)
        {
            return new(culture, date1904, Test.Plain, CellKind.Empty) { IsTooLong = true };
        }

        var (test, length) = text switch
        {
            ['<', '>', ..] => (Test.NotEqual, 2),
            ['<', '=', ..] => (Test.LessOrEqual, 2),
            ['>', '=', ..] => (Test.GreaterOrEqual, 2),
            ['<', ..] => (Test.Less, 1),
            ['>', ..] => (Test.Greater, 1),
            ['=', ..] => (Test.Equal, 1),
            _ => (Test.Plain, 0),
        };
        var operand = text[length..];
        if (operand.Length == 0)
        {
            return new(culture, date1904, test, CellKind.Empty);
        }

        if (Coercion.ToBool(CellValue.Str(operand), out var logical) == CellError.None)
        {
            return new(culture, date1904, test, CellKind.Bool, logical ? 1 : 0);
        }

        if (ErrorOf(operand) is { } error)
        {
            return new(culture, date1904, test, CellKind.Error, error: error);
        }

        if (!HasCurrencyInFront(operand, culture) && Coercion.TryNumber(operand, culture, date1904, out var number))
        {
            return new(culture, date1904, test, CellKind.Number, number);
        }

        return Coercion.MayBeADate(operand, culture) ? throw EvaluationContext.Refused() : new(culture, date1904, test, CellKind.Text, text: operand);
    }

    // A criterion takes "5 €" for 5 and "€5" for a text in a culture that writes the currency behind the number, though a formula reads both as 5.
    private static bool HasCurrencyInFront(string text, CultureInfo culture) =>
        culture.NumberFormat.CurrencyPositivePattern is 1 or 3
        && culture.NumberFormat.CurrencySymbol is { Length: > 0 } symbol
        && text.AsSpan().TrimStart(" +-(").StartsWith(symbol, StringComparison.Ordinal);

    public bool Matches(in CellValue value)
    {
        switch (_kind)
        {
            // Without anything behind the operator: "" asks for no text, "=" for nothing at all, "<>" for anything.
            case CellKind.Empty:
                return _test switch
                {
                    Test.Plain => value.Kind == CellKind.Empty || (value.Kind == CellKind.Text && value.TextLength == 0),
                    Test.Equal => value.Kind == CellKind.Empty,
                    Test.NotEqual => value.Kind != CellKind.Empty,
                    _ => false,
                };
            case CellKind.Number:
                return MatchesNumber(value);
            case CellKind.Bool:
                return value.Kind == CellKind.Bool ? Holds(value.Number.CompareTo(_number)) : _test == Test.NotEqual;
            case CellKind.Error:
                return value.Kind == CellKind.Error ? Holds(value.Error.CompareTo(_error)) : _test == Test.NotEqual;
            default:
                if (value.Kind != CellKind.Text)
                {
                    return _test == Test.NotEqual;
                }

                var text = value.Text ?? string.Empty;
                if (_test is not (Test.Plain or Test.Equal or Test.NotEqual))
                {
                    return Holds(ExcelText.Compare(text, _text, _culture));
                }

                var isSame = _pattern is null ? ExcelText.AreEqual(text, _text) : _pattern(ExcelCase.ForSearch(text));
                return isSame != (_test == Test.NotEqual);
        }
    }

    // A text that reads as the number equals it, but only the number itself is left out by "<>" and counts for an order.
    private bool MatchesNumber(in CellValue value)
    {
        if (value.Kind == CellKind.Number)
        {
            return Holds(ExcelNumbers.Compare(value.Number, _number));
        }

        if (value.Kind == CellKind.Text && _test is Test.Plain or Test.Equal)
        {
            var text = value.Text ?? string.Empty;
            if (Coercion.TryNumber(text, _culture, _date1904, out var number))
            {
                return ExcelNumbers.Compare(number, _number) == 0;
            }

            if (Coercion.MayBeADate(text, _culture))
            {
                throw EvaluationContext.Refused();
            }
        }

        return _test == Test.NotEqual;
    }

    private bool Holds(int order) => _test switch
    {
        Test.Plain or Test.Equal => order == 0,
        Test.NotEqual => order != 0,
        Test.Less => order < 0,
        Test.LessOrEqual => order <= 0,
        Test.Greater => order > 0,
        _ => order >= 0,
    };

    private static CellError? ErrorOf(string word) => word.ToUpperInvariant() switch
    {
        "#NULL!" => CellError.Null,
        "#DIV/0!" => CellError.Div0,
        "#VALUE!" => CellError.Value,
        "#REF!" => CellError.Ref,
        "#NAME?" => CellError.Name,
        "#NUM!" => CellError.Num,
        "#N/A" => CellError.NA,
        "#SPILL!" => CellError.Spill,
        "#CALC!" => CellError.Calc,
        _ => null,
    };
}

// COUNTIF, COUNTIFS, SUMIF and SUMIFS: the ranges are walked together, block by block, and a text is judged once for each criterion.
internal static class CriteriaFunctions
{
    private const int CellsPerChunk = 65_536;

    public static FormulaValue CountIf(EvaluationContext context, ReadOnlySpan<Node> arguments) =>
        Tally(context, [arguments[0]], [arguments[1]], sum: null, resize: false);

    public static FormulaValue CountIfs(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var (ranges, criteria) = Pairs(arguments);
        return Tally(context, ranges, criteria, sum: null, resize: false);
    }

    public static FormulaValue SumIf(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var sum = arguments.Length > 2 ? arguments[2] : arguments[0];
        return Tally(context, [arguments[0]], [arguments[1]], sum, resize: true);
    }

    public static FormulaValue SumIfs(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var (ranges, criteria) = Pairs(arguments[1..]);
        return Tally(context, ranges, criteria, arguments[0], resize: false);
    }

    private static (Node[] Ranges, Node[] Criteria) Pairs(ReadOnlySpan<Node> arguments)
    {
        var (ranges, criteria) = (new Node[arguments.Length / 2], new Node[arguments.Length / 2]);
        for (var i = 0; i < ranges.Length; i++)
        {
            (ranges[i], criteria[i]) = (arguments[2 * i], arguments[(2 * i) + 1]);
        }

        return (ranges, criteria);
    }

    private static FormulaValue Tally(EvaluationContext context, Node[] rangeNodes, Node[] criterionNodes, Node? sum, bool resize)
    {
        // The range to add up comes first, as SUMIFS has it.
        var nodes = sum is null ? rangeNodes : [sum, .. rangeNodes];
        EvaluationContext.RequireRanges(nodes);
        var areas = new (int Sheet, CellRange Range)[nodes.Length];
        for (var i = 0; i < nodes.Length; i++)
        {
            if (nodes[i] is OperatorNode { Operators: [Operator.Union, ..] })
            {
                return FormulaValue.Error(CellError.Value);
            }

            var value = context.Evaluate(nodes[i], takesRanges: true);
            if (value.Kind != FormulaValueKind.Reference)
            {
                return value is { Kind: FormulaValueKind.Scalar, Scalar.Kind: CellKind.Error } ? value : FormulaValue.Error(CellError.Value);
            }

            areas[i] = (value.Sheet, value.Range);
        }

        var first = sum is null ? 0 : 1;
        var shape = Size(areas[first].Range);
        for (var i = first; i < areas.Length; i++)
        {
            if (Size(areas[i].Range) != shape)
            {
                return FormulaValue.Error(CellError.Value);
            }
        }

        // SUMIF adds up a range of the shape of the one it looks at, from the first cell of the one given.
        if (sum is not null && Size(areas[0].Range) != shape)
        {
            if (!resize)
            {
                return FormulaValue.Error(CellError.Value);
            }

            var start = areas[0].Range.First;
            var end = new CellRef(
                Math.Min(start.Row + shape.Rows, CellRef.MaxRows) - 1,
                Math.Min(start.Col + shape.Columns, CellRef.MaxColumns) - 1);
            areas[0] = (areas[0].Sheet, new CellRange(start, end));
        }

        var cells = new CellStore[areas.Length];
        for (var i = 0; i < areas.Length; i++)
        {
            cells[i] = context.Access(areas[i].Sheet, areas[i].Range);
        }

        var values = new FormulaValue[criterionNodes.Length];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = context.Value(criterionNodes[i], takesRanges: false);
        }

        var hasSum = sum is not null;
        return context.Map(values, (context, operands) =>
        {
            var criteria = new Criteria[operands.Length];
            for (var i = 0; i < operands.Length; i++)
            {
                criteria[i] = Criteria.Parse(operands[i], context.Culture, context.Date1904);
                if (criteria[i].IsTooLong)
                {
                    return CellValue.Err(CellError.Value);
                }
            }

            return Walk(context, cells, areas, shape, criteria, hasSum);
        });
    }

    private static CellValue Walk(
        EvaluationContext context,
        CellStore[] cells,
        (int Sheet, CellRange Range)[] areas,
        (int Rows, int Columns) shape,
        Criteria[] criteria,
        bool hasSum)
    {
        var first = hasSum ? 1 : 0;
        var strings = context.Workbook.Strings;

        // Where no range has a block every cell of every range is empty: those places are counted, not walked. Of the columns only those count in which
        // some range has cells at all, and of the rows only the bands that a block reaches into.
        var (rows, columns) = (0, new List<int>());
        for (var i = 0; i < areas.Length; i++)
        {
            rows = Math.Max(rows, Math.Clamp(cells[i].RowCount - areas[i].Range.First.Row, 0, shape.Rows));
        }

        for (var c = 0; c < shape.Columns; c++)
        {
            for (var i = 0; i < areas.Length; i++)
            {
                if (cells[i].ColumnAt(areas[i].Range.First.Col + c) is not null)
                {
                    columns.Add(c);
                    break;
                }
            }
        }

        var judged = new Dictionary<int, bool>[criteria.Length];
        var empty = new bool[criteria.Length];
        var allEmpty = true;
        for (var k = 0; k < criteria.Length; k++)
        {
            judged[k] = [];
            empty[k] = criteria[k].Matches(default);
            allEmpty &= empty[k];
        }

        var (count, total, walked) = (0L, 0.0, 0L);
        var mask = Array.Empty<bool>();
        var active = new List<int>(columns.Count);
        for (var band = 0; band < rows && columns.Count > 0; band += CellBlock.Rows)
        {
            context.CheckInterrupted();
            var bandEnd = Math.Min(rows, band + CellBlock.Rows);
            active.Clear();
            foreach (var c in columns)
            {
                if (HasBlock(cells, areas, c, band, bandEnd - 1))
                {
                    active.Add(c);
                }
            }

            if (active.Count == 0)
            {
                continue;
            }

            var chunk = Math.Clamp(CellsPerChunk / active.Count, 1, CellBlock.Rows);
            if (mask.Length < chunk * active.Count)
            {
                mask = new bool[chunk * active.Count];
            }

            for (var top = band; top < bandEnd; top += chunk)
            {
                context.CheckInterrupted();
                var height = Math.Min(chunk, bandEnd - top);
                walked += (long)height * active.Count;
                mask.AsSpan().Fill(true);
                for (var k = 0; k < criteria.Length; k++)
                {
                    var start = areas[first + k].Range.First;
                    for (var a = 0; a < active.Count; a++)
                    {
                        var column = cells[first + k].ColumnAt(start.Col + active[a]);
                        for (var r = 0; r < height; r++)
                        {
                            var place = (r * active.Count) + a;
                            if (!mask[place])
                            {
                                continue;
                            }

                            var row = start.Row + top + r;
                            var block = column?.BlockAt(row >> CellBlock.Shift);
                            var index = row & CellBlock.Mask;
                            switch (block is null ? CellKind.Empty : (CellKind)block.Kinds[index])
                            {
                                case CellKind.Empty:
                                    mask[place] = empty[k];
                                    break;
                                case CellKind.Text:
                                    var id = block!.Codes![index];
                                    if (!judged[k].TryGetValue(id, out var matches))
                                    {
                                        matches = criteria[k].Matches(block.ValueAt(index, strings));
                                        judged[k].Add(id, matches);
                                        context.TextsJudged++;
                                    }

                                    mask[place] = matches;
                                    break;
                                default:
                                    mask[place] = criteria[k].Matches(block!.ValueAt(index, strings));
                                    break;
                            }
                        }
                    }
                }

                // Row by row: the order of the additions and the first error depend on it.
                for (var r = 0; r < height; r++)
                {
                    for (var a = 0; a < active.Count; a++)
                    {
                        if (!mask[(r * active.Count) + a])
                        {
                            continue;
                        }

                        count++;
                        if (!hasSum)
                        {
                            continue;
                        }

                        var row = areas[0].Range.First.Row + top + r;
                        var block = cells[0].ColumnAt(areas[0].Range.First.Col + active[a])?.BlockAt(row >> CellBlock.Shift);
                        var index = row & CellBlock.Mask;
                        if (block is null)
                        {
                            continue;
                        }

                        if (block.Kinds[index] == (byte)CellKind.Number)
                        {
                            total += block.Numbers![index];
                        }
                        else if (block.Kinds[index] == (byte)CellKind.Error)
                        {
                            return CellValue.Err((CellError)block.Codes![index]);
                        }
                    }
                }
            }
        }

        if (hasSum)
        {
            return EvaluationContext.Number(total);
        }

        return CellValue.Num(allEmpty ? count + ((long)shape.Rows * shape.Columns) - walked : count);
    }

    // Whether a range has a block in this column of it within these rows of it, both included.
    private static bool HasBlock(CellStore[] cells, (int Sheet, CellRange Range)[] areas, int column, int first, int last)
    {
        for (var i = 0; i < areas.Length; i++)
        {
            var start = areas[i].Range.First;
            if (cells[i].ColumnAt(start.Col + column) is not { } store)
            {
                continue;
            }

            for (var block = (start.Row + first) >> CellBlock.Shift; block <= (start.Row + last) >> CellBlock.Shift; block++)
            {
                if (store.BlockAt(block) is not null)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static (int Rows, int Columns) Size(CellRange range) => (range.Last.Row - range.First.Row + 1, range.Last.Col - range.First.Col + 1);
}
