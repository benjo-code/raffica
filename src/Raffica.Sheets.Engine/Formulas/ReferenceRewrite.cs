using System.Globalization;
using System.Text;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>
/// Makes the references of a formula follow cells that are inserted, deleted or moved, as Excel does it (probed, testdata/sheets-shifts). The formulas are the ones
/// of a file, without "=". Only a reference that changes is written again, and of it only what changes; everything else stays byte for byte, and a formula
/// without a change comes back as the same string.
/// </summary>
/// <remarks>
/// <para>
/// All methods are false, with the formula itself as the result, when the formula cannot be read, when a move would leave the sheet, when the result would be too long
/// or could be read in another way, and for the few moves whose result in Excel follows no known rule. The caller then refuses the whole shift.
/// </para>
/// <para>References to several sheets ("Data:Last!A1"), to other workbooks and to columns of tables never change; Excel leaves the first two as they are too.</para>
/// </remarks>
public static class ReferenceRewrite
{
    private const string Gone = "#REF!";

    /// <summary>
    /// Rewrites a formula that stays on the sheet <paramref name="formulaSheet"/>, wherever its own cell goes: a formula does not depend on the place of its cell. One
    /// that moves with the area to another sheet belongs to <see cref="TryRewriteMoved"/>.
    /// </summary>
    public static bool TryRewrite(string formula, int formulaSheet, Shift shift, Workbook workbook, out string result) =>
        new Pass(formula, formulaSheet, shift, workbook).TryRun(out result);

    /// <summary>
    /// Rewrites a formula of a cell that a <see cref="ShiftKind.Move"/> takes along. On another sheet a reference to cells that stayed gets the name of the old sheet, one
    /// to cells that moved too stays without a name, and a range of which only a part moved keeps that part, as in Excel.
    /// </summary>
    public static bool TryRewriteMoved(string formula, Shift shift, Workbook workbook, out string result) =>
        new Pass(formula, shift.Sheet, shift, workbook) { IsMoved = true }.TryRun(out result);

    /// <summary>
    /// Rewrites what a defined name stands for; <paramref name="nameSheet"/> is the sheet the name is limited to, null for the whole workbook. Only what has a dollar
    /// sign follows: the rest of a reference in a name has its place from the cell that asks.
    /// </summary>
    public static bool TryRewriteName(string formula, int? nameSheet, Shift shift, Workbook workbook, out string result) =>
        new Pass(formula, nameSheet ?? Pass.NoSheet, shift, workbook) { IsName = true }.TryRun(out result);

    /// <summary>The two ends of a reference by their zero-based rows and columns, in the order they are written.</summary>
    private readonly record struct Ends(CellRef First, CellRef Last)
    {
        public Box Box => new(
            new Lines(Math.Min(First.Row, Last.Row), Math.Max(First.Row, Last.Row)), new Lines(Math.Min(First.Col, Last.Col), Math.Max(First.Col, Last.Col)));

        public static Ends Of(in Token token) => new(
            new CellRef(Math.Max(token.First.Row, 0), Math.Max(token.First.Col, 0)),
            new CellRef(token.Last.Row < 0 ? Box.Limit(true) : token.Last.Row, token.Last.Col < 0 ? Box.Limit(false) : token.Last.Col));

        /// <summary>Another rectangle with its ends in the same order.</summary>
        public Ends With(Box box)
        {
            var (isUpward, isLeftward) = (First.Row > Last.Row, First.Col > Last.Col);
            return new Ends(
                new CellRef(isUpward ? box.Rows.Last : box.Rows.First, isLeftward ? box.Columns.Last : box.Columns.First),
                new CellRef(isUpward ? box.Rows.First : box.Rows.Last, isLeftward ? box.Columns.First : box.Columns.Last));
        }
    }

    private sealed class Pass
    {
        public const int NoSheet = -1;

        private readonly string _formula;
        private readonly int _home;
        private readonly Shift _shift;
        private readonly Workbook _workbook;
        private readonly ShiftRules _rules;
        private readonly int _toSheet;
        private readonly string _source;
        private readonly string _target;
        private StringBuilder? _written;
        private int _copied;
        private HashSet<string>? _oldNames;

        public Pass(string formula, int home, Shift shift, Workbook workbook)
        {
            ArgumentNullException.ThrowIfNull(formula);
            ArgumentNullException.ThrowIfNull(workbook);
            (_formula, _home, _shift, _workbook) = (formula, home, shift, workbook);
            _rules = new ShiftRules(shift);
            _toSheet = _rules.LeavesSheet ? shift.ToSheet : shift.Sheet;
            _source = workbook.Sheets[shift.Sheet].Name;
            _target = workbook.Sheets[_toSheet].Name;
        }

        public bool IsMoved { get; init; }

        public bool IsName { get; init; }

        public bool TryRun(out string result)
        {
            result = _formula;
            if (!_rules.IsPossible || !IsReadable(_formula, out var tokens) || !TryAll(tokens))
            {
                return false;
            }

            if (_written is null)
            {
                return true;
            }

            var written = _written.Append(_formula, _copied, _formula.Length - _copied).ToString();
            if (!IsReadable(written, out var after) || !IsSameShape(tokens, after))
            {
                return false;
            }

            result = written;
            return true;
        }

