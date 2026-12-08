using System.Globalization;
using Raffica.Shell.Localization;

namespace Raffica.Hosting.Printing;

/// <summary>The text both apps show for the pages of a job that could not be printed.</summary>
internal static class PrintFailures
{
    /// <summary>The most page numbers a message lists; the rest is counted ("and 40 more").</summary>
    public const int MaxListedPages = 10;

    /// <summary>The page list: the pages counted from 1, ascending, each once, the first ten, then "and 40 more".</summary>
    /// <param name="failedPages">The pages that failed, from 0.</param>
    public static string PageList(IReadOnlyList<int> failedPages)
    {
        ArgumentNullException.ThrowIfNull(failedPages);
        var pages = failedPages.Distinct().Order().ToList();
        var listed = string.Join(", ", pages.Take(MaxListedPages).Select(p => (p + 1).ToString(CultureInfo.InvariantCulture)));
        return pages.Count > MaxListedPages ? ShellStrings.Fill(ShellStrings.PrintFailedMoreFormat, listed, pages.Count - MaxListedPages) : listed;
    }

    /// <summary>The message for the user: "These pages could not be printed: 3, 5."</summary>
    /// <param name="failedPages">The pages that failed, from 0; at least one.</param>
    public static string Message(IReadOnlyList<int> failedPages) => ShellStrings.Fill(ShellStrings.PrintFailedPagesFormat, PageList(failedPages));
}
