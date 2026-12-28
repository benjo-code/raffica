using System.Text;
using System.Text.RegularExpressions;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Functions;

// Read from Excel (testdata/sheets-functions). A lookup reads the row or column it searches and then the cells it gives, never a whole table.
internal static partial class LookupFunctions
{
    /// <summary>The longest text that MATCH and VLOOKUP look for.</summary>
    private const int LongestSought = 255;

    private const int ValuesPerCheck = 65_536;

    // An error of what is looked for comes first, then one of the array, then one of the type. An array that was left out, a single value and a table have no line to
    // look in.
    public static FormulaValue Match(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var value = context.Value(arguments[0], takesRanges: false);
        var source = context.Evaluate(arguments[1], takesRanges: true);
        var type = arguments.Length < 3 ? FormulaValue.Of(CellValue.Num(1)) : context.Value(arguments[2], takesRanges: false);
        var wrong = NoTable(source);
        var (rows, columns) = Size(source);
        var hasLine = IsTable(source) && (rows == 1 || columns == 1);
        var line = hasLine ? Line.Of(context, source, 0, across: rows == 1) : default;
        return context.Map(
            [value, type],
            (context, values) =>
            {
                var sought = values[0];
                var error = TooLong(sought) ?? wrong;
                if (error is { } given)
                {
                    return given;
                }

                if (context.ToNumber(values[1], out var order) is var failed and not CellError.None)
                {
                    return CellValue.Err(failed);
                }

                if (!hasLine)
                {
                    return CellValue.Err(CellError.NA);
                }

                // MATCH and VLOOKUP look for 0 when the value is an empty one.
                sought = sought.Kind == CellKind.Empty ? CellValue.Num(0) : sought;
                var key = new Sought(sought, context);
                var found = order > 0 ? Ascending(context, line, key)
                    : order < 0 ? Descending(context, line, key)
                    : Linear(context, line, key, 0, reverse: false, Pattern(context, sought));
                return Place(found);
            });
    }

    // Judged in this order for each value: what is looked for, the array, the modes, and last whether the array is a row or column.
    public static FormulaValue XMatch(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var value = context.Value(arguments[0], takesRanges: false);
        var source = context.AsArray(arguments[1]);
        var match = Mode(context, arguments, 2, 0);
        var search = Mode(context, arguments, 3, 1);
        var wrong = NoArray(source);
        var (rows, columns) = Size(source);
        var hasLine = wrong is null && (rows == 1 || columns == 1);
        var line = hasLine ? Line.Of(context, source, 0, across: rows == 1) : default;
        return context.Map(
            [value, match, search],
            (context, values) =>
            {
                if (values[0].Kind == CellKind.Error || wrong is not null)
                {
                    return values[0].Kind == CellKind.Error ? values[0] : wrong!.Value;
                }

                var error = Modes(context, values[1], values[2], hasLine, out var matching, out var searching);
                return error != CellError.None ? CellValue.Err(error) : Place(Search(context, line, values[0], matching, searching));
            });
    }

    // Judged in this order for each value: what is looked for, the two arrays, the modes, and last whether the arrays fit each other.
    public static FormulaValue XLookup(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var value = context.OwnValue(arguments[0]);
        var lookup = context.AsArray(arguments[1]);
        var result = context.AsArray(arguments[2]);
        var match = arguments.Length > 4 ? context.OwnValue(arguments[4]) : FormulaValue.Of(CellValue.Num(0));
        var search = arguments.Length > 5 ? context.OwnValue(arguments[5], CellValue.Num(1)) : FormulaValue.Of(CellValue.Num(1));
        var wrong = NoArray(lookup) ?? NoArray(result);
        var (rows, columns) = Size(lookup);
        var (resultRows, resultColumns) = Size(result);
        var isRow = columns == 1 && resultRows == rows;
        var hasLine = wrong is null && (isRow || (rows == 1 && resultColumns == columns));
        var line = hasLine ? Line.Of(context, lookup, 0, across: !isRow) : default;

        CellValue? Find(EvaluationContext context, in CellValue sought, in CellValue matchMode, in CellValue searchMode, out int found)
        {
            found = -1;
            if (sought.Kind == CellKind.Error || wrong is not null)
            {
                return sought.Kind == CellKind.Error ? sought : wrong;
            }

            var error = Modes(context, matchMode, searchMode, hasLine, out var matching, out var searching);
            if (error != CellError.None)
            {
                return CellValue.Err(error);
            }

            found = Search(context, line, sought, matching, searching);
            return null;
        }

        if (value.Kind == FormulaValueKind.Scalar && match.Kind == FormulaValueKind.Scalar && search.Kind == FormulaValueKind.Scalar)
        {
            if (Find(context, value.Scalar, match.Scalar, search.Scalar, out var found) is { } error)
            {
                return FormulaValue.Of(error);
            }

            if (found >= 0)
            {
                return Slice(context, result, isRow ? found : 0, isRow ? 0 : found, isRow ? 1 : resultRows, isRow ? resultColumns : 1);
            }

            var instead = arguments.Length > 3 ? context.Evaluate(arguments[3], takesRanges: true) : FormulaValue.Omitted;
            return instead.Kind == FormulaValueKind.Omitted ? FormulaValue.Error(CellError.NA) : instead;
        }

        // Several values are looked for: each takes the first cell of its row or column, and each that is not found the first value of the default.
        var otherwise = arguments.Length > 3 ? Fallback(context, arguments[3]) : CellValue.Err(CellError.NA);
        return context.Map(
            [value, match, search],
            (context, values) => Find(context, values[0], values[1], values[2], out var found) is { } error ? error
                : found < 0 ? otherwise
                : Cell(context, result, isRow ? found : 0, isRow ? 0 : found));
    }

