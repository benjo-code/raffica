using Avalonia.Controls;
using Raffica.Core.Printing;
using Raffica.Shell.Localization;

namespace Raffica.Hosting.Printing;

/// <summary>
/// Where the printing UI appears: the Linux dialog and the messages in the dialog queue of the window (one card at a time), the job card in
/// the notification slot of the frame. The command knows nothing of the window, so tests give it their own host.
/// </summary>
internal sealed class PrintPresenter(DialogQueue dialogs, Action<Control?> setJobSlot)
{
    private PrintJobCard? _current;

    /// <summary>Shows the print dialog of the app (where the system has none) and returns what the user chose, or null when they cancelled.</summary>
    public Task<PrintSettings?> ChooseAsync(PrintCardInput input) =>
        dialogs.ShowAsync<PrintSettings?>(done => PrintCard.Create(input, done));

    /// <summary>
    /// Asks for the choices of a job: the dialog of the system where there is one, else the print card with the printers of the system (none: the message
    /// <see cref="ShellStrings.PrintNoPrinter"/>). Returns the ticket, or null when the user cancelled or there is no printer. Call it on the UI thread: the Windows dialog needs the
    /// thread of the caller.
    /// </summary>
    /// <param name="destinations">The print system.</param>
    /// <param name="request">The pages, the page looked at, the document's name, the owner window and the defaults.</param>
    public async Task<PrintTicket?> AskAsync(IPrintDestinations destinations, PrintRequest request)
    {
        ArgumentNullException.ThrowIfNull(destinations);
        ArgumentNullException.ThrowIfNull(request);
        if (destinations.HasSystemDialog)
        {
            return await destinations.ShowDialogAsync(request, CancellationToken.None);
        }

        var printers = await destinations.GetPrintersAsync(CancellationToken.None);
        if (printers.Count == 0)
        {
            Message(ShellStrings.PrintNoPrinter);
            return null;
        }

        var chosen = await ChooseAsync(new PrintCardInput(
            request.PageCount,
            request.CurrentPage,
            request.DocumentName,
            printers,
            request.Defaults,
            name => destinations.SupportsDuplexAsync(name, CancellationToken.None)));
        return chosen is null ? null : new PrintTicket(chosen);
    }

    /// <summary>Shows the card of a running job; the caller formats the title (<see cref="PrintJobCard.TitleFor"/>).</summary>
    public PrintJobCard ShowJob(string title, Action cancel)
    {
        var card = new PrintJobCard(title, cancel);
        _current = card;
        setJobSlot(card);
        return card;
    }

    /// <summary>Takes the card away (only when it is still the one shown).</summary>
    public void HideJob(PrintJobCard card)
    {
        if (ReferenceEquals(_current, card))
        {
            _current = null;
            setJobSlot(null);
        }
    }

    /// <summary>Tells the user something; it waits behind other cards and does not hold the caller back.</summary>
    public void Message(string text) =>
        _ = dialogs.ShowAsync<bool>(done => PrintMessageCard.Create(text, () => done(true)));
}
