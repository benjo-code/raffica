using System.Globalization;
using System.Xml.Linq;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>
/// Inserts or deletes cells with all that follows from it, in the whole workbook. <see cref="Make"/> finds out what everything is afterwards and changes nothing;
/// <see cref="Apply"/> does it and cannot be refused any more.
/// </summary>
internal sealed class ShiftPlan
{
    // A formula is searched for each name that stands for something else now. With more of them every formula counts as one that reads such a name.
    private const int MostNames = 32;

    // Excel's name for the range of the filter of a sheet.
    private const string FilterName = "_xlnm._FilterDatabase";

    // Which cells get a colour from these depends on all cells of the rule together, so two rules would not be the same.
    private static readonly HashSet<string> s_ofAllCells =
        new(StringComparer.Ordinal) { "colorScale", "dataBar", "iconSet", "top10", "aboveAverage", "duplicateValues", "uniqueValues" };

    private readonly Workbook _workbook;
    private readonly Shift _shift;
    private readonly ShiftPlaces _places;
    private readonly Worksheet _home;
    private readonly FormulaFollower _follower;
    private readonly List<SheetPlan> _sheets = [];
    private List<DefinedName>? _names;

    public ShiftPlan(Workbook workbook, Shift shift)
    {
        (_workbook, _shift, _places) = (workbook, shift, new ShiftPlaces(shift));
        _home = workbook.Sheets[shift.Sheet];
        _follower = new FormulaFollower(workbook, shift);
    }

    /// <summary>The sheets that are changed.</summary>
    public IReadOnlyList<int> Sheets => [.. _sheets.Select(plan => plan.Sheet.Index)];

    /// <summary>
    /// The ranges that the calculator has to know of besides the cells that can have moved. They are the same before and after the shift, so they serve its undo too.
    /// </summary>
    public IReadOnlyList<(int Sheet, CellRange Range)> Told => [.. _sheets.SelectMany(plan => plan.Formulas.Told.Select(range => (plan.Sheet.Index, range)))];

    /// <summary>Finds out what is to be done, or why it cannot be done.</summary>
    public EditRefusal Make()
    {
        var sheets = _workbook.Sheets.Where(sheet => sheet.Kind == SheetKind.Cells).ToList();
        if (!_home.IsLoaded || sheets.Exists(sheet => !sheet.IsLoaded))
        {
            return EditRefusal.SheetNotLoaded;
        }

        if (sheets.Exists(sheet => sheet.HasLostFormulas))
        {
            return EditRefusal.LostFormulas;
        }

        if (_places.IsInsert && _home.HasContentsIn(_places.PushedOff))
        {
            return EditRefusal.WouldPushCellsOff;
        }

        var tables = sheets.ConvertAll(sheet => new TableFollower(sheet, _follower, _shift));
        var refusal = PlaceMerges(out var merges);
        refusal = refusal != EditRefusal.None ? refusal : tables.Select(table => table.Check()).FirstOrDefault(each => each != EditRefusal.None);
        if (refusal != EditRefusal.None)
        {
            return refusal;
        }

        if (_home.HasFixedParts)
        {
            return EditRefusal.CannotMove;
        }

        var elements = new ElementFollower(_follower, _home.Index, _shift);
        if (!TryFollowElements(elements, out var unknown) || !elements.TryView(_home.View, out var view) || !TryPlaceLinks(out var links)
            || !TryFollowNames(elements.HasLostFilter, out var changedNames))
        {
            return EditRefusal.CannotMove;
        }

        for (var i = 0; i < sheets.Count; i++)
        {
            var sheet = sheets[i];
            var isHome = sheet == _home;
            var formulas = new FormulaPlan(_workbook, sheet, _follower, isHome ? _places : null, changedNames);
            refusal = formulas.Make();
            if (refusal != EditRefusal.None)
            {
                return refusal;
            }

            if (!tables[i].TryFollow(out var newTables) || !TryFollowRules(sheet, out var formats, out var validations)
                || (!isHome && !StayElements(new ElementFollower(_follower, sheet.Index, _shift), sheet)))
            {
                return EditRefusal.CannotMove;
            }

            var lists = new List<Action>();
            Note(sheet.ConditionalFormats, formats, lists);
            Note(sheet.Validations, validations, lists);
            Note(sheet.Tables, newTables, lists);
            if (isHome)
            {
                Note(sheet.Merges, merges, lists);
                Note(sheet.Hyperlinks, links, lists);
                Note(sheet.Unknown.Elements, unknown, lists);
                lists.Add(() => sheet.View = view);
            }

            if (isHome || formulas.HasChanges || lists.Count > 0)
            {
                _sheets.Add(new SheetPlan(sheet, formulas, tables[i], lists));
            }
        }

        return EditRefusal.None;
    }

