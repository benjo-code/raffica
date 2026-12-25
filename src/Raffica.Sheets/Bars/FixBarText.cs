using Raffica.Sheets.Commands;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Bars;

/// <summary>What a change of the type of a column did to its values.</summary>
internal sealed record ColumnChange(int Column, int Converted, int LeftAsText);

/// <summary>The words of the fix bar. They hold counts and never anything of the file.</summary>
internal static class FixBarText
{
    /// <summary>All that is said about the file: <see cref="DetectedOf"/> and <see cref="WarningsOf"/>.</summary>
    /// <param name="isBroken">Whether the rest of the file cannot be read.</param>
    public static string Of(CsvDetails csv, bool isBroken = false) => Join(DetectedOf(csv, isBroken), WarningsOf(csv));

    /// <summary>How the file is written and what its columns are.</summary>
    /// <param name="isBroken">Whether the rest of the file cannot be read.</param>
    public static string DetectedOf(CsvDetails csv, bool isBroken = false)
    {
        ArgumentNullException.ThrowIfNull(csv);
        if (csv is { IsComplete: true, Columns.Count: 0 })
        {
            return SheetsStrings.CsvEmptyFile;
        }

        return Join(
            string.Join(", ", FormatOf(csv)) + ".",
            isBroken ? SheetsStrings.CsvNotReadToEnd : csv.IsComplete ? ColumnsOf(csv.Columns) : SheetsStrings.CsvReading);
    }

    /// <summary>What of the file is not shown as it is; empty when all of it is.</summary>
    public static string WarningsOf(CsvDetails csv)
    {
        ArgumentNullException.ThrowIfNull(csv);
        var parts = new List<string>();
        if (csv.RowsNotLoaded > 0)
        {
            var limit = SheetsStrings.Count(csv.Options.MaxRows);
            parts.Add(csv.RowsNotLoaded == 1
                ? SheetsStrings.Fill(SheetsStrings.CsvOneRowNotLoaded, limit)
                : SheetsStrings.Fill(SheetsStrings.CsvRowsNotLoaded, SheetsStrings.Count(csv.RowsNotLoaded), limit));
        }

        if (csv.HasInvalidBytes)
        {
            parts.Add(SheetsStrings.CsvInvalidBytes);
        }

        if (csv.FellBackToWindows1252)
        {
            parts.Add(SheetsStrings.CsvReadAsWindows1252);
        }

        return Join([.. parts]);
    }

    /// <summary>How many values a change of a type converted, and how many are text because they do not fit.</summary>
    public static string Of(ColumnChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var counts = change.Converted switch
        {
            0 => SheetsStrings.CsvNoValueConverted,
            1 => SheetsStrings.CsvOneValueConverted,
            _ => SheetsStrings.Fill(SheetsStrings.CsvValuesConverted, SheetsStrings.Count(change.Converted)),
        };
        if (change.LeftAsText > 0)
        {
            counts += ", " + (change.LeftAsText == 1 ? SheetsStrings.CsvOneLeftAsText : SheetsStrings.Fill(SheetsStrings.CsvLeftAsText, SheetsStrings.Count(change.LeftAsText)));
        }

        return SheetsStrings.Fill(SheetsStrings.CsvColumnChanged, CsvChoices.LettersOf(change.Column), counts);
    }

    /// <summary>Sentences one after the other, without the empty ones.</summary>
    public static string Join(params string[] sentences) => string.Join(' ', sentences.Where(s => s.Length > 0));

    private static IEnumerable<string> FormatOf(CsvDetails csv)
    {
        yield return csv.Format.Kind == CsvEncodingKind.Windows1252 ? "Windows-1252" : "UTF-8";
        if (csv.Columns.Count > 1)
        {
            yield return csv.Format.Separator switch
            {
                ';' => SheetsStrings.CsvSeparatedBySemicolons,
                ',' => SheetsStrings.CsvSeparatedByCommas,
                '\t' => SheetsStrings.CsvSeparatedByTabs,
                _ => SheetsStrings.CsvSeparatedByBars,
            };
        }
        else if (csv.IsComplete)
        {
            // A later line can still have a second one.
            yield return SheetsStrings.CsvOneColumn;
        }

        yield return csv.Format.DecimalMark == ',' ? SheetsStrings.CsvDecimalComma : SheetsStrings.CsvDecimalPoint;
    }

    private static string ColumnsOf(IReadOnlyList<CsvColumn> columns)
    {
        var texts = columns.Count(c => c.Type == ColumnType.Text);
        var typed = columns.Count(c => c.Type is not (ColumnType.Text or ColumnType.Empty));
        if (texts + typed == 0)
        {
            return SheetsStrings.CsvHeaderOnly;
        }

        if (columns.Count == 1)
        {
            return typed == 1 ? SheetsStrings.CsvTheColumnHasAType : SheetsStrings.CsvTheColumnIsText;
        }

        var all = SheetsStrings.Count(columns.Count);
        var counts = typed switch
        {
            0 => SheetsStrings.CsvNoColumnHasAType,
            1 => SheetsStrings.Fill(SheetsStrings.CsvOneColumnHasAType, all),
            _ => SheetsStrings.Fill(SheetsStrings.CsvColumnsHaveAType, SheetsStrings.Count(typed), all),
        };
        return texts switch
        {
            0 => counts + ".",
            1 => $"{counts}, {SheetsStrings.CsvOneIsText}.",
            _ => $"{counts}, {SheetsStrings.Fill(SheetsStrings.CsvAreText, SheetsStrings.Count(texts))}.",
        };
    }
}