    // What XLOOKUP of several values gives for one it does not find: a range of several cells is #VALUE!, of an array its first value.
    private static CellValue Fallback(EvaluationContext context, Node node)
    {
        var value = context.Evaluate(node, takesRanges: true);
        return value.Kind switch
        {
            FormulaValueKind.Omitted => CellValue.Err(CellError.NA),
            FormulaValueKind.Array => value.Array[0, 0],
            FormulaValueKind.Reference when value.Range.First != value.Range.Last => CellValue.Err(CellError.Value),
            _ => context.Dereference(value).Scalar,
        };
    }

    // Judged in this order for each value: what is looked for, the table, the column and the kind of the search where they are no number and logical value, whether the
    // value is found, and only then whether the table has the column.
    public static FormulaValue VLookup(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var value = context.OwnValue(arguments[0]);
        var table = context.Evaluate(arguments[1], takesRanges: true);
        var column = context.FirstInNormal(context.Value(arguments[2], takesRanges: false));
        var approximate = arguments.Length < 4 ? FormulaValue.Of(CellValue.Bool(true)) : context.OwnValue(arguments[3]);
        var wrong = NoTable(table);
        var hasTable = IsTable(table);
        var width = Size(table).Columns;
        var first = hasTable ? Line.Of(context, table, 0, across: false) : default;

        // Of several columns an error or text among them is as wrong as one the table does not have.
        var several = column.Kind == FormulaValueKind.Array ? column.Array : null;

        CellValue? Find(EvaluationContext context, CellValue sought, in CellValue number, in CellValue kind, out int found, out double at)
        {
            (found, at) = (-1, 0);
            var error = TooLong(sought) ?? wrong;
            if (error is not null)
            {
                return error;
            }

            var failed = several is null ? context.ToNumber(number, out at) : CellError.None;
            var isApproximate = false;
            failed = failed != CellError.None ? failed : Coercion.ToBool(kind, out isApproximate);
            if (failed != CellError.None)
            {
                return CellValue.Err(failed);
            }

            if (hasTable)
            {
                sought = sought.Kind == CellKind.Empty ? CellValue.Num(0) : sought;
                var key = new Sought(sought, context);
                found = isApproximate ? Ascending(context, first, key) : Linear(context, first, key, 0, reverse: false, Pattern(context, sought));
            }

            return found < 0 ? CellValue.Err(CellError.NA) : null;
        }

        CellValue At(EvaluationContext context, int row, double number)
        {
            number = WholeNumber.Of(number);
            return number < 1 ? CellValue.Err(CellError.Value)
                : number > width ? CellValue.Err(CellError.Ref)
                : Cell(context, table, row, (int)number - 1);
        }

        CellError ColumnOf(EvaluationContext context, in CellValue given, out double number)
        {
            if (context.ToNumber(given, out number) != CellError.None || WholeNumber.Of(number) > width)
            {
                return CellError.Ref;
            }

            return WholeNumber.Of(number) < 1 ? CellError.Value : CellError.None;
        }

        if (several is null)
        {
            return context.Map(
                [value, column, approximate],
                (context, values) => Find(context, values[0], values[1], values[2], out var found, out var number) ?? At(context, found, number));
        }

        // For several values Excel takes only the first of several columns.
        if (value.Kind == FormulaValueKind.Array || approximate.Kind == FormulaValueKind.Array)
        {
            return context.Map(
                [value, approximate],
                (context, values) => Find(context, values[0], default, values[1], out var found, out _) is { } error ? error
                    : ColumnOf(context, several[0, 0], out var number) is var failed and not CellError.None ? CellValue.Err(failed)
                    : At(context, found, number));
        }

        if (Find(context, value.Scalar, default, approximate.Scalar, out var row, out _) is { } none)
        {
            return FormulaValue.Of(none);
        }

        // One column that is wrong is the result of all.
        for (var i = 0; i < several.Rows * several.Columns; i++)
        {
            if (ColumnOf(context, several[i / several.Columns, i % several.Columns], out _) is var failed and not CellError.None)
            {
                return FormulaValue.Error(failed);
            }
        }

        return context.Map(
            [column],
            (context, values) =>
            {
                context.ToNumber(values[0], out var number);
                return At(context, row, number);
            });
    }

