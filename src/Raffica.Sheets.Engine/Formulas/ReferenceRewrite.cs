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
/// or could be read in another way, and where Excel's result follows no known rule or could mean something else. The caller then refuses the whole shift.
/// </para>
/// <para>References to several sheets ("Data:Last!A1"), to other workbooks and to columns of tables never change when cells do; Excel leaves the first two as they are too.</para>
/// </remarks>
public static partial class ReferenceRewrite
{
    private const string Gone = "#REF!";

    /// <summary>
    /// Rewrites a formula that stays on the sheet <paramref name="formulaSheet"/>, wherever its own cell goes. One that a move takes along belongs to
    /// <see cref="TryRewriteMoved"/>.
    /// </summary>
    /// <param name="formula">The formula.</param>
    /// <param name="formulaSheet">The sheet of the formula.</param>
    /// <param name="shift">What happens to the cells.</param>
    /// <param name="workbook">The workbook before the shift.</param>
    /// <param name="result">The formula afterwards.</param>
    /// <param name="isArray">
    /// Whether it is an array formula. In any other one "C5:C9*2" stands for the cell in the row or column of the formula, and Excel leaves such a range when its cells
    /// move, unless the formula reads one of them in another way too. So a move that would change nothing but such ranges is refused.
    /// </param>
    public static bool TryRewrite(string formula, SheetId formulaSheet, Shift shift, Workbook workbook, out string result, bool isArray = false) =>
        new Pass(formula, formulaSheet, shift, workbook) { IsArray = isArray }.TryRun(out result);

    /// <summary>
    /// As <see cref="TryRewrite(string, SheetId, Shift, Workbook, out string, bool)"/> for an array formula, when the workbook is another one by now: a shift is followed
    /// again after its sheet was removed or got another name.
    /// </summary>
    /// <param name="formula">The formula.</param>
    /// <param name="formulaSheet">The sheet of the formula.</param>
    /// <param name="shift">What happened to the cells.</param>
    /// <param name="names">What its sheets were called then, as <see cref="SheetsOf(Shift, Workbook)"/> gave it.</param>
    /// <param name="result">The formula afterwards.</param>
    internal static bool TryRewrite(string formula, SheetId formulaSheet, Shift shift, (string From, string To) names, out string result) =>
        new Pass(formula, formulaSheet, shift, names) { IsArray = true }.TryRun(out result);

