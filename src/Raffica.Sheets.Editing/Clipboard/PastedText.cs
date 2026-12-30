using System.Globalization;
using Raffica.Sheets.Editing.Entry;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Clipboard;

/// <summary>Reads the fields of a pasted text as entries of their cells, and adds the styles these need.</summary>
internal sealed class PastedText(Workbook workbook, Worksheet sheet, CultureInfo culture)
{
    // Each takes several times as much as a value.
    private const int MostFormulas = 2_000_000;

    private readonly Dictionary<int, (NumberFormat Format, bool IsQuoted)> _formats = [];
    private readonly Dictionary<(int Style, string? Code), int?> _styles = [];
    private readonly int[] _columnStyles = sheet.ColumnStyles();

    /// <summary>Whether a field looked like something else than a text and is one, because it would have been shown otherwise or cannot be read.</summary>
    public bool HasKeptText { get; private set; }

    /// <summary>Reads the fields. False when they are more formulas, or need more styles, than there may be.</summary>
    public bool TryRead(List<(CellRef At, string Text)> fields, out List<(CellRef At, CellValue Value, string? Formula, int? Style)> entries)
    {
        entries = new(fields.Count);
        var formulas = 0;
        foreach (var (at, text) in fields)
        {
            var style = StyleOf(at);
            var (format, isQuoted) = FormatOf(style);

            // Typed, an apostrophe says that the rest is a text; in a text that comes from elsewhere it belongs to it.
            var entry = text[0] == '\'' ? new TypedEntry(CellValue.Str(text), null, null, false) : EntryParser.Parse(text, culture, format, workbook.Date1904);
            if (entry.Problem != FormulaProblem.None || (entry.Formula is not null && !TypedReferences.CanBeWritten(entry.Formula, workbook)))
            {
                entry = new TypedEntry(CellValue.Str(text), null, null, true);
            }

            HasKeptText |= entry.KeptAsText;
            formulas += entry.Formula is null ? 0 : 1;
            if (!TryStyle(style, isQuoted, entry, out var other))
            {
                return false;
            }

            entries.Add((at, entry.Value, entry.Formula, other));
        }

        return formulas <= MostFormulas;
    }

    /// <summary>
    /// Reads one text that was typed for all of these cells, each with the format it has. A formula is that of the cell <paramref name="from"/> and follows from there.
    /// </summary>
    public EditRefusal ReadTyped(IEnumerable<CellRef> cells, CellRef from, string typed, out List<(CellRef At, CellValue Value, string? Formula, int? Style)> entries)
    {
        entries = [];
        var read = new Dictionary<int, (TypedEntry Entry, int? Style)>();
        foreach (var at in cells)
        {
            var style = StyleOf(at);
            if (!read.TryGetValue(style, out var known))
            {
                var (format, isQuoted) = FormatOf(style);
                var entry = EntryParser.Parse(typed, culture, format, workbook.Date1904);
                if (entry.Problem != FormulaProblem.None || (entry.Formula is not null && !TypedReferences.CanBeWritten(entry.Formula, workbook)))
                {
                    return entry.Problem == FormulaProblem.TooLong ? EditRefusal.TooLarge : EditRefusal.BadFormula;
                }

                if (entry.Value.TextLength > SheetLimits.MaxText || !TryStyle(style, isQuoted, entry, out var other))
                {
                    return EditRefusal.TooLarge;
                }

                HasKeptText |= entry.KeptAsText;
                read[style] = known = (entry, other);
            }

            var formula = known.Entry.Formula is { } text ? FormulaShift.Shift(text, at.Row - from.Row, at.Col - from.Col) : null;
            entries.Add((at, known.Entry.Value, formula, known.Style));
        }

        return EditRefusal.None;
    }

    /// <summary>The style that an entry needs instead of the one its cell has, null for none. False when there is no room for one more.</summary>
    private bool TryStyle(int style, bool isQuoted, TypedEntry entry, out int? other)
    {
        // Without room a number has the mark of a quoted text, which says nothing there.
        other = entry.NumberFormatCode is not null || (isQuoted && entry.Formula is null && entry.Value.Kind is not (CellKind.Text or CellKind.Empty))
            ? With(style, entry.NumberFormatCode)
            : null;
        return other is not null || entry.NumberFormatCode is null;
    }

    private int StyleOf(CellRef at) => sheet.Cells.Contains(at.Row, at.Col) ? sheet.Cells.Style(at.Row, at.Col)
        : sheet.RowInfos.TryGetValue(at.Row, out var row) && row.Style is { } style ? style
        : _columnStyles[at.Col];

    private (NumberFormat Format, bool IsQuoted) FormatOf(int style)
    {
        if (!_formats.TryGetValue(style, out var format))
        {
            _formats[style] = format = (EntryStyles.FormatOf(workbook.Styles, style, culture), EntryStyles.IsQuoted(workbook.Styles, style));
        }

        return format;
    }

    private int? With(int style, string? code)
    {
        if (!_styles.TryGetValue((style, code), out var other))
        {
            var styles = workbook.Styles;
            other = EntryStyles.Find(styles, style, code) ?? (Math.Max(styles.CellFormats.Count, 1) < SheetLimits.MaxCellFormats ? EntryStyles.Add(styles, style, code) : null);
            _styles[(style, code)] = other;
        }

        return other;
    }
}
