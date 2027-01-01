using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>
/// Makes the rules of a sheet follow cells that move: colour rules and what may be entered. A rule goes with its cells, and where the others then read another cell than
/// these it comes apart, as in Excel. What a rule says of the cells that others are moved to stays when nothing else of it changes, and goes otherwise, or when whole rows or
/// columns move on their sheet: Excel does so too (probed, testdata/sheets-copies). The rules that cells take to another sheet are copies.
/// </summary>
internal sealed class MoveRules(FormulaFollower follower, MovePlaces places, SheetId sheet) : IRuleFollower
{
    private readonly bool _isTouched = sheet == places.FromSheet || sheet == places.ToSheet;
    private readonly bool _cutsTarget = !places.LeavesSheet && (places.AreRows || places.AreColumns);

    /// <inheritdoc/>
    public bool TryFollow(IReadOnlyList<CellRange> ranges, IReadOnlyList<string> formulas, out List<RuleGroup> groups)
    {
        groups = [];
        if (!formulas.Any(formula => follower.MayRefer(sheet, formula)))
        {
            // On one of the sheets of the move that is a rule without formulas.
            var (stayed, moved) = _isTouched ? Move(ranges) : ([.. ranges], []);
            if (stayed.Count + moved.Count > 0)
            {
                groups.Add(new RuleGroup(moved.Count == 0 && stayed.SequenceEqual(ranges) ? ranges : Together(stayed, moved), formulas));
            }

            return true;
        }

        var first = Rectangles.Corner(ranges);
        var last = new CellRef(ranges.Max(range => range.Last.Row), ranges.Max(range => range.Last.Col));
        var references = new List<Token>();
        if (!formulas.All(formula => FormulaFollower.TryReferences(formula, references))
            || !TryCuts(true, first.Row, last.Row, references, out var rows) || !TryCuts(false, first.Col, last.Col, references, out var columns))
        {
            return false;
        }

        var (found, covered) = (new List<Group>(), new List<CellRange>());
        var count = 0;
        var (isSame, saysSame) = (true, true);
        foreach (var cut in ranges.SelectMany(range => RuleFollower.Cut(range, rows, columns)))
        {
            // No edge of the moved cells or of their place goes through a piece.
            var isCarried = sheet == places.FromSheet && places.Source.Contains(cut.First);
            if (!isCarried && sheet == places.ToSheet && places.Target.Contains(cut.First))
            {
                covered.Add(cut);
                continue;
            }

            if (isCarried && places.LeavesSheet)
            {
                isSame = false;
                continue;
            }

            // Excel begins again at the other end of the sheet when a reference leaves it.
            if (++count > RuleFollower.MostPieces || !RuleFollower.IsOnSheet(references, first, cut.First))
            {
                return false;
            }

            var texts = new string[formulas.Count];
            for (var i = 0; i < texts.Length; i++)
            {
                var text = RuleFollower.Shifted(formulas[i], first, cut.First);
                if (!(isCarried ? follower.TryFollowMoved(text, out texts[i]) : follower.TryFollow(sheet, text, out texts[i], isArray: true)))
                {
                    return false;
                }

                // Excel keeps a rule that reads another sheet in a part of the file that Sheets does not write.
                if (!ReferenceEquals(text, texts[i]) && places.LeavesSheet && texts[i].Contains('!'))
                {
                    return false;
                }

                isSame &= !isCarried && ReferenceEquals(text, texts[i]);
                saysSame &= isCarried ? texts[i] == RuleFollower.Shifted(formulas[i], first, places.Moved(cut.First)) : ReferenceEquals(text, texts[i]);
            }

            var (at, now) = isCarried ? (places.Moved(cut.First), places.Moved(cut)) : (cut.First, cut);
            var group = GroupOf(at, texts);
            (isCarried ? group.Moved : group.Stayed).Add(now);
            if (found.Count > RuleFollower.MostGroups)
            {
                return false;
            }
        }

        var isCut = _cutsTarget || !saysSame;
        isSame &= covered.Count == 0 || !isCut;
        foreach (var cut in isCut ? [] : covered)
        {
            GroupOf(cut.First, [.. formulas.Select(formula => RuleFollower.Shifted(formula, first, cut.First))]).Stayed.Add(cut);
        }

        if (isSame)
        {
            groups.Add(new RuleGroup(ranges, formulas));
            return true;
        }

        foreach (var (rule, stayed, moved) in found)
        {
            var together = Together(stayed, moved);
            var corner = Rectangles.Corner(together);
            var texts = rule.Texts.Select(text => RuleFollower.Shifted(text, rule.At, corner)).ToList();
            if (!rule.Has(corner, texts))
            {
                return false;
            }

            groups.Add(new RuleGroup(together, texts));
        }

        return true;

        Group GroupOf(CellRef at, string[] texts)
        {
            var group = found.Find(each => each.Rule.Has(at, texts));
            if (group is null)
            {
                group = new Group(new RuleFollower.Group(at, texts), [], []);
                found.Add(group);
            }

            return group;
        }
    }

