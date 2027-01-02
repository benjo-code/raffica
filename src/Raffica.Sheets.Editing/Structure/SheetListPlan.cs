using System.Xml.Linq;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>
/// What follows in the whole workbook when a sheet gets another name, is deleted or goes to another place: formulas, names, rules, validations and tables. Or what stands in
/// the way of a new one.
/// <see cref="Make"/> finds it out and changes nothing; <see cref="Apply"/> does it and cannot be refused any more. The list of sheets itself is the caller's.
/// </summary>
/// <param name="workbook">The workbook before the change.</param>
/// <param name="sheet">The sheet, null for a new one.</param>
/// <param name="follower">What becomes of a formula.</param>
internal sealed class SheetListPlan(Workbook workbook, Worksheet? sheet, SheetFollower follower)
{
    private const string BuiltIn = "_xlnm.";

    private static readonly XNamespace s_x14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private static readonly XNamespace s_xm = "http://schemas.microsoft.com/office/excel/2006/main";

    private readonly List<(Worksheet Sheet, FormulaPlan Formulas, List<Action> Lists)> _sheets = [];
    private List<DefinedName>? _names;

    /// <summary>The sheets that are changed. The deleted one is not among them: it stays as it is, for its undo.</summary>
    public IReadOnlyList<SheetId> Sheets => [.. _sheets.Where(plan => plan.Formulas.HasChanges || plan.Lists.Count > 0).Select(plan => plan.Sheet.Id)];

    /// <summary>The ranges that the calculator has to know of, the same before and after the change.</summary>
    public IReadOnlyList<(SheetId Sheet, CellRange Range)> Told => [.. _sheets.SelectMany(plan => plan.Formulas.Told.Select(range => (plan.Sheet.Id, range)))];

    /// <summary>Finds out what is to be done, or why it cannot be done. Every sheet of cells has to be read.</summary>
    public Reason Make()
    {
        if (!NameFollower.TryFollow(workbook, follower, [], areLost: false, out _names, out var changedNames) && Refused(MoveObstacle.Name) is { IsRefused: true } name)
        {
            return name;
        }

        foreach (var other in workbook.Sheets.Where(other => other.Kind == SheetKind.Cells && !(follower.IsDelete && other == sheet)))
        {
            if (Make(other, changedNames) is { IsRefused: true } refusal)
            {
                return refusal;
            }
        }

        return follower.IsDelete ? KeepReadNames() : EditRefusal.None;
    }

    public void Apply()
    {
        if (_names is not null)
        {
            workbook.Names.Replace(_names);
        }

        foreach (var (_, formulas, lists) in _sheets)
        {
            lists.ForEach(change => change());
            formulas.AfterMove();
        }
    }

    // Where no formula changes, what cannot be read is no matter, but what stands behind it is looked at all the same.
    private Reason Refused(MoveObstacle obstacle) => follower.Why.IsRefused ? follower.Why : follower.OnlyAsks ? EditRefusal.None : Reason.OfSheet(obstacle);

    private Reason Make(Worksheet other, IReadOnlyCollection<string> changedNames)
    {
        var (formulas, lists) = (new FormulaPlan(workbook, other, follower, null, changedNames), new List<Action>());
        if (formulas.Make() is { IsRefused: true } refusal && Refused(refusal.Obstacle) is { IsRefused: true } formula)
        {
            return formula;
        }

        if (!TryTables(other, out var tables) && Refused(MoveObstacle.Table) is { IsRefused: true } table)
        {
            return table;
        }

        if (!RuleLists.TryFollow(other, new Rules(follower, other.Id), out var formats, out var validations, follower.OnlyAsks) && Refused(MoveObstacle.Rule) is { IsRefused: true } rule)
        {
            return rule;
        }

        if (!TryNewerRules(other, out var elements) && Refused(MoveObstacle.NewerRules) is { IsRefused: true } newer)
        {
            return newer;
        }

        if (!follower.OnlyAsks && other.Unknown.Elements.Any(ConsolidatesSheet))
        {
            return Reason.OfSheet(MoveObstacle.Other);
        }

        if (!follower.OnlyAsks)
        {
            SheetLists.Note(other.Tables, tables, lists);
            SheetLists.Note(other.ConditionalFormats, formats, lists);
            SheetLists.Note(other.Validations, validations, lists);
            SheetLists.Note(other.Unknown.Elements, elements, lists);
            _sheets.Add((other, formulas, lists));
        }

        return EditRefusal.None;
    }

    private bool TryTables(Worksheet other, out List<SheetTable> now)
    {
        now = [];
        foreach (var table in other.Tables)
        {
            if (!TableFollower.MayHaveFormulas(table))
            {
                now.Add(table);
                continue;
            }

            if (!KeptXml.TryParse(table.Xml, out var root))
            {
                if (follower.OnlyAsks)
                {
                    continue;
                }

                return false;
            }

            var isOther = false;
            if (!TableFollower.TryFormulas(root, (string text, bool isArray, out string changed) =>
                {
                    var isFollowed = follower.TryFollow(other.Id, text, out changed, isArray);
                    isOther |= isFollowed && !ReferenceEquals(text, changed);
                    return isFollowed;
                }))
            {
                return false;
            }

            now.Add(isOther ? table with { Xml = KeptXml.TextOf(root) } : table);
        }

        return true;
    }

