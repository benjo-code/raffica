using Raffica.Sheets.Editing.Fill;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Clipboard;

/// <summary>
/// Makes a sheet of the cells of a fragment, on which a <see cref="CopyPlan"/> works as on one of the workbook: they stand where they stood, with the styles and texts of
/// the workbook. Refuses what would mean something else there.
/// </summary>
/// <param name="fragment">The cells.</param>
/// <param name="workbook">The workbook they go to.</param>
/// <param name="to">The sheet they go to.</param>
/// <param name="what">What of them is pasted.</param>
internal sealed class FragmentSource(CellFragment fragment, Workbook workbook, Worksheet to, PasteWhat what)
{
    /// <summary>The sheet of the workbook that the cells are from, null when they are from another workbook.</summary>
    private readonly Worksheet? _from = fragment.Source == workbook.Id && workbook.TrySheet(fragment.Sheet, out var sheet) ? sheet : null;

    private bool TakesAll => what is PasteWhat.All or PasteWhat.Transposed;

    private bool TakesFormulas => TakesAll || what == PasteWhat.Formulas;

    private bool TakesLooks => TakesAll || what == PasteWhat.Formats;

    /// <summary>What the cells had that the paste does not bring.</summary>
    public LeftOut LeftOut =>
        (TakesLooks && Has(FragmentFlags.ColorRules) ? LeftOut.ColorRules : LeftOut.None)
        | (TakesAll && Has(FragmentFlags.Links) ? LeftOut.Links : LeftOut.None)
        | (TakesAll && Has(FragmentFlags.ProtectedRanges) ? LeftOut.ProtectedRanges : LeftOut.None)
        | (what != PasteWhat.Formats && _from is null && fragment.Cells.Exists(cell => cell.TextId >= 0) ? LeftOut.TextFormats : LeftOut.None);

    /// <summary>Makes the sheet. It adds styles to the workbook; when it refuses, the caller takes them back.</summary>
    public Reason Make(out CopySource? source)
    {
        source = null;
        var refusal = RefusalForFlags();
        refusal = refusal.IsRefused ? refusal : RefusalForFormulas();
        refusal = refusal.IsRefused ? refusal : _from is null && MeansOtherDays() ? MoveObstacle.Other : MoveObstacle.None;
        var styles = new int[fragment.Styles.Count];
        refusal = !refusal.IsRefused && TakesLooks ? FindStyles(out styles) : refusal;
        if (refusal.IsRefused)
        {
            return refusal;
        }

        source = new CopySource(SheetWith(styles), _from is null ? new SheetNames([]) : SheetNames.LostBetween(workbook, _from, to), _ => true);
        return EditRefusal.None;
    }

    private bool Has(FragmentFlags flags) => (fragment.Flags & flags) != 0;

    // In the order of CopyPlan, which asks a sheet of the workbook the same.
    private Reason RefusalForFlags() =>
        what != PasteWhat.Formats && Has(FragmentFlags.LostFormulas) ? EditRefusal.LostFormulas
        : Has(FragmentFlags.HiddenByFilter) ? EditRefusal.HiddenByFilter
        : TakesAll && Has(FragmentFlags.Table) ? MoveObstacle.Table
        : TakesLooks && Has(FragmentFlags.KeptRules) ? MoveObstacle.NewerRules

        // A sparkline or a validation, the fragment does not say which.
        : (TakesAll && Has(FragmentFlags.KeptParts)) || (what != PasteWhat.Formats && Has(FragmentFlags.OtherValues)) ? MoveObstacle.Other
        : TakesFormulas && Has(FragmentFlags.DataTable) ? MoveObstacle.Formula
        : what == PasteWhat.Values && Has(FragmentFlags.UnknownResults) ? EditRefusal.NotCalculated
        : EditRefusal.None;

    private Reason RefusalForFormulas()
    {
        if (!TakesFormulas)
        {
            return EditRefusal.None;
        }

        var names = _from is null ? FragmentRules.NamesOf(workbook) : [];
        return !AreRight(withValidations: false) || !fragment.Arrays.TrueForAll(array => array.Metadata is null || (_from is not null && IsInUse(array.Metadata))) ? MoveObstacle.Formula
            : TakesAll && !AreRight(withValidations: true) ? MoveObstacle.Rule
            : MoveObstacle.None;

        bool AreRight(bool withValidations) => _from is null ? AreFree(names, withValidations) : AreAsTheyWere(withValidations);
    }