    // Judged in this order for each value: the source, the numbers where they are none, those below 0, the area, and last whether the area has the place.
    public static FormulaValue Index(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        IReadOnlyList<FormulaValue> areas = IsUnion(arguments[0]) ? context.Arguments(arguments[..1]) : [context.AsArray(arguments[0])];
        var row = context.OwnValue(arguments[1]);
        var column = arguments.Length > 2 ? context.OwnValue(arguments[2]) : FormulaValue.Of(CellValue.Num(0));

        // An area that was left out is the area 0, which there is not.
        var area = arguments.Length > 3 ? context.OwnValue(arguments[3]) : FormulaValue.Of(CellValue.Num(1));
        var source = areas[0];
        if (areas.Count > 1)
        {
            if (area.Kind == FormulaValueKind.Array)
            {
                // Excel takes a value of each of several areas, which is not done here.
                throw EvaluationContext.Refused();
            }

            var isNumber = context.ToNumber(area.Scalar, out var chosen) == CellError.None;
            chosen = WholeNumber.Of(chosen);
            source = isNumber && chosen >= 1 && chosen <= areas.Count ? areas[(int)chosen - 1] : source;
        }

        var wrong = NoArray(source);
        var (rows, columns) = Size(source);

        // Of an array of several rows one number takes a row, which stays an array also when it is one value: COUNT leaves an empty one out then.
        var takesRow = arguments.Length == 2 && rows > 1 && source.Kind == FormulaValueKind.Array;

        // One number counts along the row or column there is. Of more rows and columns an array gives the row, a reference nothing.
        var hasNoPlace = arguments.Length == 2 && rows > 1 && columns > 1 && source.Kind == FormulaValueKind.Reference;
        if (arguments.Length == 2 && rows == 1)
        {
            (row, column) = (FormulaValue.Of(CellValue.Num(1)), row);
        }
        else if (arguments.Length == 2 && columns == 1)
        {
            column = FormulaValue.Of(CellValue.Num(1));
        }

        CellValue? Numbers(EvaluationContext context, in CellValue first, in CellValue second, in CellValue third, out int atRow, out int atColumn)
        {
            (atRow, atColumn) = (0, 0);
            if (wrong is not null)
            {
                return wrong;
            }

            var (across, at) = (0.0, 0.0);
            var error = context.ToNumber(first, out var down);
            error = error != CellError.None ? error : context.ToNumber(second, out across);
            error = error != CellError.None ? error : context.ToNumber(third, out at);
            if (error != CellError.None)
            {
                return CellValue.Err(error);
            }

            (down, across, at) = (WholeNumber.Of(down), WholeNumber.Of(across), WholeNumber.Of(at));
            if (hasNoPlace)
            {
                return CellValue.Err(CellError.Ref);
            }

            if (down < 0 || across < 0 || at < 1)
            {
                return CellValue.Err(CellError.Value);
            }

            if (at > areas.Count || down > rows || across > columns)
            {
                return CellValue.Err(CellError.Ref);
            }

            (atRow, atColumn) = ((int)down, (int)across);
            return null;
        }

        if (row.Kind == FormulaValueKind.Scalar && column.Kind == FormulaValueKind.Scalar && area.Kind == FormulaValueKind.Scalar)
        {
            if (Numbers(context, row.Scalar, column.Scalar, area.Scalar, out var atRow, out var atColumn) is { } error)
            {
                return FormulaValue.Of(error);
            }

            var slice = Slice(context, source, Math.Max(atRow - 1, 0), Math.Max(atColumn - 1, 0), atRow == 0 ? rows : 1, atColumn == 0 ? columns : 1);
            if (takesRow && slice.Kind == FormulaValueKind.Scalar && context.TryCreate(1, 1, out var row1))
            {
                row1[0, 0] = slice.Scalar;
                return FormulaValue.Of(row1);
            }

            return slice;
        }

        return context.Map(
            [row, column, area],
            (context, values) => Numbers(context, values[0], values[1], values[2], out var atRow, out var atColumn)
                ?? Cell(context, source, Math.Max(atRow - 1, 0), Math.Max(atColumn - 1, 0)));
    }

