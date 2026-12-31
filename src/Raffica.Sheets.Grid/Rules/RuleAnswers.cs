using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>Whether a rule holds for a cell.</summary>
public enum RuleState
{
    /// <summary>It is not known, or not yet: then the rule colours nothing, and none behind it if it stops them.</summary>
    Unknown,
    No,
    Yes,
}

/// <summary>What the engine found out about the rules of a <see cref="FormulaRules"/>, for some cells. Immutable: any thread may read it.</summary>
/// <param name="Area">The cells that were asked about; the frozen rows and columns beside them were too.</param>
/// <param name="Rules">The answers of each rule, by its number. Empty when there is none, or not any more.</param>
public sealed record RuleAnswers(CellRange Area, IReadOnlyList<RuleAnswer> Rules)
{
    /// <summary>The rules the answers belong to. For those of another object they mean nothing.</summary>
    public FormulaRules Of { get; init; } = FormulaRules.None;

    /// <summary>The rules that are not applied, at least not everywhere: Sheets does not calculate them, or they are more than a view has time for.</summary>
    public int Skipped { get; init; }

    /// <summary>Whether something was asked that is not known yet, as a cell waits or a sheet is still to be read: it is worth asking again when that is done.</summary>
    internal bool HasUnknown { get; init; }

    public RuleState StateOf(int rule, CellRef cell) => rule < Rules.Count ? Rules[rule].StateOf(cell) : RuleState.Unknown;

    /// <summary>Nothing is applied: for a workbook of which nothing is calculated.</summary>
    internal static RuleAnswers NoneOf(FormulaRules rules, CellRange area) => new(area, []) { Of = rules, Skipped = rules.Count };
}

/// <summary>The answers of one rule.</summary>
public sealed class RuleAnswer
{
    internal static RuleAnswer Empty { get; } = new([]);

    /// <summary>With more pieces than this each cell is looked up by itself.</summary>
    private const int FewPieces = 8;

    // The parts of the ranges of the rule that were asked about, with a state for each cell, row by row. Mostly one or two; a rule that was copied about has hundreds.
    private readonly (CellRange Range, byte[] States)[] _pieces;
    private readonly Dictionary<CellRef, RuleState>? _cells;

    internal RuleAnswer((CellRange Range, byte[] States)[] pieces)
    {
        _pieces = pieces;
        if (pieces.Length <= FewPieces)
        {
            return;
        }

        _cells = [];
        foreach (var (range, states) in pieces)
        {
            for (var i = 0; i < states.Length; i++)
            {
                _cells[CellOf(range, i)] = (RuleState)states[i];
            }
        }
    }

    public RuleState StateOf(CellRef cell)
    {
        if (_cells is not null)
        {
            return _cells.GetValueOrDefault(cell);
        }

        foreach (var (range, states) in _pieces)
        {
            if (range.Contains(cell))
            {
                return (RuleState)states[((cell.Row - range.First.Row) * Columns(range)) + cell.Col - range.First.Col];
            }
        }

        return RuleState.Unknown;
    }

    internal static CellRef CellOf(CellRange range, int index) => new(range.First.Row + (index / Columns(range)), range.First.Col + (index % Columns(range)));

    private static int Columns(CellRange range) => range.Last.Col - range.First.Col + 1;
}

/// <summary>
/// Asks the engine for the answers of a view, in pieces between other things. It belongs to the thread that owns the workbook, and to the values the cells have: after
/// a change of one a new one is needed.
/// </summary>
internal sealed class RuleAsker
{
    /// <summary>The answers of a view, all rules together. What would be above it is not asked, the least important rules first.</summary>
    public const int MaxAnswers = 500_000;

    private readonly FormulaRules _rules;
    private readonly Calculator _calculator;
    private readonly Worksheet _sheet;
    private readonly CultureInfo _culture;
    private readonly CellRange _area;
    private readonly bool _allWait;
    private readonly (CellRange Range, byte[] States)[][] _pieces;
    private readonly HashSet<int> _skipped = [];
    private int _rule;
    private int _piece;
    private int _cell;

