using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>What the defined names of a workbook stand for after a shift or a change of the sheets.</summary>
internal static class NameFollower
{
    // Excel's name for the range of the filter of a sheet.
    private const string FilterName = "_xlnm._FilterDatabase";

    // A formula is searched for each name that stands for something else now. With more of them every formula counts as one that reads such a name.
    private const int MostNames = 32;

    /// <summary>
    /// Finds what the names stand for, and which of them for something else, directly or by another name. False when one cannot be followed.
    /// </summary>
    /// <param name="workbook">The workbook.</param>
    /// <param name="follower">What becomes of a formula.</param>
    /// <param name="filterSheets">The sheets whose name for the range of the filter does not follow by itself.</param>
    /// <param name="areLost">Whether these names go with their filters. Otherwise they stay as the filters do.</param>
    /// <param name="now">The names afterwards, null when all stay.</param>
    /// <param name="changed">The names that stand for something else; one empty name when they are too many to look for.</param>
    public static bool TryFollow(Workbook workbook, IFormulaFollower follower, IReadOnlyList<SheetId> filterSheets, bool areLost, out List<DefinedName>? now, out List<string> changed)
    {
        (now, changed) = (null, []);
        var (names, isOther) = (new List<DefinedName>(), false);
        foreach (var name in workbook.Names)
        {
            if (name.Sheet is { } sheet && filterSheets.Contains(sheet) && string.Equals(name.Name, FilterName, StringComparison.OrdinalIgnoreCase))
            {
                isOther |= areLost;
                if (!areLost)
                {
                    names.Add(name);
                }

                continue;
            }

            if (!follower.TryFollow(name, out var text))
            {
                return false;
            }

            if (ReferenceEquals(text, name.Formula))
            {
                names.Add(name);
                continue;
            }

            names.Add(name with { Formula = text });
            changed.Add(name.Name);
            isOther = true;
        }

        now = isOther ? names : null;
        for (var i = 0; i < changed.Count && changed.Count <= MostNames; i++)
        {
            var name = changed[i];
            changed.AddRange(workbook.Names.Where(other => other.Formula.Contains(name, StringComparison.OrdinalIgnoreCase)).Select(other => other.Name)
                .Except(changed, StringComparer.OrdinalIgnoreCase).ToList());
        }

        if (changed.Count > MostNames)
        {
            changed = [string.Empty];
        }

        return true;
    }
}