    public static FormulaValue Offset(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        EvaluationContext.RequireRanges(arguments[..1]);
        var start = context.Evaluate(arguments[0], takesRanges: true);
        if (start.Kind != FormulaValueKind.Reference)
        {
            return start is { Kind: FormulaValueKind.Scalar, Scalar.Kind: CellKind.Error } ? start : FormulaValue.Error(CellError.Value);
        }

        var range = start.Range;
        Span<double> numbers = [0, 0, range.Last.Row - range.First.Row + 1, range.Last.Col - range.First.Col + 1];
        for (var i = 1; i < arguments.Length; i++)
        {
            var value = context.Evaluate(arguments[i], takesRanges: false);
            if (value.Kind == FormulaValueKind.Omitted)
            {
                continue;
            }

            value = context.Dereference(value);
            if (value.Kind == FormulaValueKind.Array)
            {
                // Excel makes an array of references of several numbers, which Sheets cannot hold.
                value = value.Array is { Rows: 1, Columns: 1 } single ? FormulaValue.Of(single[0, 0]) : throw EvaluationContext.Refused();
            }

            if (context.ToNumber(value.Scalar, out var number) is var error and not CellError.None)
            {
                return FormulaValue.Error(error);
            }

            // A size that is not 0 but less than 1 is 2 cells for Excel: a positive one ends at the cell, a negative one begins there.
            numbers[i - 1] = i >= 3 && number != 0 && Math.Abs(number) < 1 ? -2 * Math.Sign(number) : Math.Truncate(number);
        }

        var (row, column, height, width) = (range.First.Row + numbers[0], range.First.Col + numbers[1], numbers[2], numbers[3]);
        if (height == 0 || width == 0)
        {
            return FormulaValue.Error(CellError.Ref);
        }

        // A negative size ends at the cell that the offset leads to.
        (row, height) = height < 0 ? (row + height + 1, -height) : (row, height);
        (column, width) = width < 0 ? (column + width + 1, -width) : (column, width);
        if (row < 0 || column < 0 || row + height > CellRef.MaxRows || column + width > CellRef.MaxColumns)
        {
            return FormulaValue.Error(CellError.Ref);
        }

        return FormulaValue.OfReference(
            start.Sheet,
            new CellRange(new CellRef((int)row, (int)column), new CellRef((int)(row + height) - 1, (int)(column + width) - 1)));
    }

    public static FormulaValue Indirect(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var value = context.FirstInNormal(context.Value(arguments[0], takesRanges: false));
        var a1 = arguments.Length < 2 ? FormulaValue.Of(CellValue.Bool(true)) : context.FirstInNormal(context.Value(arguments[1], takesRanges: false));
        if (value.Kind == FormulaValueKind.Array || a1.Kind == FormulaValueKind.Array)
        {
            // Excel makes an array of references of several texts, which Sheets cannot hold.
            return value.Kind == FormulaValueKind.Array && value.Array is { Rows: 1, Columns: 1 }
                ? FormulaValue.Error(CellError.Value)
                : throw EvaluationContext.Refused();
        }

        if (value.Scalar.Kind == CellKind.Error)
        {
            return value;
        }

        if (Coercion.ToBool(a1.Scalar, out var isA1) is var error and not CellError.None)
        {
            return FormulaValue.Error(error);
        }

        if (value.Scalar.Kind != CellKind.Text)
        {
            return FormulaValue.Error(CellError.Ref);
        }

        var text = value.Scalar.Text ?? string.Empty;
        return isA1 ? A1(context, text) : R1C1(context, text);
    }

    public static FormulaValue Row(EvaluationContext context, ReadOnlySpan<Node> arguments) => Places(context, arguments, down: true);

    public static FormulaValue Column(EvaluationContext context, ReadOnlySpan<Node> arguments) => Places(context, arguments, down: false);

    public static FormulaValue Rows(EvaluationContext context, ReadOnlySpan<Node> arguments) => Count(context, arguments, down: true);

    public static FormulaValue Columns(EvaluationContext context, ReadOnlySpan<Node> arguments) => Count(context, arguments, down: false);

    private static bool IsUnion(Node node) => node is OperatorNode { Operators: [Operator.Union, ..] };

    // ROW and COLUMN: of a normal formula only the first of the range.
    private static FormulaValue Places(EvaluationContext context, ReadOnlySpan<Node> arguments, bool down)
    {
        if (arguments.Length == 0)
        {
            return Places(context, context.Fills ?? new CellRange(context.At, context.At), down);
        }

        if (IsUnion(arguments[0]))
        {
            return FormulaValue.Error(CellError.Ref);
        }

        var value = context.Evaluate(arguments[0], takesRanges: true);
        if (value.Kind != FormulaValueKind.Reference)
        {
            return value is { Kind: FormulaValueKind.Scalar, Scalar.Kind: CellKind.Error } ? value : FormulaValue.Error(CellError.Value);
        }

        return Places(context, value.Range, down);
    }

