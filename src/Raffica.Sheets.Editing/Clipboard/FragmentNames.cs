using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Clipboard;

/// <summary>
/// What the names in the formulas of a fragment stood for when the cells were copied. A formula holds only the names, and a sheet can get another one since then, or its
/// name can go to another sheet.
/// </summary>
internal sealed class FragmentNames
{
    /// <summary>The most sheets and the most other names of one.</summary>
    public const int Most = 16_384;

    private const int MaxName = 255;

    // The id is that of no sheet for a name that no sheet had. Names are looked for as the engine does it.
    private readonly Dictionary<string, SheetId> _sheets = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Finds the names of formulas. Null for more than <see cref="Most"/>.</summary>
    public static FragmentNames? Of(IEnumerable<string> formulas, Workbook workbook)
    {
        var (found, here) = (new FragmentNames(), new Scope(workbook));
        foreach (var formula in formulas)
        {
            foreach (var sheet in SheetsOf(formula))
            {
                found._sheets.TryAdd(sheet, here.SheetOf(sheet));
            }

            found._names.UnionWith(here.NamesOf(formula));
            if (found._sheets.Count > Most || found._names.Count > Most)
            {
                return null;
            }
        }

        return found;
    }

    /// <summary>Asks for formulas one by one whether their names still stand for the same sheets, and whether those of cells and tables are still there.</summary>
    /// <param name="workbook">The workbook the cells were copied from, as it is now.</param>
    public Func<string, bool> StandForTheSameIn(Workbook workbook)
    {
        var here = new Scope(workbook);
        var gone = _names.Where(name => !here.Has(name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return formula => SheetsOf(formula).All(sheet => _sheets.TryGetValue(sheet, out var id) && id == here.SheetOf(sheet))
            && (gone.Count == 0 || !ReferenceRewrite.WordsOf(formula).Any(word => gone.Contains(word.Word)));
    }

    public void Write(FragmentWriter writer)
    {
        writer.Number(_sheets.Count);
        foreach (var (name, id) in _sheets)
        {
            writer.Text(name);
            writer.Number(id.Value);
        }

        writer.Number(_names.Count);
        foreach (var name in _names)
        {
            writer.Text(name);
        }
    }

    public static FragmentNames Read(ref FragmentReader reader)
    {
        var read = new FragmentNames();
        for (var i = reader.Count(Most, 2); i > 0 && !reader.IsBad; i--)
        {
            reader.Expect(read._sheets.TryAdd(reader.Word(MaxName), new SheetId(reader.Number(int.MaxValue))));
        }

        for (var i = reader.Count(Most, 1); i > 0 && !reader.IsBad; i--)
        {
            reader.Expect(read._names.Add(reader.Word(MaxName)));
        }

        return read;
    }

    private static IEnumerable<string> SheetsOf(string formula) => formula.Contains('!', StringComparison.Ordinal) ? ReferenceRewrite.SheetsIn(formula) : [];

    /// <summary>The names of a workbook at one moment.</summary>
    private sealed class Scope
    {
        private readonly Dictionary<string, SheetId> _sheets = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _names;

        public Scope(Workbook workbook)
        {
            _names = FragmentRules.NamesOf(workbook);
            foreach (var sheet in workbook.Sheets)
            {
                _sheets.TryAdd(sheet.Name, sheet.Id);
                _names.UnionWith(sheet.Tables.Select(table => table.Name));
            }
        }

        public SheetId SheetOf(string name) => _sheets.GetValueOrDefault(name);

        public bool Has(string name) => _names.Contains(name);

        public IEnumerable<string> NamesOf(string formula) => _names.Count == 0 ? [] : ReferenceRewrite.WordsOf(formula).Select(word => word.Word).Where(Has);
    }
}