    /// <summary>At most how many cells and blocks of cells the sheet gets.</summary>
    public (long Cells, long Blocks) Room()
    {
        var (looks, lookBlocks) = _home.LooksToKeep(_places);
        var (filled, blocks) = _places.IsInsert ? RoomToFill() : (0, 0);
        return (looks + filled, lookBlocks + blocks);
    }

    private (long Cells, long Blocks) RoomToFill()
    {
        var cells = _home.CellsToFill(_places);
        if (_places.AlongRows)
        {
            // A block that moves can lie across two.
            return (cells, (cells / _places.Count * ((_places.Count >> CellBlock.Shift) + 2L)) + _home.Cells.BlocksIn(_places.Region));
        }

        var (first, last) = _places.Area;
        return (cells, _places.First == 0 ? 0 : (long)_places.Count * _home.Cells.BlocksIn(new CellRange(first with { Col = _places.First - 1 }, last with { Col = _places.First - 1 })));
    }

    /// <summary>Makes the shift. The names are captured by the caller, as the sheets are.</summary>
    public void Apply()
    {
        foreach (var plan in _sheets.Where(plan => plan.Sheet == _home))
        {
            plan.Formulas.BeforeMove();
            _home.MoveCells(_places);
            if (_places is { IsWhole: true, AlongRows: false })
            {
                MoveColumns();
            }

            if (_places.IsInsert)
            {
                _home.FillInserted(_places);
            }
        }

        foreach (var plan in _sheets)
        {
            plan.Lists.ForEach(change => change());
            plan.Formulas.AfterMove();
            foreach (var (at, text) in plan.Tables.Headers)
            {
                plan.Sheet.PutValues(at, new[,] { { CellValue.Str(text) } }, _ => false);
            }

            plan.Tables.Formulas.ForEach(formula => plan.Sheet.PutFormula(formula.At, formula.Text));
        }

        if (_names is not null)
        {
            _workbook.Names.Replace(_names);
        }
    }

    private static void Note<T>(TrackedList<T> list, List<T> now, List<Action> changes)
    {
        var isSame = list.Count == now.Count;
        for (var i = 0; i < now.Count && isSame; i++)
        {
            isSame = typeof(T).IsValueType ? EqualityComparer<T>.Default.Equals(list[i], now[i]) : ReferenceEquals(list[i], now[i]);
        }

        if (!isSame)
        {
            changes.Add(() => list.Replace(now));
        }
    }

    private static bool StayElements(ElementFollower elements, Worksheet sheet) => sheet.Unknown.Elements.All(elements.Stays);

    /// <summary>Finds the new places of the merged ranges. Excel does not cut one, and one of a single cell is none.</summary>
    private EditRefusal PlaceMerges(out List<CellRange> merges)
    {
        merges = [];
        foreach (var merge in _home.Merges)
        {
            if (!merge.Overlaps(_places.Region))
            {
                merges.Add(merge);
                continue;
            }

            if (!IsCovered(merge))
            {
                return EditRefusal.SplitsMerge;
            }

            if (_places.IsInsert && merge.Overlaps(_places.PushedOff))
            {
                return EditRefusal.WouldPushCellsOff;
            }

            var box = Box.Of(merge);
            if (Place(ref box) == ShiftOutcome.Kept && RangeOf(box) is var now && now.First != now.Last)
            {
                merges.Add(now);
            }
        }

        return EditRefusal.None;
    }

    /// <summary>
    /// The new place of a range of cells. A reference that goes to the end of the sheet keeps doing so when cells are deleted; these are cells, which move, unless the range
    /// is whole rows or columns.
    /// </summary>
    private ShiftOutcome Place(ref Box box)
    {
        var range = RangeOf(box);
        if (_places.IsInsert || !IsCovered(range) || (_places.AlongRows ? range.Rows : range.Columns) == _places.Limit)
        {
            return new ShiftRules(_shift).OnSource(ref box, range.First != range.Last);
        }

        var pieces = new List<CellRange>();
        _places.Move(range, pieces);
        if (pieces.Count == 0)
        {
            return ShiftOutcome.Deleted;
        }

        box = Box.Of(pieces[0]);
        return ShiftOutcome.Kept;
    }

    private bool IsCovered(CellRange range) => _places.AlongRows
        ? _places.Area.First.Col <= range.First.Col && _places.Area.Last.Col >= range.Last.Col
        : _places.Area.First.Row <= range.First.Row && _places.Area.Last.Row >= range.Last.Row;

    private bool TryFollowElements(ElementFollower elements, out List<UnknownElement> now)
    {
        now = [];
        foreach (var element in _home.Unknown.Elements)
        {
            switch (elements.Follow(element, out var other))
            {
                case Followed.Kept:
                    now.Add(other);
                    break;
                case Followed.Refused:
                    return false;
                default:
                    break;
            }
        }

        return true;
    }

