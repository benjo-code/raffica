using System.Globalization;
using System.Runtime.CompilerServices;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Functions;

// Read from Excel (testdata/sheets-functions). FILTER, UNIQUE, SORT and SORTBY take their arrays as an array formula does.
internal static class ArrayFunctions
{
    private const int ValuesPerCheck = 65_536;

    public static FormulaValue Filter(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var (source, include) = (context.AsArray(arguments[0]), context.AsArray(arguments[1]));
        if (!IsError(source) && (source.IsNothing || include.IsNothing))
        {
            return FormulaValue.Error(CellError.Value);
        }

        if (IsError(source) || IsError(include))
        {
            return IsError(source) ? source : include;
        }

        // The error of a cell that is given counts only where it is kept.
        (source, include) = (context.Whole(source), context.Whole(include));

        var (rows, columns) = Size(source);
        var (includeRows, includeColumns) = Size(include);
        var byRow = includeColumns == 1 && includeRows == rows;
        if (!byRow && !(includeRows == 1 && includeColumns == columns))
        {
            return FormulaValue.Error(CellError.Value);
        }

        var kept = new List<int>();
        for (var i = 0; i < (byRow ? rows : columns); i++)
        {
            var value = At(include, byRow ? i : 0, byRow ? 0 : i);
            if (value.Kind is CellKind.Error or CellKind.Text)
            {
                return FormulaValue.Error(value.Kind == CellKind.Error ? value.Error : CellError.Value);
            }

            if (value.Number != 0)
            {
                kept.Add(i);
            }
        }

        if (kept.Count > 0)
        {
            return Lines(context, source, kept, byRow);
        }

        // Unlike a value that FILTER takes from the array, an empty one given for "nothing" is 0.
        var otherwise = arguments.Length < 3 ? FormulaValue.Omitted : context.Evaluate(arguments[2]);
        return otherwise.Kind == FormulaValueKind.Omitted
            ? FormulaValue.Error(CellError.Calc)
            : context.Map([context.Dereference(otherwise)], static (_, values) => EvaluationContext.Filled(values[0]));
    }

    public static FormulaValue Unique(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var source = context.ArrayOf(arguments[0]);
        var error = Flag(context, arguments, 1, out var byColumn);
        var once = Flag(context, arguments, 2, out var exactlyOnce);
        error = error != CellError.None ? error : once;
        if (error != CellError.None || IsError(source))
        {
            return IsError(source) ? source : FormulaValue.Error(error);
        }

        var (rows, columns) = Size(source);
        var (count, width) = byColumn ? (columns, rows) : (rows, columns);

        // Each line by what Excel takes for equal in it.
        var places = new Dictionary<int, int>(new LineComparer(context, source, width, byColumn));
        var found = new List<(int Line, int Times)>();
        for (var line = 0; line < count; line++)
        {
            context.CheckInterrupted();
            if (places.TryGetValue(line, out var place))
            {
                found[place] = (found[place].Line, found[place].Times + 1);
            }
            else
            {
                places.Add(line, found.Count);
                found.Add((line, 1));
            }
        }

        var kept = found.Where(f => !exactlyOnce || f.Times == 1).Select(f => f.Line).ToList();
        return kept.Count == 0 ? FormulaValue.Error(CellError.Calc) : Lines(context, source, kept, !byColumn);
    }

    public static FormulaValue Sort(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var source = context.ArrayOf(arguments[0]);
        var error = Whole(context, arguments, 1, out var indexes);
        var given = Whole(context, arguments, 2, out var orders);
        var direction = Flag(context, arguments, 3, out var byColumn);
        error = error != CellError.None ? error : given != CellError.None ? given : direction;
        if (error != CellError.None || IsError(source))
        {
            return IsError(source) ? source : FormulaValue.Error(error);
        }

        var (rows, columns) = Size(source);
        var (count, width) = byColumn ? (columns, rows) : (rows, columns);
        if (indexes.Count > width || indexes.Any(index => index < 1 || index > width) || orders.Any(order => order is not (1 or -1))
            || (orders.Count != 1 && orders.Count != indexes.Count))
        {
            return FormulaValue.Error(CellError.Value);
        }

        var keys = new List<(CellValue[] Values, int Direction)>(indexes.Count);
        for (var level = 0; level < indexes.Count; level++)
        {
            var at = (int)indexes[level] - 1;
            var values = new CellValue[count];
            for (var line = 0; line < count; line++)
            {
                values[line] = Sortable(At(source, byColumn ? at : line, byColumn ? line : at));
            }

            keys.Add((values, (int)orders[orders.Count == 1 ? 0 : level]));
        }

        return Lines(context, source, Ordered(context, count, keys), !byColumn);
    }

