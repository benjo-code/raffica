using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using SheetsCorpus;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>The formulas of the workbooks of the corpus.</summary>
internal static class CorpusFormulas
{
    public static IEnumerable<(string Id, Workbook Workbook)> Load()
    {
        var root = Path.Combine(TestData.Root, "testdata", "sheets-corpus");
        foreach (var entry in CorpusManifest.Load(root).Files.Where(f => !CorpusEntry.IsCsv(f.Path)))
        {
            using var file = XlsxFile.Open(CorpusCheck.Resolve(root, entry.Path)!);
            file.ReadAll();
            yield return (entry.Id, file.Workbook);
        }
    }

    /// <summary>Every cell with a formula: its sheet, its place and the id of the formula.</summary>
    public static IEnumerable<(int Sheet, CellRef At, int Formula)> CellsOf(Workbook workbook)
    {
        foreach (var sheet in workbook.Sheets.Where(s => s.IsLoaded))
        {
            for (var id = 0; id < sheet.Formulas.Count; id++)
            {
                yield return (sheet.Index, sheet.Formulas[id].Anchor, id);
            }
        }
    }

    /// <summary>The text of every formula as its cell reads it, and of every name.</summary>
    public static IEnumerable<string> Texts()
    {
        foreach (var (_, workbook) in Load())
        {
            foreach (var (sheet, at, id) in CellsOf(workbook))
            {
                if (workbook.Sheets[sheet].Formulas[id].Kind != FormulaKind.DataTable)
                {
                    yield return workbook.Sheets[sheet].Formulas.TextAt(id, at);
                }
            }

            foreach (var name in workbook.Names)
            {
                yield return name.Formula;
            }
        }
    }
}
