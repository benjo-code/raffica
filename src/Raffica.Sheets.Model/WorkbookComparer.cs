using System.Globalization;

namespace Raffica.Sheets.Model;

/// <summary>
/// Finds what differs between two workbooks, for example before and after a save.
/// A difference is a place and a kind ("sheet 1 B3: value"), sheets, names and list items counted from 1; it never holds a text, a formula or a name of the workbook.
/// </summary>
public static class WorkbookComparer
{
    private static readonly CellBlock s_emptyBlock = new(0);

    /// <summary>
    /// The first <paramref name="limit"/> differences, none for equal workbooks.
    /// Ids of texts and formulas and the order of attributes do not count. Nothing can be said of cells that were not read, so a sheet of cells that is not loaded in either workbook
    /// is a difference. A sheet without cells is never loaded; of it name, kind and visibility are compared.
    /// </summary>
    public static IReadOnlyList<string> Differences(Workbook expected, Workbook actual, int limit = 20)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        var report = new Report(limit);
        CompareWorkbook(expected, actual, report);
        CompareStyles(expected.Styles, actual.Styles, report);

        var texts = new EqualPairs(expected.Strings.Count, (e, a) => SameText(expected.Strings, e, actual.Strings, a));
        for (var i = 0; i < Math.Min(expected.Sheets.Count, actual.Sheets.Count) && !report.IsFull; i++)
        {
            CompareSheet(expected, actual, i, texts, report);
        }

