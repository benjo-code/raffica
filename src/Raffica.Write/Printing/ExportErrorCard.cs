using Avalonia.Controls;
using Avalonia.Media;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Write.Printing;

/// <summary>
/// Tells the user that an export failed: the name of the PDF, what went wrong and what can be done (one text per <see cref="ExportProblem"/>, never the message of an exception), and that the document is
/// still open and a file that stood there was not replaced. One OK button.
/// </summary>
internal static class ExportErrorCard
{
    public static Dialog Create(string fileName, ExportProblem problem, Action done)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(done);

        var name = new TextBlock { Name = "PART_Name", Text = fileName, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var reason = new TextBlock { Name = "PART_Message", Text = Text(problem), TextWrapping = TextWrapping.Wrap };
        var kept = new TextBlock { Name = "PART_Kept", Text = WriteStrings.ExportErrorKept, TextWrapping = TextWrapping.Wrap };
        var ok = new Button { Name = "PART_Ok", Content = ShellStrings.Ok };
        ok.Classes.Add("primary");

        var dialog = new Dialog
        {
            Title = WriteStrings.ExportErrorTitle,
            Content = new StackPanel { Spacing = 8, Children = { name, reason, kept } },
            Footer = CardFooter.Only(ok),
        };
        ok.Click += (_, _) => done();
        dialog.CancelRequested += (_, _) => done();
        return dialog;
    }

    /// <summary>The words for a problem in the UI language.</summary>
    public static string Text(ExportProblem problem) => WriteStrings.Get(KeyOf(problem));

    /// <summary>The string key of a problem (the wording test asks every member in both languages).</summary>
    internal static string KeyOf(ExportProblem problem) => problem switch
    {
        ExportProblem.TargetNotWritable => nameof(WriteStrings.ExportProblemTargetNotWritable),
        ExportProblem.DiskFull => nameof(WriteStrings.ExportProblemDiskFull),
        ExportProblem.TargetIsOpenDocument => nameof(WriteStrings.ExportProblemTargetIsOpenDocument),
        ExportProblem.NotAPdf => nameof(WriteStrings.ExportProblemNotAPdf),
        _ => nameof(WriteStrings.ExportProblemUnknown),
    };
}
