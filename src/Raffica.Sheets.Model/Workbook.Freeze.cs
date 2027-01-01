namespace Raffica.Sheets.Model;

public sealed partial class Workbook
{
    /// <summary>
    /// The workbook as it is now, as one of its own that another thread may use, and change, while this one is edited on; it takes no new text. Its sheets have the same ids. Costs little: both have
    /// the same cells, formulas, rows and extras of cells until one of them writes to a part of them, which copies it. The texts are the same for both, as nobody ever
    /// changes one, and the lists are copied. A sheet that is not read to its end comes without what was read of it.
    /// </summary>
    internal Workbook Freeze()
    {
        // The frozen one follows nothing: it knows no file.
        var frozen = new Workbook(Strings, Styles.Freeze())
        {
            Date1904 = Date1904,
            CompatibilityVersion = CompatibilityVersion,
            Theme = Theme,
            HasFile = HasFile,
            IsTruncated = IsTruncated,
            IsShared = IsShared,
            Places = Places,
            _activeSheet = _activeSheet,
            _calc = _calc,
            _lastPlaces = _lastPlaces,
            Windows = Windows,
        };
        frozen.Names.FillFrom(Names);
        frozen.Unknown.FillFrom(Unknown);
        frozen._byId.AddRange(Enumerable.Repeat<Worksheet?>(null, LastId.Value));
        foreach (var sheet in _sheets)
        {
            var copy = sheet.Freeze(frozen);
            frozen._sheets.Add(copy);
            frozen._byId[copy.Id.Value] = copy;
        }

        frozen._changes.AddRange(_changes);
        frozen._inFile.UnionWith(_inFile);

        // A stack is read from its top.
        foreach (var places in _formerPlaces.Reverse())
        {
            frozen._formerPlaces.Push(places);
        }

        (frozen.Revision, frozen._cleanRevision, frozen.ChangedCells, frozen.ChangedInputs) = (Revision, _cleanRevision, ChangedCells, ChangedInputs);
        return frozen;
    }
}
