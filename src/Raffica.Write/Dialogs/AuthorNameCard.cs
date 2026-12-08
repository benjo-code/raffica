using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;
using Raffica.Write.Settings;

namespace Raffica.Write.Dialogs;

/// <summary>
/// The author name card: comments carry a name and initials, and the app asks for them once, the first time a comment is added. The boxes start with the saved values (or empty;
/// nothing is taken from the system), the initials follow the name while the user has not changed them, an empty name shows its reason in the hint and keeps the card open, and
/// the input is trimmed. OK answers the name and the initials, Cancel and Esc answer null. The card writes nothing itself and never puts the name into a log or a message.
/// </summary>
internal static class AuthorNameCard
{
    /// <summary>The longest name the card takes.</summary>
    public const int MaxNameLength = WriteSettings.MaxAuthorNameLength;

    /// <summary>The longest initials the card takes.</summary>
    public const int MaxInitialsLength = WriteSettings.MaxAuthorInitialsLength;

    /// <param name="name">The saved name, or empty.</param>
    /// <param name="initials">The saved initials, or empty.</param>
    /// <param name="done">The trimmed name and initials, or null when the card was cancelled.</param>
    public static Dialog Create(string name, string initials, Action<(string Name, string Initials)?> done)
    {
        ArgumentNullException.ThrowIfNull(done);

        var nameBox = CardParts.Text("PART_Name", WriteStrings.AuthorNameLabel, name, minWidth: 280);
        nameBox.MaxLength = MaxNameLength;
        var initialsBox = CardParts.Text("PART_Initials", WriteStrings.AuthorInitialsLabel, initials, minWidth: 80);
        initialsBox.MaxLength = MaxInitialsLength;
        var hint = CardParts.Hint();

        var (ok, cancel) = CardParts.Buttons(WriteStrings.AuthorOk, ShellStrings.Cancel);
        var message = new TextBlock { Text = WriteStrings.AuthorMessage, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 340, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        message.Classes.Add("secondary");
        var body = new StackPanel { Spacing = 10, MinWidth = 340 };
        body.Children.Add(message);
        body.Children.Add(CardParts.Field(WriteStrings.AuthorNameLabel, nameBox));
        body.Children.Add(hint);
        body.Children.Add(CardParts.Field(WriteStrings.AuthorInitialsLabel, initialsBox));
        var dialog = new Dialog { Title = WriteStrings.AuthorTitle, Content = body, Footer = CardFooter.Build(ok, null, cancel) };

        var finish = CardParts.Once(done);

        // The initials follow the name as long as they are what the name would give (or empty); once the user wrote their own, they stay.
        var lastName = nameBox.Text ?? string.Empty;
        nameBox.TextChanged += (_, _) =>
        {
            hint.IsVisible = false;
            var current = nameBox.Text ?? string.Empty;
            var shown = initialsBox.Text ?? string.Empty;
            if (shown.Length == 0 || shown == InitialsFor(lastName))
            {
                initialsBox.Text = InitialsFor(current);
            }

            lastName = current;
        };

        void Confirm()
        {
            var text = WriteSettings.CleanAuthorText(nameBox.Text, MaxNameLength);
            if (text.Length == 0)
            {
                hint.Text = WriteStrings.AuthorProblemEmpty;
                hint.IsVisible = true;
                nameBox.Focus();
                nameBox.SelectAll();
                return;
            }

            var typed = WriteSettings.CleanAuthorText(initialsBox.Text, MaxInitialsLength);
            finish((text, typed.Length == 0 ? InitialsFor(text) : typed));
        }

        CardParts.ConfirmOnEnter(Confirm, [nameBox, initialsBox]);
        ok.Click += (_, _) => Confirm();
        cancel.Click += (_, _) => finish(null);
        dialog.CancelRequested += (_, _) => finish(null);
        dialog.InitialFocus = nameBox;
        return dialog;
    }

    /// <summary>
    /// The initials a name offers: the first letter of each word, upper case, at most three. A word that does not start with a letter (a number, a sign) gives none; a letter outside the
    /// basic plane counts as one letter.
    /// </summary>
    internal static string InitialsFor(string? name)
    {
        var initials = new StringBuilder();
        var count = 0;
        foreach (var word in (name ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (count == 3)
            {
                break;
            }

            var element = StringInfo.GetNextTextElement(word);
            if (!Rune.TryGetRuneAt(element, 0, out var first) || !Rune.IsLetter(first))
            {
                continue;
            }

            initials.Append(Rune.ToUpperInvariant(first).ToString());
            count++;
        }

        return initials.ToString();
    }
}