    public static FormulaValue SortBy(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var source = context.ArrayOf(arguments[0]);
        if (IsError(source))
        {
            return source;
        }

        var (rows, columns) = Size(source);
        var keys = new List<(CellValue[] Values, int Direction)>();

        // All of them sort the rows, or all the columns.
        bool? byRow = null;
        for (var i = 1; i < arguments.Length; i += 2)
        {
            var by = context.ArrayOf(arguments[i]);
            if (IsError(by))
            {
                return by;
            }

            var error = Whole(context, arguments, i + 1, out var order, ownValue: true);
            if (order.Count > 1 && error == CellError.None && context.IsArrayFormula)
            {
                // What Excel gives for several orders of one column is not understood.
                throw EvaluationContext.Refused();
            }

            if (error != CellError.None)
            {
                return FormulaValue.Error(error);
            }

            var (byRows, byColumns) = Size(by);
            var isRows = byColumns == 1 && byRows == rows;
            var sortsRows = byRow ?? isRows;
            var fits = sortsRows ? isRows : byRows == 1 && byColumns == columns;
            if (order is not [1 or -1] || !fits)
            {
                return FormulaValue.Error(CellError.Value);
            }

            byRow = sortsRows;
            var values = new CellValue[sortsRows ? rows : columns];
            for (var line = 0; line < values.Length; line++)
            {
                values[line] = Sortable(At(by, sortsRows ? line : 0, sortsRows ? 0 : line));
            }

            keys.Add((values, (int)order[0]));
        }

        var isByRow = byRow ?? true;
        return Lines(context, source, Ordered(context, isByRow ? rows : columns, keys), isByRow);
    }

    public static FormulaValue Sequence(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var values = new FormulaValue[4];
        var hasArray = false;
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = arguments.Length <= i ? FormulaValue.Of(CellValue.Num(1)) : context.OwnValue(arguments[i], CellValue.Num(1));
            hasArray |= values[i].Kind == FormulaValueKind.Array;
        }

        if (hasArray)
        {
            // Of each sequence only the first value is taken.
            return context.Map(values, static (context, operands) =>
                Read(context, operands, out var rows, out var columns, out var start, out _) is var error and not CellError.None
                    ? CellValue.Err(error)
                    : (long)rows * columns > ValueArray.MaxValues ? CellValue.Err(CellError.Num) : EvaluationContext.Number(start));
        }

        Span<CellValue> single = [values[0].Scalar, values[1].Scalar, values[2].Scalar, values[3].Scalar];
        var failed = Read(context, single, out var height, out var width, out var first, out var step);
        if (failed != CellError.None)
        {
            return FormulaValue.Error(failed);
        }

        if (!context.TryCreate(height, width, out var array))
        {
            return FormulaValue.Error(CellError.Num);
        }

        for (var row = 0; row < height; row++)
        {
            context.CheckInterrupted();
            for (var column = 0; column < width; column++)
            {
                array[row, column] = EvaluationContext.Number(first + (step * (((double)row * width) + column)));
            }
        }