    private static FormulaValue Places(EvaluationContext context, CellRange range, bool down)
    {
        var (first, last) = down ? (range.First.Row, range.Last.Row) : (range.First.Col, range.Last.Col);
        if (first == last || !context.IsArrayFormula)
        {
            return FormulaValue.Of(CellValue.Num(first + 1));
        }

        if (!context.TryCreate(down ? last - first + 1 : 1, down ? 1 : last - first + 1, out var array))
        {
            return FormulaValue.Error(CellError.Num);
        }

        for (var i = 0; i <= last - first; i++)
        {
            array[down ? i : 0, down ? 0 : i] = CellValue.Num(first + i + 1);
        }

        return FormulaValue.Of(array);
    }

    // ROWS and COLUMNS take arrays in a normal formula too and read nothing of a reference.
    private static FormulaValue Count(EvaluationContext context, ReadOnlySpan<Node> arguments, bool down)
    {
        if (IsUnion(arguments[0]))
        {
            return FormulaValue.Error(CellError.Ref);
        }

        var value = context.AsArray(arguments[0]);
        if (NoArray(value) is { } error)
        {
            return FormulaValue.Of(error);
        }

        var (rows, columns) = Size(value);
        return FormulaValue.Of(CellValue.Num(down ? rows : columns));
    }

    // What stands for the result where a function of today's Excel gets no array: an error itself, and #VALUE! for nothing. A single value is an array of one.
    private static CellValue? NoArray(FormulaValue source) =>
        source is { Kind: FormulaValueKind.Scalar, Scalar.Kind: CellKind.Error } ? source.Scalar : source.IsNothing ? CellValue.Err(CellError.Value) : null;

    // The same for MATCH and VLOOKUP, which take no single value for a table: a text is #VALUE!, and in anything else there is just nothing to be found.
    private static CellValue? NoTable(FormulaValue source) => source.Kind != FormulaValueKind.Scalar ? null
        : source.Scalar.Kind == CellKind.Error ? source.Scalar
        : source.Scalar.Kind == CellKind.Text ? CellValue.Err(CellError.Value)
        : null;

    private static bool IsTable(FormulaValue source) => source.Kind is FormulaValueKind.Reference or FormulaValueKind.Array;

    // What MATCH and VLOOKUP do not look for: an error, and a text of more characters than they take.
    private static CellValue? TooLong(in CellValue sought) => sought.Kind == CellKind.Error ? sought
        : sought.TextLength > LongestSought ? CellValue.Err(CellError.Value)
        : null;

    private static (int Rows, int Columns) Size(FormulaValue value) => value.Kind switch
    {
        FormulaValueKind.Reference => (value.Range.Last.Row - value.Range.First.Row + 1, value.Range.Last.Col - value.Range.First.Col + 1),
        FormulaValueKind.Array => (value.Array.Rows, value.Array.Columns),
        _ => (1, 1),
    };

    // One value of a range, an array or a single value.
    private static CellValue Cell(EvaluationContext context, FormulaValue source, int row, int column) => source.Kind switch
    {
        FormulaValueKind.Reference => context.Read(source.Sheet, new CellRef(source.Range.First.Row + row, source.Range.First.Col + column)),
        FormulaValueKind.Array => source.Array[row, column],
        _ => source.Scalar,
    };

    // A part of a range stays a reference; of an array it is one of its own.
    private static FormulaValue Slice(EvaluationContext context, FormulaValue source, int row, int column, int rows, int columns)
    {
        if (source.Kind == FormulaValueKind.Reference)
        {
            var first = new CellRef(source.Range.First.Row + row, source.Range.First.Col + column);
            return FormulaValue.OfReference(source.Sheet, new CellRange(first, new CellRef(first.Row + rows - 1, first.Col + columns - 1)));
        }

        if (rows == 1 && columns == 1)
        {
            return FormulaValue.Of(Cell(context, source, row, column));
        }

        if (!context.TryCreate(rows, columns, out var array))
        {
            return FormulaValue.Error(CellError.Num);
        }

        for (var r = 0; r < rows; r++)
        {
            context.CheckInterrupted();
            for (var c = 0; c < columns; c++)
            {
                array[r, c] = source.Array[row + r, column + c];
            }
        }

        return FormulaValue.Of(array);
    }

    // The match or search mode: one that is not given has its default, an empty cell is 0.
    private static FormulaValue Mode(EvaluationContext context, ReadOnlySpan<Node> arguments, int place, int fallback) =>
        arguments.Length <= place ? FormulaValue.Of(CellValue.Num(fallback)) : context.Value(arguments[place], CellValue.Num(fallback));

