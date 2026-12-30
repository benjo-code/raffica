namespace Raffica.Sheets.Model;

/// <summary>The formulas of a sheet as they were when <see cref="FormulaTable.Snapshot"/> was called. Immutable: any thread may read it while the table is written.</summary>
public sealed class FormulaSnapshot
{
    private readonly FormulaEntry[]?[] _chunks;

    internal FormulaSnapshot(FormulaEntry[]?[] chunks, int count) => (_chunks, Count) = (chunks, count);

    /// <summary>One past the last id.</summary>
    public int Count { get; }

    /// <summary>
    /// The text of a formula as the cell <paramref name="at"/> reads it, without the equals sign: a shared formula is shifted from its anchor. Null for an id that the
    /// table did not have, or had let go of.
    /// </summary>
    public string? TextAt(int id, CellRef at) => (uint)id < (uint)Count && _chunks[id >> FormulaTable.Shift] is { } chunk ? chunk[id & (FormulaTable.ChunkSize - 1)].TextAt(at) : null;
}