        return report.Lines;
    }

    /// <summary>Whether anything outside the sheets and the styles differs.</summary>
    internal static bool WorkbookDiffers(Workbook expected, Workbook actual)
    {
        var report = new Report(1);
        CompareWorkbook(expected, actual, report);
        return report.IsFull;
    }

    internal static bool StylesDiffer(StyleTable expected, StyleTable actual)
    {
        var report = new Report(1);
        CompareStyles(expected, actual, report);
        return report.IsFull;
    }

    /// <summary>
    /// Whether a sheet differs from one that is read meanwhile and used for nothing else: <paramref name="readTo"/> is asked for the rows below an index, again and again
    /// until the sheet is loaded. Cells and formulas that were compared are let go, so of a sheet of any size only a few rows are there twice. An error that a file has
    /// no name for (<see cref="CellStore.HasErrorsWithoutName"/>) is #VALUE! there.
    /// </summary>
    internal static bool SheetDiffers(Workbook expected, Workbook actual, int index, Action<int> readTo)
    {
        var report = new Report(1);
        var expectedCells = expected.Sheets[index].Cells;
        var sheet = actual.Sheets[index];
        var texts = new EqualPairs(expected.Strings.Count, (e, a) => SameText(expected.Strings, e, actual.Strings, a));
        var cells = new CellComparison(expected, actual, index, texts, string.Empty, report) { IsFromFile = true };
        for (var top = 0; !report.IsFull && (!sheet.IsLoaded || top < Math.Max(expectedCells.RowCount, sheet.Cells.RowCount)); top += CellBlock.Rows)
        {
            readTo(top + CellBlock.Rows);
            cells.CompareRows(top);
            sheet.Cells.DropRows(top);
            sheet.Formulas.DropPlain();
        }

        // A row that comes behind its place fills cells again that were compared already.
        report.AddIf(sheet.Cells.UsedRange() is not null, string.Empty, "cells");
        CompareHead(expected.Sheets[index], sheet, string.Empty, report);
        CompareTail(expected.Sheets[index], sheet, string.Empty, report);
        return report.IsFull;
    }

    private static void CompareWorkbook(Workbook expected, Workbook actual, Report report)
    {
        const string Where = "workbook";
        report.AddIf(expected.Sheets.Count != actual.Sheets.Count, Where, "sheet count");

        // The list of sheets is part of the workbook, whether they are loaded or not.
        for (var i = 0; i < Math.Min(expected.Sheets.Count, actual.Sheets.Count) && !report.IsFull; i++)
        {
            var sheet = "sheet " + Number(i + 1);
            report.AddIf(!string.Equals(expected.Sheets[i].Name, actual.Sheets[i].Name, StringComparison.Ordinal), sheet, "sheet name");
            report.AddIf(expected.Sheets[i].Kind != actual.Sheets[i].Kind, sheet, "kind");
            report.AddIf(expected.Sheets[i].Visibility != actual.Sheets[i].Visibility, sheet, "visibility");
        }

        report.AddIf(PlaceOf(expected, expected.ActiveSheet) != PlaceOf(actual, actual.ActiveSheet), Where, "active sheet");
        report.AddIf(!OtherPlaces(expected).SequenceEqual(OtherPlaces(actual)), Where, "windows");
        report.AddIf(expected.Date1904 != actual.Date1904, Where, "date1904");
        report.AddIf(expected.CompatibilityVersion != actual.CompatibilityVersion, Where, "compatibility version");
        report.AddIf(expected.IsTruncated != actual.IsTruncated, Where, "truncated");
        report.AddIf(!Same(expected.Calc, actual.Calc), Where, "calc settings");
        report.AddIf(!Same(expected.Theme, actual.Theme), Where, "theme");
        CompareLists(expected.Names, actual.Names, (e, a) => Same(expected, e, actual, a), Where, "name", report);
        CompareUnknown(expected.Unknown, actual.Unknown, Where, report);

        // The first window has the active sheet of the workbook.
        static IEnumerable<(int Active, int First)> OtherPlaces(Workbook workbook) => workbook.WindowPlaces().Select((places, i) => i == 0 ? places with { Active = 0 } : places);
    }

    private static void CompareStyles(StyleTable expected, StyleTable actual, Report report)
    {
        const string Where = "styles";
        CompareLists(expected.CellFormats, actual.CellFormats, Equals, Where, "cell format", report);
        CompareLists(expected.Fonts, actual.Fonts, Equals, Where, "font", report);
        CompareLists(expected.Fills, actual.Fills, Equals, Where, "fill", report);
        CompareLists(expected.Borders, actual.Borders, Equals, Where, "border", report);
        CompareLists(expected.Differentials, actual.Differentials, Equals, Where, "differential", report);
        CompareEntries(expected.NumberFormats, actual.NumberFormats, Equals, id => Where + " number format " + Number(id), "code", report);
        CompareEntries(expected.NumberFormatAttributes, actual.NumberFormatAttributes, Same, id => Where + " number format " + Number(id), "attributes", report);
        CompareUnknown(expected.Unknown, actual.Unknown, Where, report);
    }

    private static void CompareSheet(Workbook expectedBook, Workbook actualBook, int index, EqualPairs texts, Report report)
    {
        var expected = expectedBook.Sheets[index];
        var actual = actualBook.Sheets[index];
        var where = "sheet " + Number(index + 1);
        report.AddIf(expected.IsLoaded != actual.IsLoaded, where, "loaded");
        report.AddIf(!expected.IsLoaded && !actual.IsLoaded && expected.Kind == SheetKind.Cells && actual.Kind == SheetKind.Cells, where, "not loaded");
        if (!expected.IsLoaded || !actual.IsLoaded)
        {
            return;
        }

        CompareHead(expected, actual, where, report);
        var cells = new CellComparison(expectedBook, actualBook, index, texts, where, report);
        for (var top = 0; top < Math.Max(expected.Cells.RowCount, actual.Cells.RowCount) && !report.IsFull; top += CellBlock.Rows)
        {
            cells.CompareRows(top);
        }

        CompareTail(expected, actual, where, report);
    }

    private static void CompareHead(Worksheet expected, Worksheet actual, string where, Report report)
    {
        report.AddIf(expected.View != actual.View, where, "view");
        CompareLists(expected.Columns, actual.Columns, Same, where, "column", report);
        CompareEntries(expected.RowInfos, actual.RowInfos, Same, row => where + " row " + Number(row + 1), "row", report);
    }

    private static void CompareTail(Worksheet expected, Worksheet actual, string where, Report report)
    {
        CompareEntries(expected.ExtraItems, actual.ExtraItems, Equals, cell => where + " " + cell, "extra", report);
        CompareLists(expected.Merges, actual.Merges, (e, a) => e == a, where, "merge", report);
        CompareLists(expected.ConditionalFormats, actual.ConditionalFormats, Same, where, "conditional format", report);
        CompareLists(expected.Validations, actual.Validations, Same, where, "validation", report);
        CompareLists(expected.Hyperlinks, actual.Hyperlinks, Same, where, "hyperlink", report);
        CompareLists(expected.Tables, actual.Tables, Same, where, "table", report);
        CompareUnknown(expected.Unknown, actual.Unknown, where, report);
    }

    /// <summary>What differs between the values of two cells, null for equal ones.</summary>
    private static string? ValueDifference(CellBlock expected, CellBlock actual, int index, StringPool expectedStrings, StringPool actualStrings, EqualPairs texts, bool isFromFile)
    {
        var kind = (CellKind)expected.Kinds[index];
        if (kind != (CellKind)actual.Kinds[index])
        {
            return "kind";
        }

        switch (kind)
        {
            case CellKind.Number or CellKind.Bool:
                // By their bits, so that -0 is not 0.
                return BitConverter.DoubleToInt64Bits(expected.Numbers![index]) == BitConverter.DoubleToInt64Bits(actual.Numbers![index]) ? null : "value";
            case CellKind.Error:
                var error = (CellError)expected.Codes![index];
                return (isFromFile && error.IsWithoutName() ? CellError.Value : error) == (CellError)actual.Codes![index] ? null : "value";
            case CellKind.Text:
                var (e, a) = (expected.Codes![index], actual.Codes![index]);
                if (texts.Contains(e, a))
                {
                    return null;
                }

                return expectedStrings.SpanOf(e).SequenceEqual(actualStrings.SpanOf(a)) ? "rich text" : "value";
            default:
                return null;
        }
    }

    private static bool FormulaDiffers(int expected, int actual, EqualPairs formulas) =>
        expected < 0 || actual < 0 ? expected != actual : !formulas.Contains(expected, actual);

    private static void CompareUnknown(UnknownContent expected, UnknownContent actual, string where, Report report)
    {
        CompareLists(expected.Elements, actual.Elements, Equals, where, "unknown element", report);
        report.AddIf(!Same(expected.RootAttributes, actual.RootAttributes), where, "root attributes");
    }

    private static void CompareLists<T>(IReadOnlyList<T> expected, IReadOnlyList<T> actual, Func<T, T, bool> same, string where, string what, Report report)
    {
        report.AddIf(expected.Count != actual.Count, where, what + " count");
        for (var i = 0; i < Math.Min(expected.Count, actual.Count) && !report.IsFull; i++)
        {
            if (!same(expected[i], actual[i]))
            {
                report.AddIf(true, where, what + " " + Number(i + 1));
            }
        }
    }

    private static void CompareEntries<TKey, TValue>(
        IReadOnlyDictionary<TKey, TValue> expected,
        IReadOnlyDictionary<TKey, TValue> actual,
        Func<TValue, TValue, bool> same,
        Func<TKey, string> where,
        string what,
        Report report)
    {
        var common = 0;
        foreach (var (key, value) in expected)
        {
            var found = actual.TryGetValue(key, out var other);
            common += found ? 1 : 0;
            if (!found || !same(value, other!))
            {
                report.AddIf(true, where(key), what);
                if (report.IsFull)
                {
                    return;
                }
            }
        }

        if (common == actual.Count)
        {
            return;
        }

        foreach (var key in actual.Keys)
        {
            if (!expected.ContainsKey(key))
            {
                report.AddIf(true, where(key), what);
                if (report.IsFull)
                {
                    return;
                }
            }
        }
    }

    // A record compares its lists by reference. Each method below compares the lists itself and lets the record compare the rest, so a new simple property is never forgotten.
    // Rows and formulas are the exception: a sheet can have a million of them, so they are compared property by property without a copy.

    // The same sheet has another id in another workbook, so its place counts.
    private static bool Same(Workbook expected, DefinedName e, Workbook actual, DefinedName a) =>
        PlaceOf(expected, e.Sheet) == PlaceOf(actual, a.Sheet)
        && Same(e.OtherAttributes, a.OtherAttributes)
        && e with { Sheet = a.Sheet, OtherAttributes = a.OtherAttributes } == a;

    private static int PlaceOf(Workbook workbook, SheetId? sheet) => sheet is { } id && workbook.TrySheet(id, out var found) ? found.Index : -1;

    private static bool Same(CalcSettings e, CalcSettings a) =>
        Same(e.OtherAttributes, a.OtherAttributes) && e with { OtherAttributes = a.OtherAttributes } == a;

    private static bool Same(WorkbookTheme? e, WorkbookTheme? a) =>
        e is null || a is null
            ? e is null && a is null
            : e.Colors.SequenceEqual(a.Colors) && e with { Colors = a.Colors } == a;

    private static bool Same(RowInfo e, RowInfo a) =>
        Nullable.Equals(e.Height, a.Height)
        && e.CustomHeight == a.CustomHeight
        && e.Hidden == a.Hidden
        && e.Style == a.Style
        && e.OutlineLevel == a.OutlineLevel
        && e.Collapsed == a.Collapsed
        && string.Equals(e.ChildXml, a.ChildXml, StringComparison.Ordinal)
        && Same(e.OtherAttributes, a.OtherAttributes);

    private static bool Same(ColumnInfo e, ColumnInfo a) =>
        Same(e.OtherAttributes, a.OtherAttributes) && e with { OtherAttributes = a.OtherAttributes } == a;

    private static bool Same(ConditionalFormat e, ConditionalFormat a) =>
        e.Ranges.SequenceEqual(a.Ranges)
        && e.Rules.Count == a.Rules.Count
        && e.Rules.Zip(a.Rules).All(pair => Same(pair.First, pair.Second))
        && Same(e.OtherAttributes, a.OtherAttributes)
        && e with { Ranges = a.Ranges, Rules = a.Rules, OtherAttributes = a.OtherAttributes } == a;

    private static bool Same(ConditionalRule e, ConditionalRule a) =>
        e.Formulas.SequenceEqual(a.Formulas, StringComparer.Ordinal)
        && Same(e.OtherAttributes, a.OtherAttributes)
        && e with { Formulas = a.Formulas, OtherAttributes = a.OtherAttributes } == a;

    private static bool Same(DataValidation e, DataValidation a) =>
        e.Ranges.SequenceEqual(a.Ranges)
        && Same(e.OtherAttributes, a.OtherAttributes)
        && e with { Ranges = a.Ranges, OtherAttributes = a.OtherAttributes } == a;

    private static bool Same(Hyperlink e, Hyperlink a) =>
        Same(e.OtherAttributes, a.OtherAttributes) && e with { OtherAttributes = a.OtherAttributes } == a;

    private static bool Same(SheetTable e, SheetTable a) =>
        e.Columns.SequenceEqual(a.Columns, StringComparer.Ordinal) && e with { Columns = a.Columns } == a;

    private static bool Same(in FormulaEntry e, in FormulaEntry a) =>
        e.Anchor == a.Anchor && string.Equals(e.Text, a.Text, StringComparison.Ordinal) && Same(e.More, a.More);

    private static bool Same(FormulaMore? e, FormulaMore? a) =>
        e is null || a is null
            ? e is null && a is null
            : e.Kind == a.Kind && e.Range == a.Range && Same(e.OtherAttributes, a.OtherAttributes);

    /// <summary>The place in the shared strings does not count: a save may move a text. No string is made, as a save compares every text.</summary>
    private static bool SameText(StringPool expected, int e, StringPool actual, int a) =>
        expected.SpanOf(e).SequenceEqual(actual.SpanOf(a)) && string.Equals(expected.RichXmlOf(e), actual.RichXmlOf(a), StringComparison.Ordinal);

    /// <summary>Equal attributes in any order, as XML gives the order no meaning.</summary>
    private static bool Same(IReadOnlyList<RawAttr> e, IReadOnlyList<RawAttr> a)
    {
        if (ReferenceEquals(e, a))
        {
            return true;
        }

        if (e.Count != a.Count)
        {
            return false;
        }

        // The order is nearly always the same: a set is made only when it is not.
        for (var i = 0; i < e.Count; i++)
        {
            if (e[i] != a[i])
            {
                return new HashSet<RawAttr>(e).SetEquals(a);
            }
        }

        return true;
    }

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>Whether an entry of one table equals an entry of another. Remembers the last equal partner of each entry, so a text or formula of a million cells is compared once.</summary>
    private sealed class EqualPairs(int count, Func<int, int, bool> same)
    {
        private const int Shift = 10;

        // In pieces: after many shifts of cells nearly all ids of the formulas are out of use.
        private readonly int[]?[] _partners = new int[]?[(count + (1 << Shift) - 1) >> Shift];

        public bool Contains(int expected, int actual)
        {
            ref var partner = ref (_partners[expected >> Shift] ??= new int[1 << Shift])[expected & ((1 << Shift) - 1)];
            if (partner == actual + 1)
            {
                return true;
            }

            if (!same(expected, actual))
            {
                return false;
            }

            partner = actual + 1;
            return true;
        }
    }

    /// <summary>Compares the cells of two sheets block by block.</summary>
    private sealed class CellComparison(Workbook expectedBook, Workbook actualBook, int index, EqualPairs texts, string where, Report report)
    {
        private readonly CellStore _expected = expectedBook.Sheets[index].Cells;
        private readonly CellStore _actual = actualBook.Sheets[index].Cells;
        private readonly EqualPairs _formulas = new(
            expectedBook.Sheets[index].Formulas.Count, (e, a) => Same(expectedBook.Sheets[index].Formulas.At(e), actualBook.Sheets[index].Formulas.At(a)));

        /// <summary>Whether the actual cells were written from the expected ones, in the words a file has.</summary>
        public bool IsFromFile { get; init; }

        /// <summary>Compares the rows of the blocks that begin at <paramref name="top"/>.</summary>
        public void CompareRows(int top)
        {
            var columns = Math.Max(_expected.ColumnCount, _actual.ColumnCount);
            for (var col = 0; col < columns; col++)
            {
                var e = _expected.BlockAt(top, col);
                var a = _actual.BlockAt(top, col);
                if (e is null && a is null)
                {
                    continue;
                }

                e ??= s_emptyBlock;
                a ??= s_emptyBlock;
                for (var i = 0; i < CellBlock.Rows; i++)
                {
                    var value = ValueDifference(e, a, i, expectedBook.Strings, actualBook.Strings, texts, IsFromFile);
                    var style = e.StyleAt(i) != a.StyleAt(i);
                    var formula = FormulaDiffers(e.FormulaAt(i), a.FormulaAt(i), _formulas);
                    var blank = value is null && !style && !formula && e.IsUsed(i) != a.IsUsed(i);
                    if (value is null && !style && !formula && !blank)
                    {
                        continue;
                    }

                    var cell = where + " " + new CellRef(top + i, col);
                    report.AddIf(value is not null, cell, value ?? string.Empty);
                    report.AddIf(style, cell, "style");
                    report.AddIf(formula, cell, "formula");
                    report.AddIf(blank, cell, "blank cell");
                    if (report.IsFull)
                    {
                        return;
                    }
                }
            }
        }
    }

    private sealed class Report(int limit)
    {
        private readonly List<string> _lines = [];

        public IReadOnlyList<string> Lines => _lines;

        public bool IsFull => _lines.Count >= limit;

        public void AddIf(bool differs, string where, string what)
        {
            if (differs && !IsFull)
            {
                _lines.Add(where + ": " + what);
            }
        }
    }
}
