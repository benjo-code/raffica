using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Fill;

/// <summary>
/// The formulas of copied cells at their new places, each read from there: relative references shift, and one that leaves the sheet is <c>#REF!</c>. Cells whose formulas
/// are the same, seen from their places, share one.
/// </summary>
/// <param name="from">The sheet that is copied from.</param>
/// <param name="tiling">Where the cells go.</param>
/// <param name="isLeftOut">Which cells of the target get none.</param>
/// <param name="names">The names that mean something else where the cells go.</param>
internal sealed class CopiedFormulas(Worksheet from, Tiling tiling, Func<CellRef, bool> isLeftOut, SheetNames names)
{
    // Each cell with a formula is listed here, and then known to the calculator. Those with a text of their own take several times as much.
    private const long MostCells = 5_000_000;
    private const long MostTexts = 2_000_000;

    // One long formula of a few kilobytes may be copied to millions of cells; its texts would take gigabytes.
    internal const long MostCharacters = 1 << 27;

    // An array formula is looked at for each cell that is typed into.
    private const int MostArrays = 100_000;

    private long _texts;
    private long _characters;

    private readonly TransposedReferences _transposed = new(from.Name, tiling.Source);

    public List<CellFormula> Formulas { get; } = [];

    public List<(CellRef At, int Formula)> Cells { get; } = [];

    /// <summary>The ranges of the array formulas that fill several cells.</summary>
    public List<CellRange> Arrays { get; } = [];

    /// <summary>Finds out what the formulas are, or why they cannot be copied.</summary>
    public EditRefusal Make()
    {
        foreach (var (id, range) in from.ArrayRanges())
        {
            if (Rectangles.Common(range, tiling.Source) is { } part && PlaceArray(id, range, part) is var refusal and not EditRefusal.None)
            {
                return refusal;
            }
        }

        var cells = from.FormulaCells(tiling.Source);
        if (cells.Sum(tiling.CountImages) > MostCells)
        {
            return EditRefusal.TooLarge;
        }

        var shared = new Dictionary<int, List<CellRef>>();
        foreach (var cell in cells)
        {
            var id = from.Cells.Formula(cell.Row, cell.Col);
            var more = from.Formulas.At(id).More;
            if (more?.Kind is FormulaKind.Array or FormulaKind.DataTable)
            {
                continue;
            }

            var targets = tiling.ImagesOf(cell).Where(to => !isLeftOut(to));
            if (more?.Kind == FormulaKind.Shared && !tiling.IsTransposed)
            {
                if (!shared.TryGetValue(id, out var others))
                {
                    shared[id] = others = [];
                }

                others.AddRange(targets);
            }
            else if (Place(from.Formulas.TextAt(id, cell), cell, [.. targets], more?.OtherAttributes ?? []) is var refusal and not EditRefusal.None)
            {
                return refusal;
            }
        }

        foreach (var (id, targets) in shared)
        {
            var formula = from.Formulas[id];
            if (Place(formula.Text, formula.Anchor, targets, formula.OtherAttributes) is var refusal and not EditRefusal.None)
            {
                return refusal;
            }
        }

        return EditRefusal.None;
    }

    // Excel takes no shared formula with another sheet in it, and a reference that is gone is gone for one cell only.
    private static bool CanBeShared(string text) => !text.Contains('!') && !text.Contains('[');

