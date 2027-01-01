namespace Raffica.Sheets.Model;

public sealed partial class Worksheet
{
    /// <summary>The same sheet for a frozen workbook, see <see cref="Workbook.Freeze"/>.</summary>
    internal Worksheet Freeze(Workbook workbook)
    {
        var frozen = IsLoaded ? new Worksheet(workbook, Id, Index, Name, Cells.Freeze(), Formulas.Freeze()) : new Worksheet(workbook, Id, Index, Name);
        (frozen.Kind, frozen.Visibility, frozen.IsLoaded) = (Kind, Visibility, IsLoaded);
        (frozen.HasLostFormulas, frozen.FixedParts, frozen.ResultsChanged) = (HasLostFormulas, FixedParts, ResultsChanged);
        (frozen.Revision, frozen._cleanRevision, frozen._cleanFormulaRevision) = (Revision, _cleanRevision, _cleanFormulaRevision);
        if (!IsLoaded)
        {
            return frozen;
        }

        (frozen._rows, frozen._areRowsShared, _areRowsShared) = (_rows, true, true);
        _extras.ShareWith(frozen._extras);
        frozen._view = _view;
        frozen.Columns.FillFrom(Columns);
        frozen.Merges.FillFrom(Merges);
        frozen.ConditionalFormats.FillFrom(ConditionalFormats);
        frozen.Validations.FillFrom(Validations);
        frozen.Hyperlinks.FillFrom(Hyperlinks);
        frozen.Tables.FillFrom(Tables);
        frozen.Unknown.FillFrom(Unknown);
        return frozen;
    }
}