    /// <summary>
    /// Whether formulas from another workbook mean the same in this one: they read nothing but cells beside them. Another sheet, a table or a name may be there or not, and
    /// be another one; Excel makes links to the other workbook of them.
    /// </summary>
    private bool AreFree(HashSet<string> names, bool withValidations) => !Has(FragmentFlags.CallsNames) && FragmentRules.FormulasOf(fragment, withValidations).All(formula =>
        FragmentRules.TokensOf(formula) is { } tokens && tokens.TrueForAll(token => token.Unsupported == NotSupported.None && token.Sheet is null
            && !(token.Kind == TokenKind.Function && names.Contains(token.Text))
            && (token.Kind != TokenKind.Name || token.Text.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase))));

    /// <summary>
    /// Whether formulas of this workbook still mean what they did: what they name is there and is the same, and no cell has gone to another place since then, which they
    /// would not know.
    /// </summary>
    private bool AreAsTheyWere(bool withValidations)
    {
        var standForTheSame = fragment.Names.StandForTheSameIn(workbook);
        return FragmentRules.FormulasOf(fragment, withValidations).All(formula =>
            (fragment.Places == workbook.Places || FragmentRules.TokensOf(formula)?.Exists(token => token.Kind is TokenKind.Reference or TokenKind.Name or TokenKind.Unsupported) == false)
            && (!formula.AsSpan().ContainsAny('[', '!') || Entry.TypedReferences.CanBeWritten(formula, workbook))
            && standForTheSame(formula));
    }

    // What it stands for is in a part of the file that is only kept.
    private bool IsInUse(string metadata) =>
        workbook.Sheets.Any(sheet => sheet.ExtraItems.Any(extra => extra.Value.CellMetadata == metadata && sheet.IsDynamicArray(extra.Key)));

    /// <summary>Whether a day of the cells would be another one, because the two workbooks count from different years.</summary>
    private bool MeansOtherDays()
    {
        if (what == PasteWhat.Formats || Has(FragmentFlags.Date1904) == workbook.Date1904)
        {
            return false;
        }

        var areDates = fragment.Styles.ConvertAll(style => style.IsDate);
        return fragment.Cells.Exists(cell => cell.Value.Kind == CellKind.Number && areDates[cell.Style] && (what == PasteWhat.Values || (cell.Formula is null && cell.Shared < 0)))
            || (TakesAll && fragment.Validations.Exists(validation => validation.Type == "date"));
    }

    /// <summary>The styles of the workbook for those of the fragment.</summary>
    private Reason FindStyles(out int[] styles)
    {
        if (_from is not null)
        {
            styles = [.. fragment.Styles.Select(style => style.Id)];
            return Array.TrueForAll(styles, style => style == 0 || style < workbook.Styles.CellFormats.Count) ? EditRefusal.None : EditRefusal.CannotMove;
        }

        styles = [];
        return (Has(FragmentFlags.OwnPalette) || FragmentRules.HasOwnPalette(workbook.Styles)) && fragment.Styles.Exists(style => style.HasPaletteColor)
            ? EditRefusal.CannotMove : FragmentStyles.AddTo(workbook.Styles, fragment.Styles, out styles);
    }

    private Worksheet SheetWith(int[] styles)
    {
        var sheet = new Worksheet(workbook, SheetId.None, -1, fragment.SheetName);
        fragment.Merges.ForEach(sheet.Merges.Fill);
        if (TakesLooks)
        {
            fragment.Columns.ForEach(column => sheet.Columns.Fill(column with { Style = styles[column.Style] }));
            fragment.Rows.ForEach(row => sheet.FillRow(row.Row, row.Info with { Style = row.Info.Style is { } style ? styles[style] : null }));
        }

        if (TakesAll)
        {
            fragment.Validations.ForEach(sheet.Validations.Fill);
        }

        var shared = new int[fragment.Shared.Count];
        for (var i = 0; TakesFormulas && i < shared.Length; i++)
        {
            shared[i] = sheet.Formulas.Add(new CellFormula(FormulaKind.Shared, fragment.Shared[i].Text, fragment.Shared[i].At, null, []));
        }

        foreach (var cell in fragment.Cells)
        {
            var formula = !TakesFormulas ? -1 : cell.Formula is { } text ? sheet.Formulas.Add(FormulaKind.Normal, text, cell.At, null, []) : cell.Shared >= 0 ? shared[cell.Shared] : -1;
            var value = what == PasteWhat.Formats ? default : cell.Value;
            var style = !TakesLooks ? 0 : styles[cell.Style] is not 0 and var own ? own : value.Kind == CellKind.Empty && formula < 0 ? CellBlock.BlankStyle : 0;
            if (value.Kind != CellKind.Empty || formula >= 0 || style != 0)
            {
                sheet.Cells.Fill(cell.At.Row, cell.At.Col, value.Kind, value.Number, value.Kind == CellKind.Text ? TextOf(cell) : (int)value.Error, style, formula);
            }
        }

        foreach (var array in TakesFormulas ? fragment.Arrays : [])
        {
            var at = array.Range.First;
            sheet.Cells.SetFormula(at.Row, at.Col, sheet.Formulas.Add(new CellFormula(FormulaKind.Array, array.Text, at, array.Range, [])));
            if (array.Metadata is not null)
            {
                sheet.FillExtra(at, new CellExtra(array.Metadata, null, false, null, null, null));
            }
        }

        return sheet;
    }

    /// <summary>The text of a cell in the pool, with its runs when it has some there.</summary>
    private int TextOf(in FragmentCell cell)
    {
        var strings = workbook.Strings;
        return _from is not null && cell.TextId >= 0 && cell.TextId < strings.Count && strings.SpanOf(cell.TextId).SequenceEqual(cell.Value.Text) ? cell.TextId : strings.Intern(cell.Value.Text!);
    }
}
