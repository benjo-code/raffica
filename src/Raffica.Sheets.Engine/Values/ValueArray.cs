using System.Diagnostics.CodeAnalysis;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Values;

/// <summary>Values in rows and columns, at least one of each.</summary>
internal sealed class ValueArray
{
    /// <summary>A larger array is not made; a formula that would need one gives #NUM!.</summary>
    public const int MaxValues = 10_000_000;

    private readonly CellValue[] _values;

    private ValueArray(int rows, int columns)
    {
        (Rows, Columns) = (rows, columns);
        _values = new CellValue[rows * columns];
    }

    public int Rows { get; }

    public int Columns { get; }

    public CellValue this[int row, int column]
    {
        get => _values[IndexOf(row, column)];
        set => _values[IndexOf(row, column)] = value;
    }

    /// <summary>An array of empty values; false when it would have more than <see cref="MaxValues"/>.</summary>
    public static bool TryCreate(int rows, int columns, [NotNullWhen(true)] out ValueArray? array)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        array = (long)rows * columns <= MaxValues ? new ValueArray(rows, columns) : null;
        return array is not null;
    }

    private int IndexOf(int row, int column)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)row, (uint)Rows, nameof(row));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)column, (uint)Columns, nameof(column));
        return (row * Columns) + column;
    }
}