    /// <summary>Links go with their cells. Where they lead to stays, as in Excel.</summary>
    private bool TryPlaceLinks(out List<Hyperlink> links)
    {
        links = [];
        foreach (var link in _home.Hyperlinks)
        {
            var box = Box.Of(link.Range);
            switch (Place(ref box))
            {
                case ShiftOutcome.Deleted:
                    break;
                case ShiftOutcome.Unclear:
                    return false;
                default:
                    links.Add(RangeOf(box) is var now && now != link.Range ? link with { Range = now } : link);
                    break;
            }
        }

        return true;
    }

    /// <summary>Finds what the defined names stand for, and which of them for something else, directly or by another name.</summary>
    private bool TryFollowNames(bool hasLostFilter, out List<string> changed)
    {
        changed = [];
        var (now, isOther) = (new List<DefinedName>(), false);
        foreach (var name in _workbook.Names)
        {
            if (hasLostFilter && name.SheetIndex == _home.Index && string.Equals(name.Name, FilterName, StringComparison.OrdinalIgnoreCase))
            {
                isOther = true;
                continue;
            }

            if (!_follower.TryFollow(name, out var text))
            {
                return false;
            }

            if (ReferenceEquals(text, name.Formula))
            {
                now.Add(name);
                continue;
            }

            now.Add(name with { Formula = text });
            changed.Add(name.Name);
            isOther = true;
        }

        _names = isOther ? now : null;
        for (var i = 0; i < changed.Count && changed.Count <= MostNames; i++)
        {
            var name = changed[i];
            changed.AddRange(_workbook.Names.Where(other => other.Formula.Contains(name, StringComparison.OrdinalIgnoreCase)).Select(other => other.Name)
                .Except(changed, StringComparer.OrdinalIgnoreCase).ToList());
        }

        if (changed.Count > MostNames)
        {
            changed = [string.Empty];
        }

        return true;
    }