        private static bool IsReadable(string formula, out List<Token> tokens)
        {
            tokens = [];
            if (FormulaText.Check(formula) != FormulaProblem.None)
            {
                return false;
            }

            tokens = Lexer.Read(formula);
            return true;
        }

        /// <summary>Whether a new text has the same parts, a reference that became "#REF!" aside: "name:Data!A1" would be two sheets.</summary>
        private static bool IsSameShape(List<Token> before, List<Token> after)
        {
            if (before.Count != after.Count)
            {
                return false;
            }

            for (var i = 0; i < before.Count; i++)
            {
                var isSame = before[i].Kind == after[i].Kind || (before[i].Kind == TokenKind.Reference && after[i].Kind == TokenKind.Error);
                if (!isSame)
                {
                    return false;
                }
            }

            return true;
        }

        private bool TryAll(List<Token> tokens)
        {
            foreach (var token in tokens)
            {
                var isDone = token.Kind switch
                {
                    TokenKind.Reference => TryReference(token),
                    TokenKind.Name when IsMoved && _rules.LeavesSheet && token.Sheet is null && IsOldName(token.Text) => TryPrefix(token.Start, 0, _source),
                    TokenKind.Function when IsMoved && _rules.LeavesSheet && IsOldName(token.Text) => false,
                    _ => true,
                };
                if (!isDone)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Whether a name is one of the old sheet: on another sheet it needs the sheet in front of it. Excel makes a second name there instead.</summary>
        private bool IsOldName(string word)
        {
            _oldNames ??= _workbook.Names.Where(n => n.SheetIndex == _shift.Sheet).Select(n => n.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return _oldNames.Contains(word);
        }

        private int SheetOf(in Token token)
        {
            if (token.Sheet is not { } sheet)
            {
                return _home;
            }

            return string.Equals(sheet, _source, StringComparison.OrdinalIgnoreCase) ? _shift.Sheet
                : string.Equals(sheet, _target, StringComparison.OrdinalIgnoreCase) ? _toSheet
                : NoSheet;
        }

        private bool TryReference(in Token token)
        {
            var isRange = _formula.AsSpan(token.TargetStart, token.End - token.TargetStart).Contains(':');
            var ends = Ends.Of(token);
            if (IsMoved && _rules.LeavesSheet && token.Sheet is null)
            {
                var part = ends.Box;
                return _rules.TryCarryPart(ref part) ? Write(token, ends, ends.With(part), isRange) : TryPrefix(token.Start, 0, _source);
            }

            var sheet = SheetOf(token);
            var isUnknown = IsName && token.Sheet is null && _home == NoSheet;
            if (!isUnknown && sheet != _shift.Sheet && sheet != _toSheet)
            {
                return true;
            }

            var now = ends;
            if (isUnknown)
            {
                // Excel never writes such a name: its reference is to the sheet that asks, so it could stay for one and change for another.
                return OfName(token, isRange, _shift.Sheet, ref now) == ShiftOutcome.Kept && now == ends
                    && OfName(token, isRange, _toSheet, ref now) == ShiftOutcome.Kept && now == ends;
            }

            var outcome = IsName ? OfName(token, isRange, sheet, ref now) : Of(isRange, sheet, ref now);

            switch (outcome)
            {
                case ShiftOutcome.Unclear:
                    return false;
                case ShiftOutcome.Deleted:
                    Replace(token.TargetStart, token.End).Append(Gone);
                    return true;
                case ShiftOutcome.Carried when _rules.LeavesSheet:
                    return TryPrefix(token.Start, token.TargetStart - token.Start, _target) && Write(token, ends, now, isRange);
                default:
                    return Write(token, ends, now, isRange);
            }
        }

        private ShiftOutcome Of(bool isRange, int sheet, ref Ends ends)
        {
            var box = ends.Box;
            var outcome = sheet == _toSheet && _rules.LeavesSheet ? _rules.OnTarget(ref box) : _rules.OnSource(ref box, isRange);
            ends = ends.With(box);
            return outcome;
        }

        /// <summary>
        /// In a name a part without a dollar sign is a distance. Excel lets a range follow as a whole only when both ends have the same dollar signs, and otherwise each
        /// end on its own.
        /// </summary>
        private ShiftOutcome OfName(in Token token, bool isRange, int sheet, ref Ends ends)
        {
            var (first, last) = (token.First, token.Last);
            if (_rules.Kind is ShiftKind.InsertRows or ShiftKind.DeleteRows or ShiftKind.InsertColumns or ShiftKind.DeleteColumns)
            {
                var rows = _rules.Kind is ShiftKind.InsertRows or ShiftKind.DeleteRows;
                if ((rows ? first.Row : first.Col) < 0)
                {
                    return ShiftOutcome.Kept;
                }

                var (isFirstFixed, isLastFixed) = rows ? (first.FixedRow, last.FixedRow) : (first.FixedColumn, last.FixedColumn);
                if (first.FixedRow == last.FixedRow && first.FixedColumn == last.FixedColumn)
                {
                    return isFirstFixed ? Of(isRange, sheet, ref ends) : ShiftOutcome.Kept;
                }

                var (from, to) = (ends.First, ends.Last);
                var outcome = isFirstFixed ? OfCell(sheet, ref from) : ShiftOutcome.Kept;
                if (outcome == ShiftOutcome.Kept && isLastFixed)
                {
                    outcome = OfCell(sheet, ref to);
                }

                ends = new Ends(from, to);
                return outcome;
            }

            var isFirst = (first.FixedRow || first.Row < 0) && (first.FixedColumn || first.Col < 0);
            var isLast = (last.FixedRow || last.Row < 0) && (last.FixedColumn || last.Col < 0);
            if (isFirst == isLast)
            {
                return isFirst ? Of(isRange, sheet, ref ends) : ShiftOutcome.Kept;
            }

            // Columns or rows with one dollar sign, and one end that goes to another sheet alone: Excel writes something that is wrong.
            var cell = isFirst ? ends.First : ends.Last;
            var before = cell;
            var one = first.Row < 0 || first.Col < 0 ? OfHalfFixedLines(sheet, ends) : OfCell(sheet, ref cell);
            if (one == ShiftOutcome.Carried && _rules.LeavesSheet)
            {
                return ShiftOutcome.Unclear;
            }

            ends = cell == before ? ends : isFirst ? ends with { First = cell } : ends with { Last = cell };
            return one;
        }

        private ShiftOutcome OfHalfFixedLines(int sheet, Ends ends)
        {
            var before = ends;
            return _rules.Kind == ShiftKind.Move && (Of(true, sheet, ref ends) != ShiftOutcome.Kept || ends != before) ? ShiftOutcome.Unclear : ShiftOutcome.Kept;
        }

        private ShiftOutcome OfCell(int sheet, ref CellRef cell)
        {
            var ends = new Ends(cell, cell);
            var outcome = Of(false, sheet, ref ends);
            cell = ends.First;
            return outcome;
        }

        /// <summary>Copies the text up to a place and goes on behind another one.</summary>
        private StringBuilder Replace(int start, int end)
        {
            _written ??= new StringBuilder(_formula.Length + 32);
            _written.Append(_formula, _copied, start - _copied);
            _copied = end;
            return _written;
        }

        private bool TryPrefix(int start, int length, string sheet)
        {
            if (SheetPrefix.Of(sheet) is not { } prefix)
            {
                return false;
            }

            Replace(start, start + length).Append(prefix);
            return true;
        }

        private bool Write(in Token token, Ends before, Ends now, bool isRange)
        {
            if (now == before)
            {
                return true;
            }

            var end = token.End;
            if (!isRange)
            {
                WriteEnd(token.TargetStart, end, token.First, now.First.Row, now.First.Col);
                return true;
            }

            // Cells that now go through the whole sheet are written as columns or rows, as Excel does it.
            var box = now.Box;
            var isWholeRows = box.IsWhole(rows: false) && token.First.Row >= 0;
            var isWholeColumns = box.IsWhole(rows: true) && !isWholeRows;
            var colon = _formula.IndexOf(':', token.TargetStart);
            var second = colon + 1;
            while (char.IsWhiteSpace(_formula[second]))
            {
                second++;
            }

            var firstEnd = colon;
            while (char.IsWhiteSpace(_formula[firstEnd - 1]))
            {
                firstEnd--;
            }

            WriteEnd(token.TargetStart, firstEnd, token.First, isWholeColumns ? NoSheet : now.First.Row, isWholeRows ? NoSheet : now.First.Col);
            WriteEnd(second, end, token.Last, isWholeColumns ? NoSheet : now.Last.Row, isWholeRows ? NoSheet : now.Last.Col);
            return true;
        }

        /// <summary>
        /// Writes one end of a reference, -1 for a part that it no longer has. What does not change keeps its characters; a part that is new ("A:A" of which only some
        /// rows are left) has a dollar sign, as in Excel.
        /// </summary>
        private void WriteEnd(int start, int end, RefPart old, int row, int col)
        {
            var text = _formula.AsSpan(start, end - start);
            var letters = old.FixedColumn ? 1 : 0;
            var digits = letters;
            while (digits < text.Length && char.IsAsciiLetter(text[digits]))
            {
                digits++;
            }

            var result = Replace(start, end);
            if (col >= 0)
            {
                if (old.FixedColumn || old.Col < 0)
                {
                    result.Append('$');
                }

                if (col == old.Col)
                {
                    result.Append(text[letters..digits]);
                }
                else
                {
                    // The name of the cell in the first row, without its "1".
                    var name = new CellRef(0, col).ToString();
                    result.Append(name, 0, name.Length - 1);
                }
            }

            if (row >= 0)
            {
                if (old.FixedRow || old.Row < 0)
                {
                    result.Append('$');
                }

                if (row == old.Row)
                {
                    result.Append(text[(digits + (old.FixedRow ? 1 : 0))..]);
                }
                else
                {
                    result.Append(CultureInfo.InvariantCulture, $"{row + 1}");
                }
            }
        }
    }
}
