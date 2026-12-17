using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Proofing;
using Raffica.Write.Spelling;
using Raffica.Write.Viewing;

namespace Raffica.Write;

/// <summary>
/// The items of the status bar: the page (opens the outline), the words (open the counts), the language of the selection (opens the list of the language command), and at the other end the view
/// switch in front of the zoom. The note between them is the story or the field at the caret (<see cref="StatusCountText"/>). The words appear once the first count is complete, the language
/// once the document has an editing session; both follow the pauses of the user, never a key. The counts' flyout and the zoom menu are made when they first open.
/// </summary>
internal sealed partial class WriteWindow
{
    // Room for "Page 308 of 310" in both languages, so scrolling a long document does not move the items beside it.
    private const double PageFigureWidth = 100;

    private WordCountFlyout? _wordCountFlyout;

    // The language item as it was last known, and the tab it speaks of: a save leaves it as it is.
    private (WriteTab Tab, string Text)? _language;

    // Counts the refusals, so the end of an earlier one does not take a later one away.
    private int _refusals;

    /// <summary>The items of the status bar by name.</summary>
    internal StatusItems StatusItems { get; private set; } = null!;

    /// <summary>The flyout with the counts of the active document, or null while it was never opened (tests).</summary>
    internal WordCountFlyout? WordCountFlyout => _wordCountFlyout;

    /// <summary>How many times the language of the selection was asked for the status bar (tests).</summary>
    internal int LanguageReads { get; private set; }

    /// <summary>The tab the remembered language belongs to, or null (tests).</summary>
    internal WriteTab? LanguageTab => _language?.Tab;

    /// <summary>The text of the words item, for example "12,345 words".</summary>
    internal static string WordCountText(int words) =>
        WriteStrings.Fill(words == 1 ? WriteStrings.StatusWordsOne : WriteStrings.StatusWordsFormat, words.ToString("N0", WriteStrings.Culture));

    private StatusBar CreateStatusBar()
    {
        var page = new StatusItem { FigureMinWidth = PageFigureWidth, Command = DefinitionOf(WriteCommandIds.Outline), IsVisible = false };
        ToolTip.SetTip(page, WriteStrings.CmdOutline);
        var words = new StatusItem { IsVisible = false };
        ToolTip.SetTip(words, WriteStrings.StatusWordsFlyoutTitle);
        words.Click += (_, _) => OpenWordCounts();

        // The command of the ribbon is a list; the item has none of its own and opens that one. It stays on at a caret that touches no word, or it would turn grey with every space typed.
        var choose = DefinitionOf(WriteCommandIds.SpellLanguage);
        var language = new StatusItem
        {
            Command = choose with { Run = () => ChooseLanguage(choose), Picker = null, EnabledWhen = () => choose.IsEnabled || OnlyTheWordIsMissing() },
            RefusesWith = () => OnlyTheWordIsMissing() ? choose.CurrentDisabledReason : null,
            IsVisible = false,
        };
        StatusItems = new StatusItems(page, words, language, [ViewButton(WriteCommandIds.PageView), ViewButton(WriteCommandIds.WritingView)]);
        var bar = new StatusBar
        {
            Leading = { page, words, language },
            ZoomCommands = [DefinitionOf(WriteCommandIds.ActualSize), DefinitionOf(WriteCommandIds.FitWidth), DefinitionOf(WriteCommandIds.FitPage)],
        };
        bar.Trailing.AddRange(StatusItems.View);
        bar.FocusReleased += LeaveForDocument;
        return bar;

        StatusItem ViewButton(string id)
        {
            var command = DefinitionOf(id);
            return new StatusItem { IconKey = command.IconKey, Command = command, Classes = { "switch" } };
        }
    }

    // ---- the words ----

    // The active document changed, or its first page is on screen: the words item shows its count, which begins here. Called at these two moments only (the runner says when a count is done).
    private void UpdateWordCount() => ShowWordCount(Workspace.Active is { } tab ? WordCountOf(tab) : null);

    private void ShowWordCount(WordCountRunner? runner)
    {
        if (runner?.Current is { } counts)
        {
            StatusItems.Words.Text = WordCountText(counts.Words);
            StatusItems.Words.IsVisible = true;
            _wordCountFlyout?.Show(counts);
        }
        else
        {
            StatusItems.Words.IsVisible = false;
            StatusItems.Words.Text = null;
            _wordCountFlyout?.Hide();
        }
    }

    private void OpenWordCounts()
    {
        if (Workspace.Active is { } tab && WordCountOf(tab)?.Current is { } counts)
        {
            _wordCountFlyout ??= new WordCountFlyout();
            _wordCountFlyout.Show(counts);
            _wordCountFlyout.ShowAt(StatusItems.Words);
        }
    }