        return FormulaValue.Of(array);
    }

    public static FormulaValue Subtotal(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var function = context.Value(arguments[0], takesRanges: false);
        EvaluationContext.RequireRanges(arguments[1..]);
        var areas = context.Arguments(arguments[1..]);
        foreach (var area in areas)
        {
            if (area.Kind != FormulaValueKind.Reference)
            {
                return IsError(area) ? area : FormulaValue.Error(CellError.Value);
            }
        }

        var subtotals = new Dictionary<(int Sheet, int Formula), bool>();
        return context.Map([function], (context, values) =>
        {
            if (context.ToNumber(values[0], out var number) is var error and not CellError.None)
            {
                return CellValue.Err(error);
            }

            var code = WholeNumber.Of(number);
            if (code is not ((>= 1 and <= 11) or (>= 101 and <= 111)))
            {
                return CellValue.Err(CellError.Value);
            }

            return Aggregate(context, areas, (int)code % 100, skipsHidden: code > 100, subtotals);
        });
    }

    // 1 AVERAGE, 2 COUNT, 3 COUNTA, 4 MAX, 5 MIN, 6 PRODUCT, 7 STDEV, 8 STDEVP, 9 SUM, 10 VAR, 11 VARP.
    private static CellValue Aggregate(
        EvaluationContext context,
        IReadOnlyList<FormulaValue> areas,
        int function,
        bool skipsHidden,
        Dictionary<(int Sheet, int Formula), bool> subtotals)
    {
        var numbers = new List<double>();
        var filled = 0L;
        foreach (var area in areas)
        {
            var sheet = context.Workbook.Sheets[area.Sheet];
            var range = area.Range;
            var hidden = new HashSet<int>();
            foreach (var (row, info) in sheet.RowInfos)
            {
                if (row >= range.First.Row && row <= range.Last.Row && (info.Hidden || info.Height == 0))
                {
                    hidden.Add(row);
                }
            }

            // With a filter the rows it hides count for no function, and which those are is not known here.
            if (!skipsHidden && hidden.Count > 0 && HasFilter(sheet))
            {
                throw EvaluationContext.Refused();
            }

            foreach (var (row, col, value) in context.Stored(area.Sheet, range))
            {
                if ((skipsHidden && hidden.Contains(row)) || IsSubtotal(sheet, area.Sheet, row, col, subtotals))
                {
                    continue;
                }

                filled++;
                if (value.Kind == CellKind.Number)
                {
                    numbers.Add(value.Number);
                }
                else if (value.Kind == CellKind.Error && function is not (2 or 3))
                {
                    return value;
                }
            }
        }

        var count = numbers.Count;
        switch (function)
        {
            case 1:
                return count == 0 ? CellValue.Err(CellError.Div0) : EvaluationContext.Number(Sum(numbers) / count);
            case 2:
                return CellValue.Num(count);
            case 3:
                return CellValue.Num(filled);
            case 4:
                return CellValue.Num(count == 0 ? 0 : numbers.Max());
            case 5:
                return CellValue.Num(count == 0 ? 0 : numbers.Min());
            case 6:
                return EvaluationContext.Number(count == 0 ? 0 : numbers.Aggregate(1.0, (product, next) => product * next));
            case 9:
                return EvaluationContext.Number(Sum(numbers));
            default:
                var isSample = function is 7 or 10;
                if (count < (isSample ? 2 : 1))
                {
                    return CellValue.Err(CellError.Div0);
                }

                var mean = numbers.Average();
                var variance = numbers.Sum(x => (x - mean) * (x - mean)) / (isSample ? count - 1 : count);
                return EvaluationContext.Number(function is 7 or 8 ? Math.Sqrt(variance) : variance);
        }
    }

    // As SUM adds up: only the last addition cancels to 0.
    private static double Sum(List<double> numbers)
    {
        var (before, sum) = (0.0, 0.0);
        foreach (var number in numbers)
        {
            (before, sum) = (sum, sum + number);
        }

        return EvaluationContext.Cancelled(before, sum);
    }

    // A cell that is itself a subtotal does not count, wherever in its formula the SUBTOTAL or AGGREGATE stands.
    private static bool IsSubtotal(Worksheet sheet, int index, int row, int col, Dictionary<(int Sheet, int Formula), bool> known)
    {
        var id = sheet.Cells.Formula(row, col);
        if (id < 0)
        {
            return false;
        }

        if (!known.TryGetValue((index, id), out var isSubtotal))
        {
            var text = sheet.Formulas.At(id).Text;
            try
            {
                isSubtotal = (text.Contains("SUBTOTAL", StringComparison.OrdinalIgnoreCase) || text.Contains("AGGREGATE", StringComparison.OrdinalIgnoreCase))
                    && Lexer.Read(text).Any(token => token.Kind == TokenKind.Function
                        && (token.Text.EndsWith("SUBTOTAL", StringComparison.OrdinalIgnoreCase) || token.Text.EndsWith("AGGREGATE", StringComparison.OrdinalIgnoreCase)));
            }
            catch (FormulaException)
            {
                // Whether it is a subtotal cannot be told.
                throw EvaluationContext.Refused();
            }

            known.Add((index, id), isSubtotal);
        }

        return isSubtotal;
    }

    private static bool HasFilter(Worksheet sheet) =>
        sheet.Unknown.Elements.Any(element => element.LocalName == "autoFilter" && element.Xml.Contains("filterColumn", StringComparison.Ordinal))
        || sheet.Tables.Any(table => table.Xml.Contains("filterColumn", StringComparison.Ordinal));

    private static CellError Read(EvaluationContext context, ReadOnlySpan<CellValue> values, out int rows, out int columns, out double start, out double step)
    {
        (rows, columns, start, step) = (0, 0, 0, 0);
        Span<double> numbers = [0, 0, 0, 0];
        for (var i = 0; i < numbers.Length; i++)
        {
            if (context.ToNumber(values[i], out numbers[i]) is var error and not CellError.None)
            {
                return error;
            }
        }

        var (height, width) = (WholeNumber.Of(numbers[0]), WholeNumber.Of(numbers[1]));
        if (height < 0 || width < 0 || height > CellRef.MaxRows || width > CellRef.MaxRows)
        {
            return CellError.Value;
        }

        if (height == 0 || width == 0)
        {
            return CellError.Calc;
        }

        (rows, columns, start, step) = ((int)height, (int)width, numbers[2], numbers[3]);
        return CellError.None;
    }

    // A yes or no that may be left out.
    private static CellError Flag(EvaluationContext context, ReadOnlySpan<Node> arguments, int place, out bool flag)
    {
        flag = false;
        if (arguments.Length <= place)
        {
            return CellError.None;
        }

        var value = context.OwnValue(arguments[place]);
        return value.Kind == FormulaValueKind.Scalar ? Coercion.ToBool(value.Scalar, out flag) : throw EvaluationContext.Refused();
    }

    // The whole numbers of an argument of SORT, which may be several; one that was left out is 1.
    private static CellError Whole(EvaluationContext context, ReadOnlySpan<Node> arguments, int place, out List<double> numbers, bool ownValue = false)
    {
        numbers = [];
        var one = CellValue.Num(1);
        var value = arguments.Length <= place ? FormulaValue.Of(one) : ownValue ? context.OwnValue(arguments[place], one) : context.Value(arguments[place], one);
        var (rows, columns) = Size(value);
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                if (context.ToNumber(At(value, row, column), out var number) is var error and not CellError.None)
                {
                    return error;
                }

                numbers.Add(WholeNumber.Of(number));
            }
        }

        return CellError.None;
    }

    // A text of a pool is made a string once, not for every comparison.
    private static CellValue Sortable(CellValue value) => value.Kind == CellKind.Text ? CellValue.Str(value.Text ?? string.Empty) : value;

    // The places of the lines in their order; equal ones stay as they stand.
    private static List<int> Ordered(EvaluationContext context, int count, List<(CellValue[] Values, int Direction)> keys)
    {
        context.CheckInterrupted();
        var culture = context.Culture;
        var places = Enumerable.Range(0, count).ToList();
        places.Sort((a, b) =>
        {
            foreach (var (values, direction) in keys)
            {
                var order = Order(values[a], values[b], direction, culture);
                if (order != 0)
                {
                    return order;
                }
            }

            return a.CompareTo(b);
        });
        context.CheckInterrupted();
        return places;
    }

    // Numbers, texts, logical values, errors; empty cells are last in either direction.
    private static int Order(in CellValue a, in CellValue b, int direction, CultureInfo culture)
    {
        if (a.Kind == CellKind.Empty || b.Kind == CellKind.Empty)
        {
            return (a.Kind == CellKind.Empty).CompareTo(b.Kind == CellKind.Empty);
        }

        var order = a.Kind.CompareTo(b.Kind);
        order = order != 0 ? order : a.Kind switch
        {
            CellKind.Text => ExcelText.Compare(a.Text!, b.Text!, culture),
            CellKind.Error => a.Error.CompareTo(b.Error),
            _ => ExcelNumbers.Compare(a.Number, b.Number),
        };
        return Math.Sign(order) * direction;
    }

    // The rows of a source in the order given, or with byRow false its columns.
    private static FormulaValue Lines(EvaluationContext context, FormulaValue source, List<int> lines, bool byRow)
    {
        var (rows, columns) = Size(source);
        if (!context.TryCreate(byRow ? lines.Count : rows, byRow ? columns : lines.Count, out var array))
        {
            return FormulaValue.Error(CellError.Num);
        }

        for (var i = 0; i < lines.Count; i++)
        {
            context.CheckInterrupted();
            for (var j = 0; j < (byRow ? columns : rows); j++)
            {
                array[byRow ? i : j, byRow ? j : i] = At(source, byRow ? lines[i] : j, byRow ? j : lines[i]);
            }
        }

        return FormulaValue.Of(array);
    }

    // The lines of UNIQUE, by their number. A text is taken for its class of equal texts, found once for each string, so nothing of it is copied or kept.
    private sealed class LineComparer(EvaluationContext context, FormulaValue source, int width, bool byColumn) : IEqualityComparer<int>
    {
        private readonly ConditionalWeakTable<string, StrongBox<int>> _known = [];
        private readonly Dictionary<string, int> _classes = new(new TextComparer());

        public bool Equals(int x, int y)
        {
            for (var i = 0; i < width; i++)
            {
                if (Key(x, i) != Key(y, i))
                {
                    return false;
                }
            }

            return true;
        }

        public int GetHashCode(int line)
        {
            var hash = default(HashCode);
            for (var i = 0; i < width; i++)
            {
                hash.Add(Key(line, i));
            }

            return hash.ToHashCode();
        }

        private (CellKind Kind, long Value) Key(int line, int i)
        {
            if (i % ValuesPerCheck == 0)
            {
                context.CheckInterrupted();
            }

            var value = At(source, byColumn ? i : line, byColumn ? line : i);
            return (value.Kind, value.Kind switch
            {
                CellKind.Text => Class(value.Text ?? string.Empty),
                CellKind.Number or CellKind.Bool => BitConverter.DoubleToInt64Bits(ExcelNumbers.Rounded(value.Number)),
                CellKind.Error => (long)value.Error,
                _ => 0,
            });
        }

        private int Class(string text)
        {
            if (!_known.TryGetValue(text, out var box))
            {
                if (!_classes.TryGetValue(text, out var number))
                {
                    number = _classes.Count;
                    _classes.Add(text, number);
                }

                box = new StrongBox<int>(number);
                _known.Add(text, box);
            }

            return box.Value;
        }
    }

    private sealed class TextComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => ReferenceEquals(x, y) || (x is not null && y is not null && ExcelText.AreEqual(x, y));

        public int GetHashCode(string text) => ExcelText.Fold(text).GetHashCode(StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsError(FormulaValue value) => value is { Kind: FormulaValueKind.Scalar, Scalar.Kind: CellKind.Error };

    private static (int Rows, int Columns) Size(FormulaValue value) =>
        value.Kind == FormulaValueKind.Array ? (value.Array.Rows, value.Array.Columns) : (1, 1);

    private static CellValue At(FormulaValue value, int row, int column) => value.Kind == FormulaValueKind.Array ? value.Array[row, column] : value.Scalar;
}