    // match_mode 0 (exact), -1 and 1 (else the next smaller or larger), 2 (wildcards); search_mode 1 and -1 (from the start or end), 2 and -2 (halving).
    // Without a line to look in only what is no number is told from the #VALUE! of the line.
    private static CellError Modes(EvaluationContext context, in CellValue match, in CellValue search, bool hasLine, out int matching, out int searching)
    {
        (matching, searching) = (0, 1);
        var error = context.ToNumber(match, out var first);
        var second = 0.0;
        error = error != CellError.None ? error : context.ToNumber(search, out second);
        if (error != CellError.None)
        {
            return error;
        }

        if (!hasLine)
        {
            return CellError.Value;
        }

        (first, second) = (WholeNumber.Of(first), WholeNumber.Of(second));
        if (first == 3)
        {
            // A regular expression of Excel's kind, which Sheets does not read.
            throw EvaluationContext.Refused();
        }

        if (first is not (0 or -1 or 1 or 2) || second is not (1 or -1 or 2 or -2) || (first == 2 && Math.Abs(second) == 2))
        {
            return CellError.Value;
        }

        (matching, searching) = ((int)first, (int)second);
        return CellError.None;
    }

    private static CellValue Place(int found) => found < 0 ? CellValue.Err(CellError.NA) : CellValue.Num(found + 1);

    private static Predicate<string>? Pattern(EvaluationContext context, in CellValue sought) =>
        sought.Kind == CellKind.Text ? Wildcards.Whole(ExcelCase.ForSearch(sought.Text ?? string.Empty), context.CheckInterrupted) : null;

    private static int Search(EvaluationContext context, in Line line, in CellValue sought, int matching, int searching)
    {
        var key = new Sought(sought, context);
        return Math.Abs(searching) == 2
            ? Halved(context, line, key, matching, ascending: searching == 2)
            : Linear(context, line, key, matching == 2 ? 0 : matching, reverse: searching < 0, matching == 2 ? Pattern(context, sought) : null);
    }

    // The first that equals the value in the order of the search; else, for -1 and 1, the first of the largest below it or the smallest above it.
    private static int Linear(EvaluationContext context, in Line line, Sought key, int nearest, bool reverse, Predicate<string>? pattern)
    {
        var stored = line.Stored;
        var count = Math.Min(line.Length, stored + 1);
        var (best, bestKey) = (-1, (Sought?)null);
        for (var step = 0; step < count; step++)
        {
            // A pattern may take long for one text.
            if (pattern is not null || step % ValuesPerCheck == 0)
            {
                context.CheckInterrupted();
            }

            // The places behind the cells of the sheet are all empty: one of them, the first in the order of the search, stands for them.
            var i = !reverse ? step : line.Length == count || step > 0 ? count - 1 - step : line.Length - 1;
            if (pattern is not null)
            {
                if (line[i].Kind == CellKind.Text && pattern(ExcelCase.ForSearch(line.Chars(i).ToString())))
                {
                    return i;
                }

                continue;
            }

            var order = key.Compare(line, i);
            if (order == 0)
            {
                return i;
            }

            if (nearest != 0 && (nearest < 0 ? order < 0 : order > 0) && (bestKey is null || bestKey.Compare(line, i) * nearest < 0))
            {
                (best, bestKey) = (i, new Sought(line[i], context));
            }
        }

        return best;
    }

    // The halving of search_mode 2 and -2, which goes on to the first or last of equal values.
    private static int Halved(EvaluationContext context, in Line line, Sought key, int matching, bool ascending)
    {
        var (low, high, exact, near) = (0, line.Length - 1, -1, -1);
        var sign = ascending ? 1 : -1;
        while (low <= high)
        {
            context.CheckInterrupted();
            var middle = (int)(((long)low + high) / 2);
            var order = key.Compare(line, middle);
            if (order == 0)
            {
                exact = middle;
                (low, high) = ascending ? (low, middle - 1) : (middle + 1, high);
                continue;
            }

            if ((matching == -1 && order < 0) || (matching == 1 && order > 0))
            {
                near = middle;
            }

            (low, high) = order * sign < 0 ? (middle + 1, high) : (low, middle - 1);
        }

        return exact >= 0 ? exact : matching != 0 ? near : -1;
    }

    // MATCH 1 and the approximate VLOOKUP: a halving that looks only at values of the kind of the one sought.
    private static int Ascending(EvaluationContext context, in Line line, Sought key)
    {
        var (low, high, result) = (0, line.Length - 1, -1);
        while (low <= high)
        {
            context.CheckInterrupted();
            var middle = (int)(((long)low + high) / 2);
            var i = middle;
            while (i <= high && line[i].Kind != key.Kind)
            {
                // Behind the cells of the sheet there is nothing of any kind.
                i = i >= line.Stored ? high + 1 : i + 1;
            }

            if (i > high)
            {
                high = middle - 1;
                continue;
            }

            var order = key.Compare(line, i);
            if (order == 0)
            {
                while (i + 1 < line.Length && line[i + 1].Kind == key.Kind && key.Compare(line, i + 1) == 0)
                {
                    i++;
                }

                return i;
            }

            if (order < 0)
            {
                (result, low) = (i, i + 1);
            }
            else
            {
                high = middle - 1;
            }
        }

        return result;
    }

