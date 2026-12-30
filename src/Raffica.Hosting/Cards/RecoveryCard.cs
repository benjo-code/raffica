using Avalonia.Controls;
using Avalonia.Media;
using Raffica.Hosting.Recovery;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Hosting.Cards;

/// <summary>
/// The offer for the copies of unsaved work found at start: one card for all of them. Restore is the default, Discard the second button, "Decide later" the cancel (Esc). At most
/// <see cref="MaxListed"/> copies are named (the newest first), the rest is one line with their number. Titles are file names, never document text.
/// </summary>
internal static class RecoveryCard
{
    /// <summary>How many copies the card names.</summary>
    public const int MaxListed = 20;

    // A title comes from a file of the folder (untrusted): it is shortened like the names of an open failure.
    private static string Shown(string title) => HandoverQueue.Shorten(title);

    public static Dialog Create(IReadOnlyList<RecoveryEntry> entries, string appName, Action<RecoveryChoice> chosen)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(appName);
        ArgumentNullException.ThrowIfNull(chosen);

        var finished = false;
        void Finish(RecoveryChoice choice)
        {
            if (finished)
            {
                return;
            }

            finished = true;
            chosen(choice);
        }

        var list = new StackPanel { Name = "PART_List", Spacing = 2 };
        foreach (var entry in entries.Take(MaxListed))
        {
            list.Children.Add(new TextBlock
            {
                Text = ShellStrings.RecoveryEntry(Shown(entry.Title), entry.Written.ToLocalTime().ToString("g", ShellStrings.Culture)),
                TextWrapping = TextWrapping.Wrap,
                FontWeight = FontWeight.SemiBold,
            });
        }

        if (entries.Count > MaxListed)
        {
            list.Children.Add(new TextBlock { Name = "PART_More", Text = ShellStrings.RecoveryMore(entries.Count - MaxListed), TextWrapping = TextWrapping.Wrap });
        }

        var body = new TextBlock { Name = "PART_Message", Text = ShellStrings.RecoveryBody(appName), TextWrapping = TextWrapping.Wrap };
        var restore = new Button { Name = "PART_Restore", Content = ShellStrings.RecoveryRestore };
        restore.Classes.Add("primary");
        var discard = new Button { Name = "PART_Discard", Content = ShellStrings.RecoveryDiscard };
        discard.Classes.Add("boxed");
        var later = new Button { Name = "PART_Cancel", Content = ShellStrings.RecoveryLater };
        later.Classes.Add("boxed");

        var dialog = new Dialog
        {
            Title = ShellStrings.RecoveryTitle,
            Content = new StackPanel { Spacing = 8, Children = { body, list } },
            Footer = CardFooter.Build(restore, [discard], later),
        };
        restore.Click += (_, _) => Finish(RecoveryChoice.Restore);
        discard.Click += (_, _) => Finish(RecoveryChoice.Discard);
        later.Click += (_, _) => Finish(RecoveryChoice.Later);
        dialog.CancelRequested += (_, _) => Finish(RecoveryChoice.Later);
        return dialog;
    }
}