    // ---- the language ----

    // The language of the selection, from the facts the ribbon's rules hold already (one read per selection and revision), with the note of the spell check when a language in view has no dictionary.
    // Called with the commands' states, which wait for the typing to pause, and when the note changes.
    private void UpdateLanguageItem()
    {
        var item = StatusItems.Language;
        if (Workspace.Active is not { Editor: { } session } tab)
        {
            _language = null;
            item.IsVisible = false;
            return;
        }

        if (session is { BlockedReason: null, Selection: { } range })
        {
            LanguageReads++;
            var facts = EditCommandState.FactsOf(tab);

            // A longer selection without a language may be one that is not read at all: the item is then as empty as the value of the command's own list.
            var onePlace = ReferenceEquals(range.Start.Paragraph, range.End.Paragraph);
            _language = facts.LanguageMixed ? (tab, ShellStrings.PickerMixed)
                : facts.Language is not null || onePlace ? (tab, LanguageText(facts.Language))
                : null;
        }

        if (_language is not { } known || !ReferenceEquals(known.Tab, tab))
        {
            item.IsVisible = false;
            return;
        }

        var missing = SpellOf(tab)?.UnsupportedLanguageNote;
        var tip = missing is null ? DefinitionOf(WriteCommandIds.SpellLanguage).Name : WriteStrings.Fill(WriteStrings.NoteSpellNoDictionaryFormat, missing);
        item.Text = known.Text;
        item.IconKey = missing is null ? null : "Raffica.Icon.TriangleAlert";
        if (ToolTip.GetTip(item) as string != tip)
        {
            ToolTip.SetTip(item, tip);
        }

        item.IsVisible = true;
    }

    // The language command is off and nothing but the place of the caret stands in its way (the answer is remembered for the selection, see SpellFactsSource).
    private bool OnlyTheWordIsMissing() =>
        Workspace.Active is { Editor: { BlockedReason: null } } && ReadSpellFacts(WriteCommandIds.SpellLanguage) == SpellRefusal.NoWord;

    // The list of the command, or the reason why there is nothing to choose a language for; then a click of the pointer opened nothing and leaves the keyboard to the page.
    private void ChooseLanguage(CommandDefinition choose)
    {
        if (choose.IsEnabled)
        {
            OpenPicker(choose);
        }
        else if (choose.CurrentDisabledReason is { } why)
        {
            ShowRefusal(why);
            if (_paneFocus.LastInput == NavigationMethod.Pointer)
            {
                LeaveForDocument();
            }
        }
    }

    // Says why a click did nothing in the bar's live region, which is read out; the slot is emptied first, or the same words would not be read a second time. It goes with the next move of the caret, with
    // another document, or after the time of a note.
    private void ShowRefusal(string why)
    {
        Status.Message = null;
        Status.Message = why;
        var refusal = ++_refusals;
        DispatcherTimer.RunOnce(
            () =>
            {
                if (refusal == _refusals)
                {
                    ClearRefusal();
                }
            },
            EditHintDuration);
    }

    private void ClearRefusal() => Status.Message = null;

    // A tab closed: the bar does not hold on to it.
    private void ForgetLanguage(WriteTab tab)
    {
        if (ReferenceEquals(LanguageTab, tab))
        {
            _language = null;
        }
    }

    // The dictionary a run in the language is checked with, or the name of a language that has none; text without a language is checked in the language of the app.
    private static string LanguageText(string? language)
    {
        var ui = WriteStrings.Culture;
        return SpellLanguages.For(language, ui) switch
        {
            SpellDictionaryId.EnglishUs => WriteStrings.SpellLanguageEnUs,
            SpellDictionaryId.EnglishGb => WriteStrings.SpellLanguageEnGb,
            SpellDictionaryId.German => WriteStrings.SpellLanguageDe,
            _ => LanguageNames.Name(string.IsNullOrWhiteSpace(language) ? ui.Name : language, ui),
        };
    }
}

/// <summary>The items an app window put into its status bar.</summary>
/// <param name="Page">"Page 3 of 12"; hidden without a document.</param>
/// <param name="Words">"12,345 words"; hidden until the first count of the document is complete.</param>
/// <param name="Language">The language of the selection; hidden until the document has an editing session.</param>
/// <param name="View">The two buttons of the view switch: page view and writing view.</param>
internal sealed record StatusItems(StatusItem Page, StatusItem Words, StatusItem Language, IReadOnlyList<StatusItem> View);
