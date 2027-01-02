using Raffica.Core.Saving;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;

namespace Raffica.Sheets.Reading;

/// <summary>What became of a save.</summary>
/// <param name="Failure">Why there is no new file; null when there is one.</param>
/// <param name="State">The number of the workbook that was saved, or was to be.</param>
/// <param name="NotCurrent">The cells whose formulas cannot be calculated, or read one that cannot: in the file they have their former values.</param>
internal sealed record SaveReply(SaveFailure? Failure, long State, int NotCurrent);

// The save is a job like an edit: it is made behind the edits that were sent before it, and those that come meanwhile wait, so what is written is a workbook that the user
// had, and nothing of the model is used by two threads.
internal sealed partial class WorkbookSession
{
    /// <summary>How long a save calculates at most, in milliseconds. What is not done then is calculated by whoever opens the file.</summary>
    private const double SaveMs = 5_000;

    /// <summary>What kind of workbook the file is, by its content. No save changes it, and a text file becomes an ordinary one.</summary>
    public PackageKind Kind { get; private set; }

    // The number of the workbook that is in the file, InNoFile for one that was restored.
    private long _savedState;

    /// <summary>
    /// Saves the workbook as it is behind every edit that was sent before. Formulas that wait are calculated first, also when the user calculates by hand unless the file says
    /// otherwise, but not for ever; a value that may be old is never saved as a current one. After a failure the target and the workbook are as they were. The first save of a
    /// text file makes a workbook of it: <see cref="Csv"/> is null then, and the text file is never written. The task ends in any case; with <see cref="Dispose"/> it is
    /// cancelled.
    /// </summary>
    /// <param name="path">A full path.</param>
    /// <param name="isSaveAs">Whether the target is the file that is open from now on. Otherwise it has to be that already.</param>
    /// <param name="overwriteChanged">
    /// Whether the user agreed that the file there is replaced: one that another program changed since it was opened, and with <paramref name="isSaveAs"/> any other. Without that a
    /// save under another name replaces none, also not one that appears while it is made.
    /// </param>
    public Task<SaveReply> SaveAsync(string path, bool isSaveAs, bool overwriteChanged)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Add(new Job<SaveReply>(SheetId.None, () => Save(path, isSaveAs, overwriteChanged)) { Needs = EditNeeds.AllSheets });
    }

    private SaveReply Save(string path, bool isSaveAs, bool overwriteChanged)
    {
        // What is typed meanwhile is made behind this, so it interrupts nothing.
        _token = _stop.Token;
        EndCopy();
        if (_workbook.IsTruncated || (_textFile is not null && _workbook.Sheets.Any(sheet => !sheet.IsLoaded)))
        {
            return new SaveReply(new SaveFailure(SaveProblem.NotRead), 0, 0);
        }

        var values = CalculateForSave();
        var (state, notCurrent) = (_editor?.State ?? 0, _calculator?.StaleCells ?? 0);
        try
        {
            _workbookFile ??= XlsxFile.From(_workbook);
            var calc = _workbook.Calc;
            if (values == CachedValues.Current && calc.FullCalcOnLoad)
            {
                _workbook.Calc = calc with { FullCalcOnLoad = false };
            }

            try
            {
                var options = new XlsxSaveOptions(overwriteChanged, values, Binding: isSaveAs ? SaveBinding.Target : SaveBinding.WhenOpened, TargetMustNotExist: isSaveAs && !overwriteChanged);
                _workbookFile.SaveAsync(path, options, _stop.Token).GetAwaiter().GetResult();
            }
            catch
            {
                if (_workbook.Calc.FullCalcOnLoad != calc.FullCalcOnLoad)
                {
                    _workbook.Calc = _workbook.Calc with { FullCalcOnLoad = calc.FullCalcOnLoad };
                }

                throw;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new SaveReply(SaveProblems.Of(ex), state, notCurrent);
        }

        ForgetTextFile();
        _savedState = state;
        SetStatus();
        return new SaveReply(null, state, notCurrent);
    }

    /// <summary>Brings the results up to date, as far as there is time, and says what is known of them.</summary>
    private CachedValues CalculateForSave()
    {
        if (!_hasChanged && !_isRestDue)
        {
            // They are those of the file, and nothing has changed that they go by.
            return CachedValues.NotCalculated;
        }

        var wasAsked = _isAsked;
        _isAsked |= CalculatesOnSave;
        CalculateUntil(_clock() + SaveMs, all: true);
        _isAsked = wasAsked && _isRestDue;
        FollowResults();
        PublishChanged([]);

        // The file can take a while.
        Tell();
        return _calculator?.CachedValuesAreCurrent == true ? CachedValues.Current : CachedValues.NotCurrent;
    }

    // Only a word of the file about the calculation by hand.
    private bool CalculatesOnSave => !_workbook.Calc.OtherAttributes.Any(a => a.Prefix.Length == 0 && a.LocalName == "calcOnSave" && a.Value is "0" or "false");

    // The workbook has a file of its own now, and nothing of it comes from the text any more.
    private void ForgetTextFile()
    {
        if (_textFile is null)
        {
            return;
        }

        _textFile.Dispose();
        (_textFile, _import, _csv) = (null, null, null);
        _isNews = true;
    }
}
