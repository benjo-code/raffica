using Avalonia.Automation;
using Avalonia.Controls;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;
using Raffica.Write.Commands;
using Raffica.Write.Editing;
using Raffica.Write.Links;
using Raffica.Write.Model;

namespace Raffica.Write.Dialogs;

/// <summary>
/// The Link card: the text to show, where the link goes (a web or e-mail address, or a place in the document) and Insert, or Apply and Remove link for a link that is there. An address that Write does not open, a missing
/// text and a missing place show a hint and keep the card open; nothing is repaired silently (see <see cref="LinkAddress"/>). What the user did not change goes back exactly as it came: the text with its breaks and
/// picture characters, and the address of a link from elsewhere. A text that holds more than the box can keep (a note, a picture, a field, a break and the like) is shown read-only with the reason and always goes back as it came; the
/// destination then has the keyboard. Cancel and Esc answer null.
/// </summary>
internal static class LinkEditCard
{
    /// <param name="context">The link or the selection the card is about, and the places of the document.</param>
    /// <param name="done">What the user chose, or null when the card was cancelled.</param>
    public static Dialog Create(LinkEditContext context, Action<LinkEditRequest?> done)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(done);

        var text = CardParts.Text("PART_Text", WriteStrings.LinkTextLabel, OneLine(context.Text), minWidth: 360);
        text.IsReadOnly = context.TextFixed;
        var textField = CardParts.Field(WriteStrings.LinkTextLabel, text);
        if (context.TextFixed)
        {
            var why = new TextBlock { Name = "PART_TextFixed", Text = WriteStrings.ReasonLinkTextFixed, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 380, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            why.Classes.Add("secondary");
            textField.Children.Add(why);
            AutomationProperties.SetHelpText(text, WriteStrings.ReasonLinkTextFixed);
        }

        var shownText = text.Text ?? string.Empty;
        var web = new RadioButton { Name = "PART_Web", Content = WriteStrings.LinkToAddress, IsChecked = context.Anchor is null };
        var place = new RadioButton { Name = "PART_Place", Content = WriteStrings.LinkToPlace, IsChecked = context.Anchor is not null };
        var kinds = new StackPanel { Spacing = 4, Children = { web, place } };
        var address = CardParts.Text("PART_Address", WriteStrings.LinkAddressLabel, context.Address, minWidth: 360);
        var shownAddress = address.Text ?? string.Empty;

        // A link to a place the list does not show (a hidden bookmark of a heading, one that is gone) keeps it as an entry of its own, in front.
        var places = context.Places.ToList();
        var selected = -1;
        if (context.Anchor is { } anchor)
        {
            selected = places.FindIndex(p => string.Equals(p.Bookmark, anchor, StringComparison.OrdinalIgnoreCase));
            if (selected < 0)
            {
                var display = anchor.StartsWith('_') ? WriteStrings.LinkCurrentPlace : WriteStrings.Fill(WriteStrings.LinkCurrentPlaceFormat, anchor);
                places.Insert(0, new LinkPlace(LinkPlaceKind.Bookmark, null, anchor, display));
                selected = 0;
            }
        }

        var list = new ListBox { Name = "PART_Places", ItemsSource = places.Select(p => p.Display).ToArray(), MinHeight = 120, MaxHeight = 220, MinWidth = 360 };
        list.SelectedIndex = selected;
        AutomationProperties.SetName(list, WriteStrings.LinkPlaceLabel);
        var none = new TextBlock { Name = "PART_Empty", Text = WriteStrings.LinkNoPlaces, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        none.Classes.Add("secondary");
        var addressField = CardParts.Field(WriteStrings.LinkAddressLabel, address);
        var placeField = CardParts.Field(WriteStrings.LinkPlaceLabel, list);
        var hint = CardParts.Hint();

        var (ok, cancel) = CardParts.Buttons(context.Editing ? WriteStrings.LinkApply : WriteStrings.LinkInsert, ShellStrings.Cancel);
        Button? remove = null;
        if (context.Editing)
        {
            remove = new Button { Name = "PART_Remove", Content = WriteStrings.LinkRemove };
            remove.Classes.Add("boxed");
        }

        var body = new StackPanel { Spacing = 10, MinWidth = 380 };
        body.Children.Add(textField);
        body.Children.Add(CardParts.Field(WriteStrings.LinkToLabel, kinds));
        body.Children.Add(addressField);
        body.Children.Add(placeField);
        body.Children.Add(none);
        body.Children.Add(hint);
        Control destination = context.Anchor is null ? address : list;
        var dialog = new Dialog { Title = WriteStrings.LinkCardTitle, Content = body, Footer = CardFooter.Build(ok, remove is null ? null : [remove], cancel), InitialFocus = context.TextFixed ? destination : text };

        var finish = CardParts.Once(done);

        void ShowKind()
        {
            var toPlace = place.IsChecked == true;
            addressField.IsVisible = !toPlace;
            placeField.IsVisible = toPlace && places.Count > 0;
            none.IsVisible = toPlace && places.Count == 0;
            hint.IsVisible = false;
            if (toPlace && list.SelectedIndex < 0 && places.Count > 0)
            {
                list.SelectedIndex = 0;
            }
        }

        void Refuse(string problem, TextBox? field)
        {
            hint.Text = problem;
            hint.IsVisible = true;
            field?.Focus();
            field?.SelectAll();
        }

        void Confirm()
        {
            var typed = text.Text ?? string.Empty;
            var shown = context.TextFixed || typed == shownText ? context.Text : typed;
            if (shown.Length == 0)
            {
                Refuse(WriteStrings.LinkProblemNoText, text);
                return;
            }

            if (place.IsChecked == true)
            {
                if (list.SelectedIndex < 0 || list.SelectedIndex >= places.Count)
                {
                    Refuse(WriteStrings.LinkProblemNoPlace, null);
                    return;
                }

                finish(new LinkEditRequest(LinkEditAction.Apply, shown, null, places[list.SelectedIndex]));
                return;
            }

            var entered = address.Text ?? string.Empty;
            var target = context.Address.Length > 0 && entered == shownAddress ? context.Address : LinkAddress.Normalize(entered)?.Url;
            if (target is null)
            {
                Refuse(WriteStrings.LinkProblemAddress, address);
                return;
            }

            finish(new LinkEditRequest(LinkEditAction.Apply, shown, target, null));
        }

        web.IsCheckedChanged += (_, _) => ShowKind();
        place.IsCheckedChanged += (_, _) => ShowKind();
        text.TextChanged += (_, _) => hint.IsVisible = false;
        address.TextChanged += (_, _) => hint.IsVisible = false;
        list.SelectionChanged += (_, _) => hint.IsVisible = false;
        ShowKind();

        CardParts.ConfirmOnEnter(Confirm, [text, address]);
        list.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter && e.KeyModifiers == Avalonia.Input.KeyModifiers.None)
            {
                e.Handled = true;
                Confirm();
            }
        };
        ok.Click += (_, _) => Confirm();
        if (remove is not null)
        {
            remove.Click += (_, _) => finish(new LinkEditRequest(LinkEditAction.Remove, context.Text, null, null));
        }

        cancel.Click += (_, _) => finish(null);
        dialog.CancelRequested += (_, _) => finish(null);
        return dialog;
    }

    // The text for a one-line box: breaks become blanks, the characters that stand for pictures and notes are left out. The box shows this; an unchanged box answers with the text as it was.
    private static string OneLine(string text) => text.ReplaceLineEndings(" ").Replace(ParagraphProjection.ObjectChar.ToString(), string.Empty, StringComparison.Ordinal);
}