    // MATCH -1: the values of the kind of the one sought, from the start, until one is smaller.
    private static int Descending(EvaluationContext context, in Line line, Sought key)
    {
        var last = -1;
        for (var i = 0; i < Math.Min(line.Length, line.Stored); i++)
        {
            if (i % ValuesPerCheck == 0)
            {
                context.CheckInterrupted();
            }

            if (line[i].Kind != key.Kind)
            {
                continue;
            }

            var order = key.Compare(line, i);
            if (order <= 0)
            {
                return order == 0 ? i : last;
            }

            last = i;
        }

        return last;
    }

    private static FormulaValue A1(EvaluationContext context, string text)
    {
        // Excel takes spaces behind the "!" and around the ":", not in front of the text or of the "!".
        var mark = text.LastIndexOf('!');
        var address = text[(mark + 1)..];
        address = SpacedColon().Replace(mark >= 0 ? address.TrimStart(' ') : address, ":");
        text = text[..(mark + 1)] + address;
        List<Token> tokens;
        try
        {
            tokens = Lexer.Read(text);
        }
        catch (FormulaException)
        {
            return FormulaValue.Error(CellError.Ref);
        }

        // One reference and nothing around it: no space in front and no parentheses.
        if (text.StartsWith(' ') || tokens[0].Kind == TokenKind.Open)
        {
            return FormulaValue.Error(CellError.Ref);
        }

        var tree = context.Parse(tokens, text);
        if (tree.NotSupported == NotSupported.StructuredReference)
        {
            throw EvaluationContext.Refused();
        }

        if (tree.NotSupported != NotSupported.None)
        {
            return FormulaValue.Error(CellError.Ref);
        }

        return tree.Root switch
        {
            ReferenceNode reference => context.Evaluate(reference),
            SpillNode { Count: 1, Operand: ReferenceNode reference } => context.Spill(context.Evaluate(reference)),
            _ => FormulaValue.Error(CellError.Ref),
        };
    }

    // Only the English letters are read. A text that may be a reference in the letters of another language gets no value.
    private static FormulaValue R1C1(EvaluationContext context, string text)
    {
        var (sheet, rest) = (context.SheetIndex, text);
        var mark = text.LastIndexOf('!');
        if (mark >= 0)
        {
            var name = text[..mark];
            name = name.Length > 1 && name[0] == '\'' && name[^1] == '\'' ? name[1..^1].Replace("''", "'", StringComparison.Ordinal) : name;
            var sheets = context.Workbook.Sheets;
            sheet = Enumerable.Range(0, sheets.Count).FirstOrDefault(i => string.Equals(sheets[i].Name, name, StringComparison.OrdinalIgnoreCase), -1);
            if (sheet < 0)
            {
                return FormulaValue.Error(CellError.Ref);
            }

            rest = text[(mark + 1)..];
        }

        var parts = rest.TrimEnd(' ').Split(':');
        if (parts.Length <= 2
            && TryCorner(context.At, parts[0], out var first)
            && TryCorner(context.At, parts[^1], out var last)
            && (first.Row is null, first.Col is null) == (last.Row is null, last.Col is null))
        {
            // A part without a row or column is all of them.
            var (top, bottom) = (first.Row ?? 0, last.Row ?? CellRef.MaxRows - 1);
            var (left, right) = (first.Col ?? 0, last.Col ?? CellRef.MaxColumns - 1);
            if (Math.Min(top, bottom) < 0 || Math.Max(top, bottom) >= CellRef.MaxRows || Math.Min(left, right) < 0 || Math.Max(left, right) >= CellRef.MaxColumns)
            {
                return FormulaValue.Error(CellError.Ref);
            }

            return FormulaValue.OfReference(
                sheet,
                new CellRange(new CellRef(Math.Min(top, bottom), Math.Min(left, right)), new CellRef(Math.Max(top, bottom), Math.Max(left, right))));
        }

        return OtherLetters().IsMatch(rest) ? throw EvaluationContext.Refused() : FormulaValue.Error(CellError.Ref);
    }

    // "R2C3", "R[-1]C", "R7" or "C[2]": a number in brackets counts from the cell of the formula, as does a letter alone.
    private static bool TryCorner(CellRef at, string part, out (int? Row, int? Col) corner)
    {
        corner = default;
        var match = Corner().Match(part);
        if (!match.Success || part.Length == 0)
        {
            return false;
        }

        static int? Place(Group letter, Group number, int from)
        {
            if (!letter.Success)
            {
                return null;
            }

            if (!number.Success)
            {
                return from;
            }

            var isRelative = number.Value[0] == '[';
            var value = int.Parse(isRelative ? number.Value.AsSpan()[1..^1] : number.Value, System.Globalization.CultureInfo.InvariantCulture);
            return isRelative ? from + value : value - 1;
        }

        corner = (Place(match.Groups["r"], match.Groups["row"], at.Row), Place(match.Groups["c"], match.Groups["col"], at.Col));
        return true;
    }