    /// <param name="area">The cells in view, or with those around them.</param>
    /// <param name="parts">The area and what is frozen beside it.</param>
    /// <param name="allWait">Whether no value of a formula is known, as something has changed and may reach any through a sheet that is still to be read.</param>
    public RuleAsker(FormulaRules rules, Calculator calculator, Worksheet sheet, CultureInfo culture, CellRange area, IReadOnlyList<CellRange> parts, bool allWait = false)
    {
        (_rules, _calculator, _sheet, _culture, _area, _allWait) = (rules, calculator, sheet, culture, area, allWait);
        _pieces = new (CellRange, byte[])[rules.Count][];
        var left = (long)MaxAnswers;
        var ofRanges = new Dictionary<List<CellRange>, List<CellRange>>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules.Rules[i];
            if (!ofRanges.TryGetValue(rule.Ranges, out var pieces))
            {
                ofRanges.Add(rule.Ranges, pieces = PiecesOf(rule.Ranges, parts));
            }

            var cells = pieces.Sum(CellsOf);
            var isKnown = rule.Formulas.All(formula => calculator.IsSupported(sheet.Index, formula, rule.Anchor));
            if (!isKnown || cells > left)
            {
                _skipped.Add(i);
                _pieces[i] = [];
                continue;
            }

            left -= cells;
            _pieces[i] = [.. pieces.Select(piece => (piece, new byte[CellsOf(piece)]))];
        }
    }

    public FormulaRules Rules => _rules;

    public CellRange Area => _area;

    /// <summary>See <see cref="RuleAnswers.HasUnknown"/>.</summary>
    public bool HasUnknown { get; private set; }

    /// <summary>The answers so far, the formulas of all cells together.</summary>
    public long Asked { get; private set; }

    /// <summary>Goes on asking; true at the end. False when <paramref name="pause"/> gives true: the next call goes on there and asks the cell anew that was interrupted.</summary>
    public bool Run(Func<bool> pause)
    {
        var isPaused = false;
        for (; _rule < _pieces.Length; (_rule, _piece) = (_rule + 1, 0))
        {
            var rule = _rules.Rules[_rule];
            for (; _piece < _pieces[_rule].Length; (_piece, _cell) = (_piece + 1, 0))
            {
                var (range, states) = _pieces[_rule][_piece];
                for (; _cell < states.Length; _cell++)
                {
                    var state = StateOf(rule, RuleAnswer.CellOf(range, _cell), Asks);
                    if (Asks())
                    {
                        // What it says may come from the pause.
                        return false;
                    }

                    Asked++;
                    HasUnknown |= state == RuleState.Unknown && !_skipped.Contains(_rule);
                    states[_cell] = (byte)state;
                }
            }
        }

        return true;

        bool Asks() => isPaused = isPaused || pause();
    }

    /// <summary>What <see cref="Run"/> has found out when it is done.</summary>
    public RuleAnswers Answers() => new(_area, [.. _pieces.Select(pieces => pieces.Length == 0 ? RuleAnswer.Empty : new RuleAnswer(pieces))])
    {
        Of = _rules,
        Skipped = _skipped.Count,
        HasUnknown = HasUnknown,
    };

    private RuleState StateOf(FormulaRule rule, CellRef cell, Func<bool> pause)
    {
        if (ValueOf(rule, 0, cell, pause) is not { } first)
        {
            return RuleState.Unknown;
        }

        if (rule.Source.Type != "cellIs")
        {
            // The text of a logical value counts as that value, in the words that Sheets has for them.
            return first is { Kind: CellKind.Number or CellKind.Bool, Number: not 0 } || (first.Kind == CellKind.Text && Operand.IsTrue(first.Text)) ? RuleState.Yes : RuleState.No;
        }

        if (!_calculator.IsCurrent(_sheet.Index, cell, _allWait))
        {
            return RuleState.Unknown;
        }

        var value = _sheet.Cells.Get(cell.Row, cell.Col);
        RuleTest? test;
        if (rule.Formulas.Count == 1)
        {
            test = Operand.Of(first) is { } operand ? new CompareTest(FormulaRules.ComparisonOf(rule.Source.Operator)!.Value, operand) : null;
        }
        else if (ValueOf(rule, 1, cell, pause) is { } second)
        {
            test = Operand.Of(first) is { } low && Operand.Of(second) is { } high ? BetweenTest.Of(low, high, rule.Source.Operator == "notBetween", _culture) : null;
        }
        else
        {
            return RuleState.Unknown;
        }

        // Nothing compares with an error, not even as another value.
        return test?.Matches(value, _culture) == true ? RuleState.Yes : RuleState.No;
    }

    private CellValue? ValueOf(FormulaRule rule, int formula, CellRef cell, Func<bool> pause)
    {
        var value = _calculator.EvaluateFrom(_sheet.Index, cell, rule.Formulas[formula], rule.Anchor, pause, out var isRefused, _allWait);
        if (isRefused)
        {
            _skipped.Add(_rule);
        }

        return value;
    }

    private static long CellsOf(CellRange range) => (long)(range.Last.Row - range.First.Row + 1) * (range.Last.Col - range.First.Col + 1);

    private static List<CellRange> PiecesOf(List<CellRange> ranges, IReadOnlyList<CellRange> parts)
    {
        var pieces = new List<CellRange>();
        foreach (var range in ranges)
        {
            foreach (var part in parts)
            {
                var piece = new CellRange(
                    new CellRef(Math.Max(range.First.Row, part.First.Row), Math.Max(range.First.Col, part.First.Col)),
                    new CellRef(Math.Min(range.Last.Row, part.Last.Row), Math.Min(range.Last.Col, part.Last.Col)));
                if (piece.First.Row <= piece.Last.Row && piece.First.Col <= piece.Last.Col)
                {
                    pieces.Add(piece);
                }
            }
        }

        return pieces;
    }
}
