using System.Globalization;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>What the names in formulas mean at one time: the defined names, the sheets and the tables. A sheet has its name with "!" behind it.</summary>
internal sealed class WorkbookNames
{
    /// <summary>What a formula asks for whose value depends on which sheets there are and in which order. No name and no function is written like this.</summary>
    public const string SheetList = ":";

    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (SheetId Sheet, CellRange Range)> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<SheetId> _loaded = [];

    public WorkbookNames(Workbook workbook)
    {
        foreach (var name in workbook.Names)
        {
            // The same name can be there for the workbook and for sheets. A length keeps two of them apart from one.
            var meaning = string.Create(CultureInfo.InvariantCulture, $"{name.Sheet?.Value};{name.Formula.Length};{name.Formula}");
            _names[name.Name] = _names.TryGetValue(name.Name, out var others) ? others + meaning : meaning;
        }

        foreach (var sheet in workbook.Sheets)
        {
            _names[OfSheet(sheet.Name)] = sheet.Id.Value.ToString(CultureInfo.InvariantCulture);
            foreach (var table in sheet.Tables)
            {
                _tables[table.Name] = (sheet.Id, table.Range);
            }

            if (sheet.IsLoaded)
            {
                _loaded.Add(sheet.Id);
            }
        }

        _names[SheetList] = string.Concat(workbook.Sheets.Select(sheet => string.Create(CultureInfo.InvariantCulture, $"{sheet.Id.Value};{sheet.Name.Length};{sheet.Name}")));
    }

    public static string OfSheet(string name) => name + "!";

    /// <summary>
    /// Adds the names that mean something else than <paramref name="before"/>. False when nothing was changed: the tables of a sheet that was loaded since then are
    /// new here, and were in the file all the time.
    /// </summary>
    public bool AddChanges(WorkbookNames before, HashSet<string> changed)
    {
        var isChanged = false;
        foreach (var name in _names.Keys.Concat(before._names.Keys))
        {
            if (_names.GetValueOrDefault(name) != before._names.GetValueOrDefault(name))
            {
                changed.Add(name);
                isChanged = true;
            }
        }

        foreach (var name in _tables.Keys.Concat(before._tables.Keys))
        {
            var isNow = _tables.TryGetValue(name, out var now);
            if (!before._tables.TryGetValue(name, out var then) || !isNow || now != then)
            {
                changed.Add(name);
                isChanged |= !isNow || before._loaded.Contains(now.Sheet);
            }
        }

        return isChanged;
    }
}
