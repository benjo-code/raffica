using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>The ranges and formulas of a rule after a shift. The formulas are those of the first cell of all ranges together.</summary>
internal sealed record RuleGroup(IReadOnlyList<CellRange> Ranges, IReadOnlyList<string> Formulas);

/// <summary>
/// Makes rules follow a shift: colour rules and what may be entered. Each cell keeps its rule wherever it goes, and inserted cells get that of the ones above or on
/// their left. The formulas of a rule are those of its first cell and every other cell reads them from its own place, so where a shift changes that distance for some
/// cells and not for others the rule comes apart, as in Excel (probed, testdata/sheets-structure).
/// </summary>
internal sealed class RuleFollower(FormulaFollower follower, int sheet, Shift shift)
{
    // A rule that comes apart into more pieces than this is refused. Excel would make thousands of rules of it.
    private const int MostPieces = 4_096;
    private const int MostGroups = 256;

    private readonly ShiftPlaces _places = new(shift);
    private readonly bool _movesHere = sheet == shift.Sheet;

    /// <summary>The ranges after the shift, for something without formulas.</summary>
    /// <param name="ranges">The ranges.</param>
    /// <param name="takesInserted">Whether inserted cells belong to what the cells above them or on their left belong to.</param>
    public List<CellRange> Follow(IReadOnlyList<CellRange> ranges, bool takesInserted)
    {
        if (!_movesHere)
        {
            return [.. ranges];
        }

        var pieces = new List<(int Origin, CellRange Range)>();
        var moved = new List<CellRange>();
        for (var i = 0; i < ranges.Count; i++)
        {
            moved.Clear();
            _places.Move(ranges[i], moved);
            pieces.AddRange(moved.Select(piece => (i, piece)));
            if (takesInserted && Inserted(ranges[i]) is { } inserted)
            {
                pieces.Add((i, inserted));
            }

            if (AtTheEdge(ranges[i], ranges[i]) is { } edge)
            {
                pieces.Add((i, edge));
            }
        }

        return Joined(pieces);
    }

    /// <summary>
    /// Finds what becomes of a rule: nothing when all its cells are gone, one group nearly always, more when it comes apart. False when a formula cannot be followed.
    /// </summary>
    public bool TryFollow(IReadOnlyList<CellRange> ranges, IReadOnlyList<string> formulas, out List<RuleGroup> groups)
    {
        groups = [];
        if (formulas.Count == 0)
        {
            if (Follow(ranges, takesInserted: true) is { Count: > 0 } followed)
            {
                groups.Add(new RuleGroup(followed, formulas));
            }

            return true;
        }

        if (!formulas.Any(formula => follower.MayRefer(sheet, formula)))
        {
            // A table that goes can be named all the same.
            groups.Add(new RuleGroup(ranges, formulas));
            return formulas.All(formula => follower.TryFollow(sheet, formula, out _));
        }

        var first = Corner(ranges);
        var last = new CellRef(ranges.Max(range => range.Last.Row), ranges.Max(range => range.Last.Col));
        var references = new List<Token>();
        if (!formulas.All(formula => FormulaFollower.TryReferences(formula, references))
            || !TryCuts(true, first.Row, last.Row, references, out var rows) || !TryCuts(false, first.Col, last.Col, references, out var columns))
        {
            return false;
        }

        var found = new List<Group>();
        var pieces = new List<CellRange>();
        var count = 0;
        for (var i = 0; i < ranges.Count; i++)
        {
            Group? before = null;
            var beforeCell = default(CellRef);
            foreach (var cut in Cut(ranges[i], rows, columns))
            {
                if (++count > MostPieces)
                {
                    return false;
                }

                pieces.Clear();
                if (_movesHere)
                {
                    _places.Move(cut, pieces);
                }
                else
                {
                    pieces.Add(cut);
                }

                var edge = AtTheEdge(ranges[i], cut);
                if (pieces.Count == 0)
                {
                    // The cells that come to the end of whole columns or rows go with the ones in front of them.
                    if (edge is { } end && before is not null && (_places.AlongRows ? beforeCell.Col == cut.First.Col : beforeCell.Row == cut.First.Row))
                    {
                        before.Pieces.Add((i, end));
                    }

                    continue;
                }

                var at = pieces[0].First;

                // Behind the end of the sheet Excel begins again at its other end. Such a cell keeps the distance that the ones beside it have.
                if (!IsOnSheet(references, first, cut.First))
                {
                    if (before is null)
                    {
                        return false;
                    }

                    pieces.ForEach(piece => before.Pieces.Add((i, piece)));
                    continue;
                }

                var texts = new string[formulas.Count];
                for (var f = 0; f < formulas.Count; f++)
                {
                    if (!follower.TryFollow(sheet, Shifted(formulas[f], first, cut.First), out texts[f]))
                    {
                        return false;
                    }
                }

                var group = found.Find(each => each.Has(at, texts));
                if (group is null)
                {
                    group = new Group(at, texts);
                    found.Add(group);
                    if (found.Count > MostGroups)
                    {
                        return false;
                    }
                }

                pieces.ForEach(piece => group.Pieces.Add((i, piece)));
                if (_movesHere && Inserted(cut) is { } inserted)
                {
                    group.Pieces.Add((i, inserted));
                }

                if (edge is { } others)
                {
                    group.Pieces.Add((i, others));
                }

                (before, beforeCell) = (group, cut.First);
            }
        }

        foreach (var group in found)
        {
            var joined = Joined(group.Pieces);
            var corner = Corner(joined);
            var texts = group.Texts.Select(text => Shifted(text, group.At, corner)).ToList();

            // The first cell of several ranges can be none of them, and too near to the edge of the sheet for the formula.
            if (!group.Has(corner, texts))
            {
                return false;
            }

            groups.Add(new RuleGroup(joined, texts));
        }

        return true;
    }