    private (List<CellRange> Stayed, List<CellRange> Moved) Move(IReadOnlyList<CellRange> ranges)
    {
        var (stayed, moved) = (new List<CellRange>(), new List<CellRange>());
        foreach (var range in ranges)
        {
            if (places.Move(sheet, range, stayed, _cutsTarget) is { } now)
            {
                moved.Add(now);
            }
        }

        return (stayed, moved);
    }

    /// <summary>The ranges of one rule. Some of its cells may have come to others that have it.</summary>
    private static List<CellRange> Together(List<CellRange> stayed, List<CellRange> moved) =>
        Rectangles.Joined([.. moved.Aggregate((IEnumerable<CellRange>)stayed, (left, range) => left.SelectMany(part => Rectangles.Without(part, range))), .. moved]);

    /// <summary>
    /// The rows or columns at which the cells of a rule can begin to read their formulas in another way: at the edges of the moved cells and of their new place, where a
    /// relative reference comes to one, or to an edge of the sheet. An end of a range that is in one of these can stay at its edge, which is another distance for each cell
    /// of the rule. False when there are too many.
    /// </summary>
    private bool TryCuts(bool rows, int first, int last, List<Token> references, out List<int> cuts)
    {
        cuts = [];
        var limit = (rows ? CellRef.MaxRows : CellRef.MaxColumns) - 1;
        (int First, int Last)[] areas = [Along(places.Source, rows), Along(places.Target, rows)];

        // Nothing changes along rows that all move by as much as the columns do, that is not at all.
        var isWhole = areas[0] == (0, limit);
        List<int> edges = isWhole ? [] : [.. areas.SelectMany(area => (int[])[area.First, area.Last + 1])];
        var found = new SortedSet<int>(_isTouched ? edges : []);
        foreach (var token in references)
        {
            var isRange = token.First != token.Last;
            foreach (var (line, isFixed) in ((int Line, bool IsFixed)[])[rows ? (token.First.Row, token.First.FixedRow) : (token.First.Col, token.First.FixedColumn),
                rows ? (token.Last.Row, token.Last.FixedRow) : (token.Last.Col, token.Last.FixedColumn)])
            {
                if (line < 0 || isFixed)
                {
                    continue;
                }

                // Written from the other end of the sheet: the cell in front of the first one.
                var away = line - first;
                if (away > limit / 2)
                {
                    return false;
                }

                found.UnionWith(edges.Concat([0, 1, limit, limit + 1]).Select(edge => edge - away));
                foreach (var area in isRange && !isWhole ? areas : [])
                {
                    var (start, end) = (Math.Max(area.First - away, first), Math.Min(area.Last + 1 - away, last));
                    if (end - start > RuleFollower.MostPieces)
                    {
                        return false;
                    }

                    for (var i = start; i <= end; i++)
                    {
                        found.Add(i);
                    }
                }
            }
        }

        cuts = [.. found.Where(line => line > first && line <= last)];
        return true;
    }

    private static (int First, int Last) Along(CellRange range, bool rows) => rows ? (range.First.Row, range.Last.Row) : (range.First.Col, range.Last.Col);

    private sealed record Group(RuleFollower.Group Rule, List<CellRange> Stayed, List<CellRange> Moved);
}