    /// <summary>The names of the sheet whose cells a shift moves and of the one they come to, which is the same but for some moves.</summary>
    internal static (string From, string To) SheetsOf(Shift shift, Workbook workbook)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        return (workbook.Sheet(shift.Sheet).Name, workbook.Sheet(new ShiftRules(shift).LeavesSheet ? shift.ToSheet : shift.Sheet).Name);
    }

    /// <summary>
    /// Rewrites a formula of a cell that a <see cref="ShiftKind.Move"/> takes along. On another sheet a reference to cells that stayed gets the name of the old sheet, one
    /// to cells that moved too stays without a name, and a range of which only a part moved keeps that part, as in Excel.
    /// </summary>
    /// <param name="formula">The formula.</param>
    /// <param name="shift">The move.</param>
    /// <param name="workbook">The workbook before the move.</param>
    /// <param name="result">The formula afterwards.</param>
    /// <param name="sheetNames">What <see cref="NamesOf"/> gives for the sheet that the cells leave: made once for all formulas of a move, or anew for each without it.</param>
    public static bool TryRewriteMoved(string formula, Shift shift, Workbook workbook, out string result, IReadOnlySet<string>? sheetNames = null) =>
        new Pass(formula, shift.Sheet, shift, workbook) { IsMoved = true, SheetNames = sheetNames }.TryRun(out result);

    /// <summary>The defined names that are limited to a sheet.</summary>
    public static IReadOnlySet<string> NamesOf(Workbook workbook, SheetId sheet)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        return workbook.Names.Where(n => n.Sheet == sheet).Select(n => n.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Rewrites what a defined name stands for; <paramref name="nameSheet"/> is the sheet the name is limited to, null for the whole workbook. Only what has a dollar
    /// sign follows: the rest of a reference in a name has its place from the cell that asks.
    /// </summary>
    public static bool TryRewriteName(string formula, SheetId? nameSheet, Shift shift, Workbook workbook, out string result) =>
        new Pass(formula, nameSheet ?? SheetId.None, shift, workbook) { IsName = true }.TryRun(out result);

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
        // The row or column of an end that has only the other one: "A:C" has no rows.
        private const int NoPart = -1;

        private readonly string _formula;

        // None for a name of the whole workbook.
        private readonly SheetId _home;
        private readonly Shift _shift;

        // Null when only the names of the sheets are known. Cells that a move takes along need more.
        private readonly Workbook? _workbook;
        private readonly ShiftRules _rules;
        private readonly SheetId _toSheet;
        private readonly string _source;
        private readonly string _target;
        private StringBuilder? _written;
        private int _copied;
        private bool _isFollowed;
        private bool _isInDoubt;

        public Pass(string formula, SheetId home, Shift shift, Workbook workbook)
            : this(formula, home, shift, SheetsOf(shift, workbook)) => _workbook = workbook;

        public Pass(string formula, SheetId home, Shift shift, (string From, string To) names)
        {
            ArgumentNullException.ThrowIfNull(formula);
            (_formula, _home, _shift) = (formula, home, shift);
            (_source, _target) = names;
            _rules = new ShiftRules(shift);
            _toSheet = _rules.LeavesSheet ? shift.ToSheet : shift.Sheet;
        }

        public bool IsMoved { get; init; }

        public bool IsName { get; init; }

        public bool IsArray { get; init; }

        public IReadOnlySet<string>? SheetNames { get; set; }

        public bool TryRun(out string result)
        {
            result = _formula;
            if (!_rules.IsPossible || !IsReadable(_formula, out var tokens) || !TryAll(tokens) || (_isInDoubt && !_isFollowed))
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
            bool[]? wholes = null;
            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                var length = _written?.Length ?? 0;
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

                if (_rules.Kind == ShiftKind.Move && !IsMoved && !IsName && (_written?.Length ?? 0) > length)
                {
                    var isOneCell = token.First.Row >= 0 && token.First.Col >= 0 && (token.First.Row, token.First.Col) == (token.Last.Row, token.Last.Col);
                    var isWhole = isOneCell || (wholes ??= WholeRanges.Of(tokens, IsArray))[i];
                    _isFollowed |= isWhole;
                    _isInDoubt |= !isWhole;
                }
            }

            return true;
        }

        /// <summary>Whether a name is one of the old sheet: on another sheet it needs the sheet in front of it. Excel makes a second name there instead.</summary>
        private bool IsOldName(string word)
        {
            SheetNames ??= NamesOf(_workbook!, _shift.Sheet);
            return SheetNames.Contains(word);
        }

        private SheetId SheetOf(in Token token)
        {
            if (token.Sheet is not { } sheet)
            {
                return _home;
            }

            return string.Equals(sheet, _source, StringComparison.OrdinalIgnoreCase) ? _shift.Sheet
                : string.Equals(sheet, _target, StringComparison.OrdinalIgnoreCase) ? _toSheet
                : SheetId.None;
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
            var isUnknown = IsName && token.Sheet is null && _home == SheetId.None;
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

        private ShiftOutcome Of(bool isRange, SheetId sheet, ref Ends ends)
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
        private ShiftOutcome OfName(in Token token, bool isRange, SheetId sheet, ref Ends ends)
        {
            var (first, last) = (token.First, token.Last);
            var hasOneSign = first.FixedRow != last.FixedRow || first.FixedColumn != last.FixedColumn;
            if (hasOneSign && (first.Col < 0 || (first.Row < 0 && _rules.Kind != ShiftKind.InsertRows)))
            {
                // Excel makes other cells of "$C:C", also when rows are deleted, and has no rule for it that was found.
                return ShiftOutcome.Unclear;
            }

            var isFirst = (first.FixedRow || first.Row < 0) && (first.FixedColumn || first.Col < 0);
            var isLast = (last.FixedRow || last.Row < 0) && (last.FixedColumn || last.Col < 0);
            if (_rules.WholeRows is { } rows)
            {
                if ((rows ? first.Row : first.Col) < 0)
                {
                    return ShiftOutcome.Kept;
                }

                var old = ends;
                var outcome = OfNameAlong(token, isRange, sheet, rows, hasOneSign, ref ends);
                return _rules.LeavesSheet && !(isFirst && isLast) && (outcome != ShiftOutcome.Kept || ends != old) ? ShiftOutcome.Unclear : outcome;
            }

            if (isFirst == isLast)
            {
                return isFirst ? Of(isRange, sheet, ref ends) : ShiftOutcome.Kept;
            }

            // When one end goes to another sheet alone, Excel writes something that is wrong.
            var cell = isFirst ? ends.First : ends.Last;
            var before = cell;
            var one = OfCell(sheet, ref cell);
            if (one == ShiftOutcome.Carried && _rules.LeavesSheet)
            {
                return ShiftOutcome.Unclear;
            }

            ends = cell == before ? ends : isFirst ? ends with { First = cell } : ends with { Last = cell };
            return one;
        }

        /// <summary>Whole rows or columns take along each part that has a dollar sign on their axis.</summary>
        private ShiftOutcome OfNameAlong(in Token token, bool isRange, SheetId sheet, bool rows, bool hasOneSign, ref Ends ends)
        {
            var (isFirstFixed, isLastFixed) = rows ? (token.First.FixedRow, token.Last.FixedRow) : (token.First.FixedColumn, token.Last.FixedColumn);
            if (!hasOneSign)
            {
                return isFirstFixed ? Of(isRange, sheet, ref ends) : ShiftOutcome.Kept;
            }

            var (from, to) = (ends.First, ends.Last);
            var isDeleted = (isFirstFixed && OfCell(sheet, ref from) == ShiftOutcome.Deleted) || (isLastFixed && OfCell(sheet, ref to) == ShiftOutcome.Deleted);
            ends = new Ends(from, to);
            return isDeleted ? ShiftOutcome.Deleted : ShiftOutcome.Kept;
        }

        private ShiftOutcome OfCell(SheetId sheet, ref CellRef cell)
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

            WriteEnd(token.TargetStart, firstEnd, token.First, isWholeColumns ? NoPart : now.First.Row, isWholeRows ? NoPart : now.First.Col);
            WriteEnd(second, end, token.Last, isWholeColumns ? NoPart : now.Last.Row, isWholeRows ? NoPart : now.Last.Col);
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