    /// <summary>Places what is copied of an array formula. One that spills does so from its new cell; the results of the rest of its cells are not copied.</summary>
    private EditRefusal PlaceArray(int id, CellRange range, CellRange part)
    {
        var formula = from.Formulas[id];
        if (formula.Kind == FormulaKind.DataTable || (tiling.IsTransposed && part.First != range.First && !from.IsDynamicArray(range.First)))
        {
            return EditRefusal.CannotMove;
        }

        if (names.AreIn(formula.Text))
        {
            return EditRefusal.CannotMove;
        }

        var spills = from.IsDynamicArray(range.First);
        if (spills && part.First != range.First)
        {
            return EditRefusal.None;
        }

        part = spills ? new CellRange(range.First, range.First) : part;
        if (Formulas.Count + tiling.CountImages(part, joined: false) > MostArrays)
        {
            return EditRefusal.TooLarge;
        }

        foreach (var image in tiling.ImagesOf(part, joined: false))
        {
            var at = image.First;
            if (spills && isLeftOut(at))
            {
                continue;
            }

            string text;
            if (!tiling.IsTransposed)
            {
                text = FormulaShift.Shift(formula.Text, at.Row - range.First.Row, at.Col - range.First.Col);
            }
            else if (!_transposed.TryTranspose(formula.Text, range.First, at, out text))
            {
                return EditRefusal.CannotMove;
            }

            _characters += text.Length;
            if (text.Length > FormulaLimits.Length || _characters > MostCharacters)
            {
                return EditRefusal.TooLarge;
            }

            Cells.Add((at, Formulas.Count));
            Formulas.Add(new CellFormula(FormulaKind.Array, text, at, image, formula.OtherAttributes));
            if (!spills)
            {
                Arrays.Add(image);
            }
        }

        return EditRefusal.None;
    }

    /// <summary>Gives cells of the target a formula that says <paramref name="text"/> in the cell <paramref name="at"/>.</summary>
    private EditRefusal Place(string text, CellRef at, List<CellRef> targets, IReadOnlyList<RawAttr> attributes)
    {
        if (targets.Count == 0)
        {
            return EditRefusal.None;
        }

        if (names.AreIn(text))
        {
            return EditRefusal.CannotMove;
        }

        if (tiling.IsTransposed || targets.Count == 1 || !CanBeShared(text) || !CornersOf(targets).All(corner => FormulaShift.Shift(text, corner.Row - at.Row, corner.Col - at.Col) is var there
            && CanBeShared(there) && there.Length <= FormulaLimits.Length))
        {
            _texts += targets.Count;
            if (_texts > MostTexts)
            {
                return EditRefusal.TooLarge;
            }

            foreach (var to in targets)
            {
                var own = string.Empty;
                if (tiling.IsTransposed && !_transposed.TryTranspose(text, at, to, out own))
                {
                    return EditRefusal.CannotMove;
                }

                own = tiling.IsTransposed ? own : FormulaShift.Shift(text, to.Row - at.Row, to.Col - at.Col);
                _characters += own.Length;
                if (own.Length > FormulaLimits.Length || _characters > MostCharacters)
                {
                    return EditRefusal.TooLarge;
                }

                Cells.Add((to, Formulas.Count));
                Formulas.Add(new CellFormula(FormulaKind.Normal, own, to, null, attributes));
            }

            return EditRefusal.None;
        }

        // The range of a shared formula begins at its first cell, row by row.
        targets.Sort((a, b) => a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.Col.CompareTo(b.Col));
        for (var i = 0; i < targets.Count;)
        {
            var (anchor, last, start) = (targets[i], targets[i], i);
            for (; i < targets.Count && targets[i].Col >= anchor.Col; i++)
            {
                last = new CellRef(targets[i].Row, Math.Max(last.Col, targets[i].Col));
                Cells.Add((targets[i], Formulas.Count));
            }

            var isShared = i - start > 1;
            Formulas.Add(new CellFormula(isShared ? FormulaKind.Shared : FormulaKind.Normal, FormulaShift.Shift(text, anchor.Row - at.Row, anchor.Col - at.Col), anchor,
                isShared ? new CellRange(anchor, last) : null, attributes));
        }

        return EditRefusal.None;
    }

    private static CellRef[] CornersOf(List<CellRef> cells)
    {
        var (top, bottom) = (cells.Min(cell => cell.Row), cells.Max(cell => cell.Row));
        var (left, right) = (cells.Min(cell => cell.Col), cells.Max(cell => cell.Col));
        return [new CellRef(top, left), new CellRef(top, right), new CellRef(bottom, left), new CellRef(bottom, right)];
    }
}
