using System.Runtime.CompilerServices;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>A row or column of a corner, as <see cref="RefEnd"/> has it.</summary>
internal readonly record struct Place(bool IsFixed, int Value);

/// <summary>The cells between the outermost of some places, along the rows or along the columns of a sheet.</summary>
internal sealed class Extent
{
    private readonly int _size;

    // Those that may be the outermost ones: the fixed ones first, each kind from the least.
    private readonly List<Place> _places;

    // Whether an offset may come in at the other side of the sheet: then no two of them have an order.
    private readonly bool _isLoose;

    public Extent(int size, IEnumerable<Place> places, bool wraps)
    {
        (_size, _places) = (size, [.. places.Distinct().OrderBy(place => !place.IsFixed).ThenBy(place => place.Value)]);
        _isLoose = wraps && !_places[^1].IsFixed;
        var fixedOnes = _places.Count(place => place.IsFixed);
        KeepEnds(0, fixedOnes);
        if (!_isLoose)
        {
            KeepEnds(Math.Min(fixedOnes, 2), _places.Count - Math.Min(fixedOnes, 2));
        }
    }

    public IReadOnlyList<Place> Places => _places;

    // The number of rows or columns where it is the same for every cell of the formula.
    private int? Length => _isLoose || _places[0].IsFixed != _places[^1].IsFixed ? null : _places[^1].Value - _places[0].Value + 1;

    /// <summary>Pairs of places, one of which is the outermost one wherever the formula stands. None of them reaches further.</summary>
    public List<(Place First, Place Last)> Pairs()
    {
        if (_places.Count == 1)
        {
            return [(_places[0], _places[0])];
        }

        var pairs = new List<(Place, Place)>();
        for (var i = 0; i < _places.Count; i++)
        {
            for (var j = i + 1; j < _places.Count; j++)
            {
                pairs.Add((_places[i], _places[j]));
            }
        }

        return pairs;
    }

    /// <summary>What SUMIF reads along this side of its sum range when it gives it the length of <paramref name="shape"/>: at least that, and itself when that is all.</summary>
    public Extent Resized(Extent shape)
    {
        if (IsAlwaysAsLongAs(shape) || (Length is { } own && shape.Length is { } wanted && wanted <= own))
        {
            return this;
        }

        var last = _size - 1;
        if (Length is not null && shape.Length is { } length)
        {
            var (first, end) = (_places[0], _places[0].Value + length - 1);
            if (first.IsFixed)
            {
                return new Extent(_size, [first, new Place(true, Math.Min(end, last))], wraps: false);
            }

            // Excel cuts the range at the edge of the sheet. An end that is not below that of the other range never gets there: that one is #REF! first.
            if (!shape._places[^1].IsFixed && end <= shape._places[^1].Value)
            {
                return new Extent(_size, [first, new Place(false, end)], wraps: false);
            }
        }

        // It ends somewhere before the edge.
        return new Extent(_size, [.. _places, new Place(true, last)], _isLoose);
    }

    // "$B$1:B5" beside "$A$1:A5": each place as far from its counterpart as the others.
    private bool IsAlwaysAsLongAs(Extent other) =>
        !_isLoose && !other._isLoose && _places.Count == other._places.Count
        && _places.Zip(other._places).All(pair => pair.First.IsFixed == pair.Second.IsFixed
            && pair.First.Value - pair.Second.Value == _places[0].Value - other._places[0].Value);

    // Of places of one kind only the least and the greatest count.
    private void KeepEnds(int start, int count)
    {
        if (count > 2)
        {
            _places.RemoveRange(start + 1, count - 2);
        }
    }
}

/// <summary>
/// Cells that a part of a formula may give a reference to, those between some corners. <paramref name="Sheet"/> is <see cref="SheetId.None"/> for the sheet of the formula.
/// <paramref name="IsWithin"/>: the reference lies somewhere in them and may be smaller.
/// </summary>
internal sealed record ReadArea(SheetId Sheet, Extent Rows, Extent Columns, bool Wraps, bool IsWithin = false)
{
    /// <summary>In the place of an area: a reference that only the calculation knows.</summary>
    public static readonly ReadArea Calculated = new(SheetId.None, new Extent(1, [default], false), new Extent(1, [default], false), false);
}

/// <summary>
/// Finds what a formula reads outside the references it is written with: the rectangle of ":" around two operands, and the range that SUMIF makes of a sum range of
/// another shape. Either is known from the text and becomes references, or the formula has to be volatile. "#" is not looked at but as an operand of these two.
/// </summary>
internal sealed class ReadAreas(SheetId sheet)
{
    // More than any formula needs whose corners have an order.
    private const int MostReferences = 36;

    // The areas of the LET names by their slots, and those of the ranges: each is found once, however often a name stands for it.
    private readonly List<ReadArea?> _locals = [];
    private readonly Dictionary<Node, ReadArea?> _ranges = [];

