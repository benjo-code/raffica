namespace Raffica.Sheets.Model;

public sealed partial class Workbook
{
    /// <summary>
    /// The workbook as it is now, as one of its own that another thread may use, and change, while this one is edited on; it takes no new text. Costs little: both have
    /// the same cells, formulas, rows and extras of cells until one of them writes to a part of them, which copies it. The texts are the same for both, as nobody ever
    /// changes one, and the lists are copied. A sheet that is not read to its end comes without what was read of it.
    /// </summary>
    internal Workbook Freeze()
    {
        // The frozen one follows no shift: it knows no file.
        var frozen = new Workbook(Strings, Styles.Freeze())
        {
            Date1904 = Date1904,
            CompatibilityVersion = CompatibilityVersion,
            Theme = Theme,
            HasFile = HasFile,
            IsTruncated = IsTruncated,
            Places = Places,
            _activeSheet = _activeSheet,
            _calc = _calc,
            _lastPlaces = _lastPlaces,
        };
        frozen.Names.FillFrom(Names);
        frozen.Unknown.FillFrom(Unknown);
        foreach (var sheet in _sheets)
        {
            frozen._sheets.Add(sheet.Freeze(frozen));
        }

        frozen._shifts.AddRange(_shifts);

        // A stack is read from its top.
        foreach (var places in _formerPlaces.Reverse())
        {
            frozen._formerPlaces.Push(places);
        }

        (frozen.Revision, frozen._cleanRevision, frozen.ChangedCells, frozen.ChangedInputs) = (Revision, _cleanRevision, ChangedCells, ChangedInputs);
        return frozen;
    }
}