    /// <summary>
    /// The rules and validations that Excel keeps in the extension list of a sheet because they name another sheet or are of a newer kind. False also when something else there
    /// has a formula, such as a sparkline: nobody knows what becomes of it.
    /// </summary>
    private bool TryNewerRules(Worksheet other, out List<UnknownElement> now)
    {
        now = [];
        foreach (var element in other.Unknown.Elements)
        {
            if (element.LocalName != "extLst")
            {
                now.Add(element);
                continue;
            }

            if (!KeptXml.TryParse(element.Xml, out var root))
            {
                if (follower.OnlyAsks)
                {
                    continue;
                }

                return false;
            }

            var isOther = false;
            foreach (var formula in root.Descendants().Where(IsFormula))
            {
                // One that stays as it is can stand in the way only by what is in it.
                var isOfRule = formula.Name == s_xm + "f" && formula.Ancestors().Any(around => around.Name == s_x14 + "conditionalFormatting" || around.Name == s_x14 + "dataValidation");
                if (!isOfRule && !follower.OnlyAsks)
                {
                    return false;
                }

                var text = EscapedText.Unescape(formula.Value);
                if (!follower.TryFollow(other.Id, text, out var changed))
                {
                    return false;
                }

                if (!ReferenceEquals(text, changed))
                {
                    (formula.Value, isOther) = (EscapedText.Escape(changed), true);
                }
            }

            now.Add(isOther ? element with { Xml = KeptXml.TextOf(root) } : element);
        }

        return true;
    }

    // "formula1" and "formula2" are elements around the formula in a validation.
    private static bool IsFormula(XElement element) =>
        !element.HasElements && element.Value.Length > 0 && (element.Name.LocalName == "f" || element.Name.LocalName.StartsWith("formula", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the cells of a sheet say that they were consolidated from the one that changes, or from one with its new name. What cannot be read may say so.</summary>
    private bool ConsolidatesSheet(UnknownElement element)
    {
        if (element.LocalName != "dataConsolidate")
        {
            return false;
        }

        return !KeptXml.TryParse(element.Xml, out var root) || root.Descendants().Select(each => each.Attribute("sheet")).OfType<XAttribute>().Any(each => follower.IsName(EscapedText.Unescape(each.Value)));
    }

    /// <summary>
    /// A name that is limited to the deleted sheet and read elsewhere becomes one of the workbook, as in Excel, with those it reads itself. That is refused when the word
    /// alone means something else to one that reads it.
    /// </summary>
    private Reason KeepReadNames()
    {
        var own = workbook.Names.Where(name => name.Sheet == sheet!.Id).ToList();
        var kept = new Dictionary<DefinedName, DefinedName>(ReferenceEqualityComparer.Instance);
        var (open, seen) = (new Queue<(string Word, SheetId? Reader, bool HadSheet)>(), new HashSet<(string, SheetId?, bool)>());
        foreach (var (word, reader) in follower.Read)
        {
            Read(word, reader, hadSheet: true);
        }

        while (open.TryDequeue(out var read))
        {
            var name = own.Find(each => ReferenceRewrite.IsSameWord(each.Name, read.Word));
            if (IsLimitedFor(read.Word, read.Reader) || ((name is not null || read.HadSheet) && IsTable(read.Word)))
            {
                return EditRefusal.NameTaken;
            }

            if (name is null)
            {
                // Excel and others show "_xlnm.Print_Area" as "Print_Area".
                if (own.Exists(each => ReferenceRewrite.IsSameWord(each.Name, BuiltIn + read.Word)))
                {
                    return Reason.OfSheet(MoveObstacle.Name);
                }

                continue;
            }

            if (kept.ContainsKey(name))
            {
                continue;
            }

            if (workbook.Names.Any(each => each.Sheet is null && ReferenceRewrite.IsSameWord(each.Name, name.Name)))
            {
                return EditRefusal.NameTaken;
            }

            // A name like that of the area to print belongs to a sheet, and a reference without a sheet would mean the cells of whoever reads the name.
            if (name.Name.StartsWith(BuiltIn, StringComparison.OrdinalIgnoreCase) || ReferenceRewrite.HasReferenceWithoutSheet(name.Formula) != false
                || !follower.TryFollow(name.Formula, null, out var formula))
            {
                return Refused(MoveObstacle.Name);
            }

            kept.Add(name, name with { Sheet = null, Formula = formula });
            foreach (var (on, word) in ReferenceRewrite.WordsOf(name.Formula))
            {
                if (on is null || ReferenceRewrite.IsSameWord(on, sheet!.Name))
                {
                    Read(word, null, on is not null);
                }
            }
        }

        if (kept.Count > 0)
        {
            _names = [.. (_names ?? [.. workbook.Names]).Select(name => kept.GetValueOrDefault(name, name))];
        }

        return EditRefusal.None;

        void Read(string word, SheetId? reader, bool hadSheet)
        {
            if (seen.Add((word, reader, hadSheet)))
            {
                open.Enqueue((word, reader, hadSheet));
            }
        }
    }

    // A name of the workbook is read from every sheet.
    private bool IsLimitedFor(string word, SheetId? reader) =>
        workbook.Names.Any(name => name.Sheet is { } on && on != sheet!.Id && (reader is null || on == reader) && ReferenceRewrite.IsSameWord(name.Name, word));

    private bool IsTable(string word) => workbook.Sheets.Any(other => other != sheet && other.Tables.Any(table => ReferenceRewrite.IsSameWord(table.Name, word)));

    private sealed class Rules(SheetFollower follower, SheetId sheet) : IRuleFollower
    {
        public bool TryFollow(IReadOnlyList<CellRange> ranges, IReadOnlyList<string> formulas, out List<RuleGroup> groups)
        {
            var now = new List<string>(formulas.Count);
            groups = [new RuleGroup(ranges, now)];
            foreach (var formula in formulas)
            {
                if (!follower.TryFollow(sheet, formula, out var changed))
                {
                    return false;
                }

                now.Add(changed);
            }

            return true;
        }
    }
}