    [GeneratedRegex(" *: *", RegexOptions.CultureInvariant)]
    private static partial Regex SpacedColon();

    [GeneratedRegex(@"^(?:(?<r>R)(?<row>\[-?\d{1,7}\]|\d{1,7})?)?(?:(?<c>C)(?<col>\[-?\d{1,7}\]|\d{1,7})?)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Corner();

    [GeneratedRegex(@"^\p{L}(\(-?\d+\)|\d+)?(\p{L}(\(-?\d+\)|\d+)?)?(:\p{L}(\(-?\d+\)|\d+)?(\p{L}(\(-?\d+\)|\d+)?)?)?$", RegexOptions.CultureInvariant)]
    private static partial Regex OtherLetters();

    // A row or column of a range or array, which is searched. What it reads of a sheet is announced when it is made.
    private readonly struct Line
    {
        private readonly CellStore? _cells;
        private readonly StringPool? _strings;
        private readonly ValueArray? _array;
        private readonly CellValue _single;
        private readonly int _row;
        private readonly int _column;
        private readonly bool _across;

        private Line(CellStore? cells, StringPool? strings, ValueArray? array, CellValue single, int row, int column, bool across, int length, int stored)
        {
            (_cells, _strings, _array, _single) = (cells, strings, array, single);
            (_row, _column, _across, Length, Stored) = (row, column, across, length, stored);
        }

        public int Length { get; }

        /// <summary>Every place from this one on is empty.</summary>
        public int Stored { get; }

        public CellValue this[int i] =>
            _cells is not null ? _cells.Get(_row + (_across ? 0 : i), _column + (_across ? i : 0))
            : _array is not null ? _array[_across ? _row : i, _across ? i : _column]
            : _single;

        /// <summary>The column <paramref name="index"/> of a source, or with <paramref name="across"/> its row.</summary>
        public static Line Of(EvaluationContext context, FormulaValue source, int index, bool across)
        {
            var (rows, columns) = Size(source);
            var length = across ? columns : rows;
            if (source.Kind == FormulaValueKind.Array)
            {
                return new Line(null, null, source.Array, default, across ? index : 0, across ? 0 : index, across, length, length);
            }

            if (source.Kind != FormulaValueKind.Reference)
            {
                return new Line(null, null, null, source.Scalar, 0, 0, across, 1, 1);
            }

            var first = source.Range.First;
            var (row, column) = (first.Row + (across ? index : 0), first.Col + (across ? 0 : index));
            var cells = context.Access(
                source.Sheet,
                new CellRange(new CellRef(row, column), new CellRef(across ? row : row + length - 1, across ? column + length - 1 : column)));
            var stored = Math.Clamp(across ? cells.ColumnCount - column : cells.RowCount - row, 0, length);
            return new Line(cells, context.Workbook.Strings, null, default, row, column, across, length, stored);
        }

        /// <summary>The characters of a text at a place, without making a string of one in a cell.</summary>
        public ReadOnlySpan<char> Chars(int i) => _cells is not null
            ? _strings!.SpanOf(_cells.TextId(_row + (_across ? 0 : i), _column + (_across ? i : 0)))
            : this[i].Text;
    }

    // What is looked for. Numbers come before texts, logical values, errors and empty cells.
    private sealed class Sought(CellValue value, EvaluationContext context)
    {
        private readonly string _text = value.Kind == CellKind.Text ? value.Text ?? string.Empty : string.Empty;
        private string? _folded;

        public CellKind Kind => value.Kind;

        /// <summary>Below, at or above 0: the value at the place is smaller than this one, equal to it or larger.</summary>
        public int Compare(in Line line, int i)
        {
            var other = line[i];
            var order = Rank(other.Kind).CompareTo(Rank(value.Kind));
            if (order != 0)
            {
                return order;
            }

            switch (value.Kind)
            {
                case CellKind.Number:
                    return ExcelNumbers.Compare(other.Number, value.Number);
                case CellKind.Bool:
                    return other.Number.CompareTo(value.Number);
                case CellKind.Text:
                    var chars = line.Chars(i);
                    _folded ??= ExcelText.Fold(_text);
                    return chars.Equals(_folded, StringComparison.OrdinalIgnoreCase) && Ascii.IsValid(chars)
                        ? 0
                        : ExcelText.Compare(chars.ToString(), _text, context.Culture);
                default:
                    return 0;
            }
        }

        private static int Rank(CellKind kind) => kind == CellKind.Empty ? (int)CellKind.Error + 1 : (int)kind;
    }
}