    private static CellRef Corner(IReadOnlyList<CellRange> ranges) => new(ranges.Min(range => range.First.Row), ranges.Min(range => range.First.Col));

    private static string Shifted(string formula, CellRef from, CellRef to) => FormulaShift.Shift(formula, to.Row - from.Row, to.Col - from.Col);

    /// <summary>The inserted cells that go to a range, null without any: the range has the row above them or the column on their left.</summary>
    private CellRange? Inserted(CellRange range)
    {
        var line = _places.First - 1;
        var (area, isInsert) = (_places.Area, _places.IsInsert);
        if (!isInsert || line < 0)
        {
            return null;
        }

        if (_places.AlongRows)
        {
            var (from, to) = (Math.Max(range.First.Col, area.First.Col), Math.Min(range.Last.Col, area.Last.Col));
            return range.First.Row <= line && range.Last.Row >= line && from <= to ? new CellRange(area.First with { Col = from }, area.Last with { Col = to }) : null;
        }

        var (top, bottom) = (Math.Max(range.First.Row, area.First.Row), Math.Min(range.Last.Row, area.Last.Row));
        return range.First.Col <= line && range.Last.Col >= line && top <= bottom ? new CellRange(area.First with { Row = top }, area.Last with { Row = bottom }) : null;
    }

    /// <summary>
    /// Whole columns stay whole, and whole rows too: the cells that a part of such a range gets at the end of the sheet when others are deleted, or in front of its first
    /// cell when some are inserted there.
    /// </summary>
    private CellRange? AtTheEdge(CellRange range, CellRange part)
    {
        if (!_movesHere || (_places.AlongRows ? range.Rows : range.Columns) < _places.Limit
            || (_places.IsInsert ? _places.First > 0 || _places.Along(part.First) > 0 : _places.Along(part.Last) < _places.Limit - 1))
        {
            return null;
        }

        var area = _places.Area;
        var (from, to) = _places.IsInsert ? (0, _places.Count - 1) : (_places.Limit - _places.Count, _places.Limit - 1);
        var edge = _places.AlongRows
            ? new CellRange(new CellRef(from, Math.Max(area.First.Col, part.First.Col)), new CellRef(to, Math.Min(area.Last.Col, part.Last.Col)))
            : new CellRange(new CellRef(Math.Max(area.First.Row, part.First.Row), from), new CellRef(Math.Min(area.Last.Row, part.Last.Row), to));
        return edge.First.Row <= edge.Last.Row && edge.First.Col <= edge.Last.Col ? edge : null;
    }

    /// <summary>
    /// The rows or columns at which the cells of a rule can begin to read their formulas in another way: where the shift goes on beside the cell itself, or where a
    /// relative reference comes to such a line, or to an edge of the sheet. False when there are too many.
    /// </summary>
    private bool TryCuts(bool rows, int first, int last, List<Token> references, out List<int> cuts)
    {
        var (limit, area) = ((rows ? CellRef.MaxRows : CellRef.MaxColumns) - 1, _places.Area);
        var (from, to) = rows ? (area.First.Row, area.Last.Row) : (area.First.Col, area.Last.Col);
        List<int> lines = [0, 1, limit, limit + 1, from, to + 1];
        if (_places.IsInsert && rows == _places.AlongRows)
        {
            lines.Add(limit + 1 - _places.Count);
        }

        var found = new SortedSet<int>();
        if (_movesHere)
        {
            found.UnionWith(lines);
        }

        foreach (var token in references)
        {
            foreach (var (line, isFixed) in ((int Line, bool IsFixed)[])[rows ? (token.First.Row, token.First.FixedRow) : (token.First.Col, token.First.FixedColumn),
                rows ? (token.Last.Row, token.Last.FixedRow) : (token.Last.Col, token.Last.FixedColumn)])
            {
                if (line < 0 || isFixed)
                {
                    continue;
                }

                // Written from the other end of the sheet: the cell in front of the first one. Its place after the shift cannot be said so.
                var away = line - first;
                if (away > limit / 2)
                {
                    cuts = [];
                    return false;
                }

                found.UnionWith(lines.Select(each => each - away));
                if (_places.IsInsert || token.First == token.Last)
                {
                    continue;
                }

                // An end of a range in deleted cells goes to their edge, which is another distance for each cell of the rule.
                var (start, end) = (Math.Max(from - away, first), Math.Min(to + 1 - away, last));
                if (end - start > MostPieces)
                {
                    cuts = [];
                    return false;
                }

                for (var i = start; i <= end; i++)
                {
                    found.Add(i);
                }
            }
        }

        cuts = [.. found.Where(line => line > first && line <= last)];
        return true;
    }

