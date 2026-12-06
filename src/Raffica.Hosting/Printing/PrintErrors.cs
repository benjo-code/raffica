using Raffica.Core.Printing;
using Raffica.Shell.Localization;

namespace Raffica.Hosting.Printing;

/// <summary>The text the user sees for a failed print job.</summary>
internal static class PrintErrors
{
    /// <summary>The text for the user: our own messages as they are, everything else (it may name paths) as the general one.</summary>
    /// <param name="exception">What went wrong.</param>
    /// <returns>A message in the UI language.</returns>
    public static string Text(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is PrintException)
        {
            string[] known =
            [
                ShellStrings.PrintLockedReason,
                ShellStrings.PrintErrorStart,
                ShellStrings.PrintErrorPage,
                ShellStrings.PrintErrorDialog,
                ShellStrings.PrintNoService,
                ShellStrings.PrintNoPrinter,
            ];
            if (Array.IndexOf(known, exception.Message) >= 0)
            {
                return exception.Message;
            }
        }

        return ShellStrings.PrintErrorStart;
    }
}
