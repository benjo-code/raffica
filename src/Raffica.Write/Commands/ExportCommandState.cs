using Raffica.Write.Documents;

namespace Raffica.Write.Commands;

/// <summary>What the rules of Export as PDF need to know about the active tab and the window.</summary>
/// <param name="HasDocument">Whether a tab is open.</param>
/// <param name="Faulted">Whether the open or the layout of the tab failed, an edit failed, or the tab is closed: the print snapshot refuses such a tab.</param>
/// <param name="Saving">Whether a save of the tab runs.</param>
/// <param name="JobRunning">Whether a print or an export of this window runs (one at a time per window).</param>
internal readonly record struct ExportCommandState(bool HasDocument, bool Faulted, bool Saving, bool JobRunning)
{
    /// <summary>The state of a tab, read without making an editing session or reading the model.</summary>
    public static ExportCommandState Of(WriteTab? tab, bool saveRunning, bool jobRunning) =>
        tab is null
            ? default
            : new ExportCommandState(HasDocument: true, Faulted: tab.IsDisposed || tab.Runner.IsFaulted, Saving: saveRunning || tab.Editor?.IsSaving == true, JobRunning: jobRunning);

    /// <summary>Why the export cannot start now, in the UI language, or null when it can. A fault first, then a running job, then a running save. A document that is still opening may be exported: the snapshot waits for the whole of it.</summary>
    public string? Reason()
    {
        if (!HasDocument)
        {
            return null;
        }

        if (Faulted)
        {
            return WriteStrings.ReasonExportFaulted;
        }

        if (JobRunning)
        {
            return WriteStrings.ReasonPrintBusy;
        }

        return Saving ? WriteStrings.ReasonEditSaving : null;
    }

    /// <summary>
    /// Why the print cannot start now, in the UI language, or null when it can: the same states as the export (one running job at a time for both), worded for printing, and first of all a system that cannot print
    /// (<paramref name="printAvailable"/> false: CUPS is missing).
    /// </summary>
    public string? PrintReason(bool printAvailable)
    {
        if (!HasDocument)
        {
            return null;
        }

        if (!printAvailable)
        {
            return WriteStrings.ReasonPrintUnavailable;
        }

        if (Faulted)
        {
            return WriteStrings.ReasonPrintFaulted;
        }

        if (JobRunning)
        {
            return WriteStrings.ReasonPrintBusy;
        }

        return Saving ? WriteStrings.ReasonEditSaving : null;
    }
}