    private static IEnumerable<CellRange> Cut(CellRange range, List<int> rows, List<int> columns)
    {
        foreach (var (left, right) in Parts(range.First.Col, range.Last.Col, columns))
        {
            foreach (var (top, bottom) in Parts(range.First.Row, range.Last.Row, rows))
            {
                yield return new CellRange(new CellRef(top, left), new CellRef(bottom, right));
            }
        }
    }

    private static IEnumerable<(int First, int Last)> Parts(int first, int last, List<int> cuts)
    {
        foreach (var cut in cuts)
        {
            if (cut > first && cut <= last)
            {
                yield return (first, cut - 1);
                first = cut;
            }
        }

        yield return (first, last);
    }

    private static bool IsOnSheet(List<Token> references, CellRef first, CellRef at) => references.TrueForAll(token => IsOnSheet(token.First, first, at) && IsOnSheet(token.Last, first, at));

    private static bool IsOnSheet(RefPart part, CellRef first, CellRef at) =>
        (part.Row < 0 || part.FixedRow || part.Row + at.Row - first.Row is >= 0 and < CellRef.MaxRows)
        && (part.Col < 0 || part.FixedColumn || part.Col + at.Col - first.Col is >= 0 and < CellRef.MaxColumns);

    /// <summary>
    /// The pieces, those that make a rectangle together as one. With whole rows or columns only pieces of the same range are joined, so that ranges that a file has beside
    /// each other stay as they are; other cells cut ranges into pieces that a later shift can bring together again.
    /// </summary>
    private List<CellRange> Joined(List<(int Origin, CellRange Range)> pieces)
    {
        var joined = pieces.Select(piece => (Origin: _places.IsWhole || !_movesHere ? piece.Origin : 0, piece.Range)).ToList();
        for (var before = joined.Count + 1; joined.Count < before && joined.Count > 1;)
        {
            before = joined.Count;
            joined = JoinedAlong(joined, rows: true);
            joined = JoinedAlong(joined, rows: false);
        }

        return [.. joined.Select(piece => piece.Range)];
    }

    private static List<(int Origin, CellRange Range)> JoinedAlong(List<(int Origin, CellRange Range)> pieces, bool rows)
    {
        // In the order of the ranges they come from; those of one that are beside each other follow each other.
        var ordered = rows
            ? pieces.OrderBy(p => p.Origin).ThenBy(p => p.Range.First.Col).ThenBy(p => p.Range.Last.Col).ThenBy(p => p.Range.First.Row)
            : pieces.OrderBy(p => p.Origin).ThenBy(p => p.Range.First.Row).ThenBy(p => p.Range.Last.Row).ThenBy(p => p.Range.First.Col);
        var joined = new List<(int Origin, CellRange Range)>();
        foreach (var piece in ordered)
        {
            if (joined.Count > 0 && joined[^1] is var last && last.Origin == piece.Origin && IsBehind(last.Range, piece.Range, rows))
            {
                joined[^1] = last with { Range = last.Range with { Last = piece.Range.Last } };
            }
            else
            {
                joined.Add(piece);
            }
        }

        return joined;
    }

    private static bool IsBehind(CellRange a, CellRange b, bool rows) => rows
        ? a.First.Col == b.First.Col && a.Last.Col == b.Last.Col && b.First.Row == a.Last.Row + 1
        : a.First.Row == b.First.Row && a.Last.Row == b.Last.Row && b.First.Col == a.Last.Col + 1;

    /// <summary>Cells that read the same formulas, seen from their places.</summary>
    private sealed class Group(CellRef at, string[] texts)
    {
        public CellRef At { get; } = at;

        public string[] Texts { get; } = texts;

        public List<(int Origin, CellRange Range)> Pieces { get; } = [];

        public bool Has(CellRef at, IReadOnlyList<string> texts)
        {
            for (var i = 0; i < Texts.Length; i++)
            {
                if (!string.Equals(Shifted(Texts[i], At, at), texts[i], StringComparison.Ordinal) || !string.Equals(Shifted(texts[i], at, At), Texts[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