    private bool TryFollowRules(Worksheet sheet, out List<ConditionalFormat> formats, out List<DataValidation> validations)
    {
        var rules = new RuleFollower(_follower, sheet.Index, _shift);
        (formats, validations) = ([], []);
        foreach (var format in sheet.ConditionalFormats)
        {
            if (!TryFollow(rules, format, formats))
            {
                return false;
            }
        }

        foreach (var validation in sheet.Validations)
        {
            if (!TryFollow(rules, validation, validations))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryFollow(RuleFollower rules, ConditionalFormat format, List<ConditionalFormat> now)
    {
        // The limits of scales, bars and icons can be formulas too.
        var limits = new List<Limits>();
        var texts = format.Rules.SelectMany(rule => rule.Formulas).ToList();
        foreach (var rule in format.Rules)
        {
            if (!Limits.TryRead(rule.ChildXml, out var read))
            {
                return false;
            }

            limits.Add(read);
            texts.AddRange(read.Formulas);
        }

        if (!rules.TryFollow(format.Ranges, texts, out var groups) || (groups.Count > 1 && format.Rules.Any(rule => s_ofAllCells.Contains(rule.Type))))
        {
            return false;
        }

        foreach (var group in groups)
        {
            var isOther = !group.Formulas.SequenceEqual(texts, StringComparer.Ordinal);
            if (!isOther && group.Ranges.SequenceEqual(format.Ranges))
            {
                now.Add(format);
                continue;
            }

            var changed = format with { Ranges = group.Ranges };
            if (isOther)
            {
                var (next, nextLimit, newRules) = (0, format.Rules.Sum(rule => rule.Formulas.Count), new List<ConditionalRule>());
                for (var i = 0; i < format.Rules.Count; i++)
                {
                    var rule = format.Rules[i];
                    newRules.Add(rule with
                    {
                        Formulas = [.. group.Formulas.Skip(next).Take(rule.Formulas.Count)],
                        ChildXml = limits[i].With(rule.ChildXml, group.Formulas.Skip(nextLimit)),
                    });
                    (next, nextLimit) = (next + rule.Formulas.Count, nextLimit + limits[i].Formulas.Count);
                }

                changed = changed with { Rules = newRules };
            }

            now.Add(changed);
        }

        return true;
    }

    private static bool TryFollow(RuleFollower rules, DataValidation validation, List<DataValidation> now)
    {
        string[] texts = [.. new[] { validation.Formula1, validation.Formula2 }.OfType<string>()];
        if (!rules.TryFollow(validation.Ranges, texts, out var groups))
        {
            return false;
        }

        foreach (var group in groups)
        {
            if (group.Formulas.SequenceEqual(texts, StringComparer.Ordinal))
            {
                now.Add(group.Ranges.SequenceEqual(validation.Ranges) ? validation : validation with { Ranges = group.Ranges });
                continue;
            }

            now.Add(validation with
            {
                Ranges = group.Ranges,
                Formula1 = validation.Formula1 is null ? null : group.Formulas[0],
                Formula2 = validation.Formula2 is null ? null : group.Formulas[^1],
            });
        }

        return true;
    }

    /// <summary>
    /// Moves what the columns have of their own. New ones get that of the one on their left, and pieces that a shift brings together again become one.
    /// </summary>
    private void MoveColumns()
    {
        var columns = new List<ColumnInfo>();
        foreach (var column in _home.Columns.OrderBy(column => column.Min))
        {
            if (column.Max < _places.First)
            {
                columns.Add(column);
                continue;
            }

            if (column.Min < _places.First)
            {
                columns.Add(column with { Max = _places.First - 1 });
            }

            var (min, max) = (Math.Max(column.Min, _places.IsInsert ? _places.First : _places.First + _places.Count), column.Max);
            var by = _places.IsInsert ? _places.Count : -_places.Count;
            if (min <= max && min + by < CellRef.MaxColumns)
            {
                columns.Add(column with { Min = min + by, Max = Math.Min(max + by, CellRef.MaxColumns - 1) });
            }
        }

        if (_places.IsInsert && columns.Find(column => column.Min < _places.First && column.Max == _places.First - 1) is { } left)
        {
            var shown = left with
            {
                Min = _places.First,
                Max = _places.First + _places.Count - 1,
                Hidden = false,
                OtherAttributes = left.OtherAttributes.Any(IsCollapsed) ? [.. left.OtherAttributes.Where(attribute => !IsCollapsed(attribute))] : left.OtherAttributes,
            };
            columns.Insert(columns.IndexOf(left) + 1, shown);
        }

        if (!_places.IsInsert && columns.Count > 0 && columns[^1] is var end && end.Max == CellRef.MaxColumns - 1 - _places.Count && _home.Columns.Any(column => column.Max == CellRef.MaxColumns - 1))
        {
            // New columns come from behind the end of the sheet, and Excel gives them what the last one has.
            columns[^1] = end with { Max = CellRef.MaxColumns - 1 };
        }

        for (var i = columns.Count - 1; i > 0; i--)
        {
            // Only at the edges of the shift: what a file has beside each other stays so.
            var (a, b) = (columns[i - 1], columns[i]);
            if (b.Min == a.Max + 1 && (b.Min == _places.First || (_places.IsInsert && b.Min == _places.First + _places.Count)) && a.OtherAttributes.SequenceEqual(b.OtherAttributes)
                && a with { Min = 0, Max = 0, OtherAttributes = [] } is var x && x == b with { Min = 0, Max = 0, OtherAttributes = x.OtherAttributes })
            {
                columns[i - 1] = a with { Max = b.Max };
                columns.RemoveAt(i);
            }
        }

        if (!columns.SequenceEqual(_home.Columns))
        {
            _home.Columns.Replace(columns);
        }
    }

    private static bool IsCollapsed(RawAttr attribute) => attribute.LocalName == "collapsed";

    private static CellRange RangeOf(Box box) => new(new CellRef(box.Rows.First, box.Columns.First), new CellRef(box.Rows.Last, box.Columns.Last));

    private sealed record SheetPlan(Worksheet Sheet, FormulaPlan Formulas, TableFollower Tables, List<Action> Lists);

    /// <summary>The formulas among the limits of a colour scale, data bar or icon set.</summary>
    private sealed class Limits
    {
        private static readonly Limits s_none = new([], []);

        private readonly List<XNode> _nodes;
        private readonly List<XAttribute> _values;

        private Limits(List<XNode> nodes, List<XAttribute> values) => (_nodes, _values, Formulas) = (nodes, values, values.ConvertAll(value => value.Value));

        public List<string> Formulas { get; }

        public static bool TryRead(string? xml, out Limits limits)
        {
            limits = s_none;
            if (xml?.Contains("cfvo", StringComparison.Ordinal) != true)
            {
                return true;
            }

            if (!KeptXml.TryParseAll(xml, out var nodes))
            {
                return false;
            }

            limits = new Limits(nodes, [.. nodes.OfType<XElement>().SelectMany(node => node.DescendantsAndSelf(KeptXml.Main + "cfvo")).Select(node => node.Attribute("val")).OfType<XAttribute>()
                .Where(value => value.Value.Length > 0 && !double.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))]);
            return true;
        }

        /// <summary>The XML with other formulas, the first of <paramref name="formulas"/>.</summary>
        public string? With(string? xml, IEnumerable<string> formulas)
        {
            if (_values.Count == 0)
            {
                return xml;
            }

            foreach (var (value, formula) in _values.Zip(formulas))
            {
                value.Value = formula;
            }

            return KeptXml.TextOf(_nodes);
        }
    }
}