    /// <summary>The value of the next LET name.</summary>
    public void AddLocal(Node value) => _locals.Add(Of(value));

    /// <summary>Adds what a chain of ":" reads. False when only the calculation knows.</summary>
    public bool TryAddRange(OperatorNode range, List<Reference> into)
    {
        var area = Around(range.Operands);
        _ranges.Add(range, area);
        return TryAdd(area, into);
    }

    /// <summary>Adds what SUMIF reads of a sum range that has not the shape of the range it looks at. False when only the calculation knows.</summary>
    public bool TryAddSum(Node range, Node sum, List<Reference> into)
    {
        if (Of(range) is not { } shape || Of(sum) is not { } area)
        {
            // Not two ranges: #VALUE!.
            return true;
        }

        // The sum range is counted from its first cell, so that one has to be known. The other range may well be smaller.
        if (shape == ReadArea.Calculated || area == ReadArea.Calculated || area.IsWithin)
        {
            return false;
        }

        var (rows, columns) = (area.Rows.Resized(shape.Rows), area.Columns.Resized(shape.Columns));
        return (rows == area.Rows && columns == area.Columns) || TryAdd(area with { Rows = rows, Columns = columns }, into);
    }

    private static bool TryAdd(ReadArea? area, List<Reference> into)
    {
        if (area is null)
        {
            return true;
        }

        if (area == ReadArea.Calculated)
        {
            return false;
        }

        var (rows, columns) = (area.Rows.Pairs(), area.Columns.Pairs());
        if (rows.Count * columns.Count > MostReferences)
        {
            return false;
        }

        foreach (var (top, bottom) in rows)
        {
            foreach (var (left, right) in columns)
            {
                var first = new RefEnd(top.Value, left.Value, top.IsFixed, left.IsFixed);
                var last = new RefEnd(bottom.Value, right.Value, bottom.IsFixed, right.IsFixed);
                into.Add(new Reference(area.Sheet, first, last) { Wraps = area.Wraps });
            }
        }

        return true;
    }

    // The cells that the reference of a node lies in; null when the node never gives one.
    private ReadArea? Of(Node node) => !RuntimeHelpers.TryEnsureSufficientExecutionStack() ? ReadArea.Calculated : node switch
    {
        ReferenceNode reference => Of(reference.Reference),
        LocalNode local => _locals[local.Slot],
        LetNode let => Of(let.Body),

        // A sign makes a value of a reference, "@" takes a cell of it.
        UnaryNode unary => unary.Operators.All(op => op == UnaryOperator.Implicit) ? Within(Of(unary.Operand)) : null,
        OperatorNode { Operators: [Operator.Range, ..] } => _ranges[node],

        // What two ranges share lies in the first one.
        OperatorNode { Operators: [Operator.Intersect, ..] } intersection => Within(Of(intersection.Operands[0])),
        FunctionNode or SpillNode => ReadArea.Calculated,
        _ => null,
    };

    private static ReadArea? Within(ReadArea? area) => area is null || area == ReadArea.Calculated ? area : area with { IsWithin = true };

    private static ReadArea Of(Reference reference)
    {
        var (first, last) = (reference.First, reference.Last);

        // Only an offset can come in at the other side.
        var wraps = reference.Wraps && !(first.FixedRow && first.FixedColumn && last.FixedRow && last.FixedColumn);
        return new ReadArea(
            reference.Sheet,
            new Extent(CellRef.MaxRows, [new Place(first.FixedRow, first.Row), new Place(last.FixedRow, last.Row)], wraps),
            new Extent(CellRef.MaxColumns, [new Place(first.FixedColumn, first.Col), new Place(last.FixedColumn, last.Col)], wraps),
            wraps);
    }

    private ReadArea? Around(IReadOnlyList<Node> operands)
    {
        var areas = new List<ReadArea>(operands.Count);
        foreach (var operand in operands)
        {
            // With an operand that is no reference, or one of another sheet, the whole is an error.
            if (Of(operand) is not { } area || (area != ReadArea.Calculated && areas.Find(other => other != ReadArea.Calculated) is { } first && SheetOf(first) != SheetOf(area)))
            {
                return null;
            }

            areas.Add(area);
        }

        if (areas.Contains(ReadArea.Calculated))
        {
            return ReadArea.Calculated;
        }

        var wraps = areas.Any(area => area.Wraps);
        return new ReadArea(
            areas[0].Sheet,
            new Extent(CellRef.MaxRows, areas.SelectMany(area => area.Rows.Places), wraps),
            new Extent(CellRef.MaxColumns, areas.SelectMany(area => area.Columns.Places), wraps),
            wraps,
            areas.Any(area => area.IsWithin));
    }

    private SheetId SheetOf(ReadArea area) => area.Sheet == SheetId.None ? sheet : area.Sheet;
}
