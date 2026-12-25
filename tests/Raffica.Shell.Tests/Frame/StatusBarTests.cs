using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>The status bar: the item groups of the app, the note between them and the zoom cluster.</summary>
public sealed class StatusBarTests
{
    private static readonly string[] s_notes = ["PART_HintText", "PART_FocusText", "PART_ContextText"];

    private static StatusItem Item(string text, double figure = 0) => new() { Text = text, FigureMinWidth = figure };

    private static CommandDefinition Command(string id, string name, Action? run = null, Func<bool>? enabled = null, string? reason = null, Func<bool>? on = null) =>
        new(id, name, "Raffica.Icon.Save", "1", run, EnabledWhen: enabled, DisabledReason: () => reason, CheckedWhen: on);

    private static Window Show(StatusBar bar, double width = 1000, ThemeMode mode = ThemeMode.Light)
    {
        bar.VerticalAlignment = VerticalAlignment.Bottom;
        var window = ControlHarness.Show(bar, mode);
        window.Width = width;
        ControlHarness.Settle(window);
        return window;
    }

    private static (Window Window, StatusBar Bar) Show()
    {
        var bar = new StatusBar { ZoomText = "100%" };
        bar.Leading.Add(Item("Page 1 of 3"));
        return (Show(bar), bar);
    }

    private static Control Part(StatusBar bar, string name) => ControlHarness.Part<Control>(bar, name);

    private static Rect Place(StatusBar bar, Visual part) => new(part.TranslatePoint(default, bar)!.Value, part.Bounds.Size);

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static StatusItemRow Row(StatusBar bar, string host) => (StatusItemRow)ControlHarness.Part<Border>(bar, host).Child!;

    // The separators of a group, in the coordinates of the bar.
    private static List<Rect> Separators(StatusBar bar, string host)
    {
        var row = Row(bar, host);
        var origin = row.TranslatePoint(default, bar)!.Value;
        return [.. row.Separators.Select(s => s.Translate(origin))];
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void TheBarIsASheet(ThemeMode mode)
    {
        var bar = new StatusBar { ZoomText = "100%" };
        bar.Leading.Add(Item("Page 1 of 3"));
        Show(bar, mode: mode);

        Assert.Equal(26, bar.Bounds.Height, 0.01);
        var sheet = ControlHarness.Part<Border>(bar, "PART_Sheet");
        Assert.Equal(bar.Bounds.Size, sheet.Bounds.Size);
        Assert.Equal(new Thickness(0, 1, 0, 0), sheet.BorderThickness);
        ControlHarness.AssertToken("Raffica.Brush.Edge.Sheet", sheet.BorderBrush);
        ControlHarness.AssertToken("Raffica.Brush.Surface.Band", sheet.Background);
        Assert.False(ControlHarness.HasShadow(bar));

        // The items fill the 25 px below the edge.
        var item = Place(bar, bar.Leading[0]);
        Assert.Equal(1, item.Top, 0.01);
        Assert.Equal(26, item.Bottom, 0.01);
        ControlHarness.AssertToken("Raffica.Brush.Text.Secondary", ((StatusItem)bar.Leading[0]).Foreground);
    }

    [AvaloniaFact]
    public void ItemsStandLeadingNoteTrailingZoom()
    {
        var first = Item("Page 1 of 3");
        var second = Item("1,234 words");
        var hidden = Item("hidden");
        hidden.IsVisible = false;
        var third = Item("English");
        var fit = Item("Fit width");
        var page = new StatusItem { Classes = { "switch" }, IconKey = "Raffica.Icon.Save" };
        var writing = new StatusItem { Classes = { "switch" }, IconKey = "Raffica.Icon.Undo" };

        // Items added before the template is applied and after it.
        var bar = new StatusBar { ZoomText = "100%", Context = "Footer, section 2" };
        bar.Leading.Add(first);
        bar.Leading.Add(third);
        bar.Trailing.Add(page);
        var window = Show(bar);
        bar.Leading.Insert(1, second);
        bar.Leading.Insert(2, hidden);
        bar.Trailing.Add(writing);
        bar.Trailing.Insert(0, fit);
        ControlHarness.Settle(window);

        // From the left: the leading items, a 1 x 11 separator with 1 px at each side between neighbours (none for a hidden item).
        Assert.Equal(4, Place(bar, first).Left, 0.01);
        Assert.Equal(Place(bar, first).Right + 3, Place(bar, second).Left, 0.01);
        Assert.Equal(Place(bar, second).Right + 3, Place(bar, third).Left, 0.01);
        var leading = Separators(bar, "PART_Leading");
        Assert.Equal(2, leading.Count);
        Assert.Equal(Place(bar, first).Right + 1, leading[0].Left, 0.01);
        Assert.Equal(Place(bar, second).Right + 1, leading[1].Left, 0.01);
        Assert.All(leading, s =>
        {
            Assert.Equal(new Size(1, 11), s.Size);
            Assert.Equal(8, s.Top, 0.01);
        });
        ControlHarness.AssertToken("Raffica.Brush.Edge.Sheet", Row(bar, "PART_Leading").SeparatorBrush);

        // The note takes the room in the middle, then the trailing items and the zoom cluster at the right edge.
        var note = Place(bar, Part(bar, "PART_Note"));
        Assert.True(note.Left >= Place(bar, third).Right, "the note follows the leading items");
        Assert.True(note.Right <= Place(bar, fit).Left, "the trailing items follow the note");
        Assert.True(note.Width > 200, $"the free room belongs to the note ({note.Width})");

        // The two buttons of a switch are one group without a separator in it; one stands in front of it and one before the zoom cluster.
        Assert.Equal(Place(bar, page).Right + 1, Place(bar, writing).Left, 0.01);
        var trailing = Separators(bar, "PART_Trailing");
        Assert.Equal(2, trailing.Count);
        Assert.InRange(trailing[0].Left, Place(bar, fit).Right, Place(bar, page).Left);
        Assert.InRange(trailing[1].Left, Place(bar, writing).Right, Place(bar, Part(bar, "PART_ZoomOut")).Left);

        var value = Place(bar, Part(bar, "PART_ZoomValue"));
        Assert.Equal(bar.Bounds.Width - 4, value.Right, 0.01);
        Assert.True(value.Width >= 54, $"{value.Width}");
        Assert.True(Place(bar, Part(bar, "PART_ZoomSlider")).Right <= Place(bar, Part(bar, "PART_ZoomIn")).Left);
        Assert.True(Place(bar, Part(bar, "PART_ZoomIn")).Right <= value.Left);

        // The lists are live: an item that goes takes its separator along, one that shows gets one.
        bar.Leading.Remove(third);
        hidden.IsVisible = true;
        ControlHarness.Settle(window);
        Assert.Equal(2, Separators(bar, "PART_Leading").Count);
        bar.Leading.Clear();
        bar.Trailing.Clear();
        ControlHarness.Settle(window);
        Assert.Empty(Separators(bar, "PART_Leading"));
        Assert.Empty(Separators(bar, "PART_Trailing"));
    }

    [AvaloniaFact]
    public void AFigureWithinItsMinimumMovesNoNeighbour()
    {
        var page = Item("Page 1 of 3", figure: 110);
        var words = Item("12 words", figure: 80);
        var language = Item("English");
        var fit = Item("Fit width", figure: 70);
        var bar = new StatusBar { ZoomText = "100%" };
        bar.Leading.AddRange([page, words, language]);
        bar.Trailing.Add(fit);
        var window = Show(bar);
        Control[] parts = [page, words, language, fit, Part(bar, "PART_ZoomOut"), Part(bar, "PART_ZoomValue")];
        var before = parts.Select(p => Place(bar, p)).ToList();

        page.Text = "Page 123 of 999";
        words.Text = "1,234 words";
        fit.Text = "118%";
        bar.ZoomText = "800%";
        bar.Context = "Footer, section 2, shared with sections 3 and 4";
        ControlHarness.Settle(window);

        Assert.Equal(before, parts.Select(p => Place(bar, p)));

        // A longer text is never cut: the item grows and its neighbours move over, the zoom cluster stays.
        page.Text = "Page 1234567 of 99999999 in a long section";
        ControlHarness.Settle(window);
        Assert.True(Place(bar, page).Width > before[0].Width);
        Assert.Equal(before[4], Place(bar, parts[4]));
    }

    [AvaloniaFact]
    public void TheStatusBarFitsA1024WindowInGerman()
    {
        ShellStrings.Culture = CultureInfo.GetCultureInfo("de");
        var write = new StatusBar { ZoomText = "100%" };
        write.Leading.AddRange([Item("Seite 1000 von 1000"), Item("1.234.567 Wörter"), Item("Englisch (Vereinigtes Königreich)")]);
        write.Trailing.Add(new StatusItem { Classes = { "switch" }, IconKey = "Raffica.Icon.Save" });
        write.Trailing.Add(new StatusItem { Classes = { "switch" }, IconKey = "Raffica.Icon.Undo" });
        AssertFits(write);

        var pdf = new StatusBar { ZoomText = "800%" };
        pdf.Leading.AddRange(
        [
            new StatusPageField { Page = 1000, PageCount = 1000, Previous = Command("pages.previous", "Vorherige Seite"), Next = Command("pages.next", "Nächste Seite") },
            Item("210 × 297 mm"),
            Item("128 Markierungen"),
        ]);
        pdf.Trailing.Add(Item("Originalgröße"));
        AssertFits(pdf);

        static void AssertFits(StatusBar bar)
        {
            bar.Context = "Fußzeile, Abschnitt 12, gemeinsam mit den Abschnitten 13, 14, 15 und allen folgenden Abschnitten des Dokuments bis zum Ende";
            var window = Show(bar, 1024);
            try
            {
                Control[] items = [.. bar.Leading, .. bar.Trailing, Part(bar, "PART_ZoomOut"), Part(bar, "PART_ZoomSlider"), Part(bar, "PART_ZoomIn"), Part(bar, "PART_ZoomValue")];

                // Every item has its full width and stands in the bar, in order and without overlap.
                var right = 0.0;
                foreach (var item in items)
                {
                    var what = (item as StatusItem)?.Text ?? item.Name ?? item.GetType().Name;
                    var place = Place(bar, item);
                    Assert.True(place.Left >= right, $"{what} overlaps its neighbour");
                    var wanted = item.DesiredSize.Width - item.Margin.Left - item.Margin.Right;
                    Assert.True(place.Width >= wanted - 0.5, $"{what} is narrower than it wants");
                    right = place.Right;
                }

                Assert.True(right <= 1024, $"{right}");

                // Only the note gives way: it ends in an ellipsis between the two groups.
                Assert.StartsWith(bar.Context, Assert.Single(LabelFit.FindClipped(window)), StringComparison.Ordinal);
                var context = ControlHarness.Part<TextBlock>(bar, "PART_ContextText");
                Assert.Equal(TextTrimming.CharacterEllipsis, context.TextTrimming);
                var note = Place(bar, context);
                Assert.True(note.Width > 0 && note.Left >= Place(bar, bar.Leading[^1]).Right && note.Right <= Place(bar, bar.Trailing[0]).Left, $"the note stands in the free room ({note})");
            }
            finally
            {
                window.Close();
            }
        }
    }

    [AvaloniaFact]
    public void TheNoteSlotShowsHintThenFocusThenContext()
    {
        var (window, bar) = Show();
        void AssertShown(string? name, string? text)
        {
            ControlHarness.Settle(window);
            Assert.Equal(name is null ? [] : [name], s_notes.Where(n => Part(bar, n).IsVisible));
            if (name is not null)
            {
                Assert.Equal(text, ControlHarness.Part<TextBlock>(bar, name).Text);
            }
        }

        AssertShown(null, null);

        bar.Context = "Footer, section 2";
        AssertShown("PART_ContextText", "Footer, section 2");
        bar.FocusPane = "Focus: Comments";
        AssertShown("PART_FocusText", "Focus: Comments");
        Assert.True(bar.IsFocusTextShown);
        bar.Hint = "Type a field code";
        AssertShown("PART_HintText", "Type a field code");
        Assert.False(bar.IsFocusTextShown);

        // All three stand at the start of the slot.
        Assert.Equal(Place(bar, Part(bar, "PART_Note")).Left, Place(bar, Part(bar, "PART_HintText")).Left, 0.01);

        bar.Hint = null;
        AssertShown("PART_FocusText", "Focus: Comments");
        bar.FocusPane = null;
        AssertShown("PART_ContextText", "Footer, section 2");
        bar.Context = null;
        AssertShown(null, null);
    }

    [AvaloniaFact]
    public void ANoteIsAControlElementNamedByItsTextAndAnEmptyOneIsNot()
    {
        var (window, bar) = Show();
        bar.Context = "Footer, section 2";
        ControlHarness.Settle(window);

        var note = ControlHarness.Part<TextBlock>(bar, "PART_ContextText");
        var peer = ControlAutomationPeer.CreatePeerForElement(note);
        Assert.True(peer.IsControlElement());
        Assert.Equal("Footer, section 2", peer.GetName());
        Assert.Equal(AutomationControlType.Text, peer.GetAutomationControlType());
        ControlHarness.AssertToken("Raffica.Brush.Text.Secondary", note.Foreground);

        // It changes in place and is not read out on its own.
        Assert.Equal(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(note));

        bar.Context = null;
        ControlHarness.Settle(window);
        Assert.False(peer.IsControlElement(), "an empty note would be an unnamed element");
    }

    [AvaloniaFact]
    public void TheZoomValueOpensTheZoomMenu()
    {
        var mode = "width";
        var ran = new List<string>();
        var canFitPage = false;
        var bar = new StatusBar
        {
            ZoomText = "118%",
            ZoomCommands =
            [
                Command("view.actualSize", "Actual size", () => ran.Add("actual"), on: () => mode == "actual"),
                Command("view.fitWidth", "Fit width", () => ran.Add("width"), on: () => mode == "width"),
                Command("view.fitPage", "Fit page", () => ran.Add("page"), () => canFitPage, "There is no page."),
            ],
        };
        var invoked = new List<string>();
        bar.CommandInvoked += c => invoked.Add(c.Id);
        var window = Show(bar);
        var value = ControlHarness.Part<StatusItem>(bar, "PART_ZoomValue");
        Assert.Equal("118%", value.Text);
        Assert.Equal("Zoom: 118%", ControlAutomationPeer.CreatePeerForElement(value).GetName());
        Assert.Equal(0, bar.ZoomMenuBuildCount);
        Assert.Null(bar.ZoomMenu);

        Assert.True(value.Focus(NavigationMethod.Tab));
        Press(window, PhysicalKey.Enter);
        ControlHarness.Settle(window);

        Assert.Equal(1, bar.ZoomMenuBuildCount);
        var items = bar.ZoomMenu!.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["Actual size", "Fit width", "Fit page"], items.Select(i => i.Header));
        Assert.Equal([false, true, false], items.Select(i => i.IsChecked));
        Assert.Equal([true, true, false], items.Select(i => i.IsEnabled));
        Assert.Equal("There is no page.", Assert.IsType<TooltipContent>(ToolTip.GetTip(items[2])).Description);
        Assert.Equal("There is no page.", AutomationProperties.GetHelpText(items[2]));
        Assert.All(items, AssertOnScreen);

        Press(window, PhysicalKey.Escape);
        ControlHarness.Settle(window);
        Assert.False(bar.ZoomMenu.IsOpen);

        // The second time the same menu opens with the states of now, and a choice runs the command.
        mode = "actual";
        canFitPage = true;
        Click(value);
        ControlHarness.Settle(window);
        Assert.Equal(1, bar.ZoomMenuBuildCount);
        Assert.Equal([true, false, false], items.Select(i => i.IsChecked));
        Assert.True(items[2].IsEnabled);
        Assert.Null(ToolTip.GetTip(items[2]));
        items[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(["page"], ran);
        Assert.Equal(["view.fitPage"], invoked);

        static void AssertOnScreen(MenuItem item)
        {
            Assert.NotNull(TopLevel.GetTopLevel(item));
            Assert.True(item.IsLoaded, "the entry is loaded");
            Assert.True(item.IsEffectivelyVisible);
            Assert.True(item.Bounds is { Width: > 0, Height: > 0 }, $"{item.Bounds}");
        }
    }

    [AvaloniaFact]
    public void WithoutZoomCommandsTheValueOpensNothing()
    {
        var (window, bar) = Show();
        var value = ControlHarness.Part<StatusItem>(bar, "PART_ZoomValue");

        Assert.False(value.Focusable);
        Assert.False(value.IsHitTestVisible);
        Click(value);
        ControlHarness.Settle(window);
        Assert.Null(bar.ZoomMenu);
        Assert.Equal(0, bar.ZoomMenuBuildCount);

        // Commands that come later make it the button.
        bar.ZoomCommands = [Command("view.fitPage", "Fit page")];
        Assert.True(value.Focusable);
        Assert.True(value.IsHitTestVisible);
    }

    [AvaloniaFact]
    public void TheStatusBarIsAnF6Stop()
    {
        var off = new StatusItem { Text = "Page 1 of 3", Command = Command("view.outline", "Outline", enabled: () => false) };
        var words = Item("12 words");
        var fit = Item("Fit width");
        var bar = new StatusBar { ZoomText = "100%", ZoomCommands = [Command("view.fitPage", "Fit page")] };
        bar.Leading.AddRange([off, words]);
        bar.Trailing.Add(fit);
        var window = Show(bar);
        IPaneStop stop = bar;
        object? Focused() => window.FocusManager!.GetFocusedElement();

        Assert.Equal("Status bar", stop.Name);
        Assert.True(stop.IsAvailable);
        Assert.True(stop.FocusFirst());
        Assert.Same(words, Focused());

        // Right and Left move between the buttons and stop at the ends.
        Control[] order = [words, fit, Part(bar, "PART_ZoomOut"), Part(bar, "PART_ZoomIn"), Part(bar, "PART_ZoomValue")];
        foreach (var next in order.Skip(1).Append(order[^1]))
        {
            Press(window, PhysicalKey.ArrowRight);
            Assert.Same(next, Focused());
        }

        foreach (var previous in order.Reverse().Skip(1).Append(order[0]))
        {
            Press(window, PhysicalKey.ArrowLeft);
            Assert.Same(previous, Focused());
        }

        // Tab reaches the slider too, which keeps the arrows for the zoom.
        Control[] tabs = [fit, Part(bar, "PART_ZoomOut"), Part(bar, "PART_ZoomSlider"), Part(bar, "PART_ZoomIn"), Part(bar, "PART_ZoomValue")];
        foreach (var next in tabs)
        {
            Press(window, PhysicalKey.Tab);
            Assert.Same(next, Focused());
        }

        Part(bar, "PART_ZoomSlider").Focus(NavigationMethod.Tab);
        Press(window, PhysicalKey.ArrowRight);
        Assert.Same(Part(bar, "PART_ZoomSlider"), Focused());
        Assert.Equal(110, bar.Zoom);

        ShellStrings.Culture = CultureInfo.GetCultureInfo("de");
        Assert.Equal("Statusleiste", stop.Name);
    }

    [AvaloniaFact]
    public void AnItemRunsItsCommandAndTheBarSaysSo()
    {
        var log = new List<string>();
        var enabled = true;
        var on = false;
        var item = new StatusItem { Text = "4 marks", Command = Command("annotate.marks", "Marks", () => log.Add("ran"), () => enabled, "No document.", () => on) };
        var bar = new StatusBar { ZoomText = "100%" };
        var view = new StatusItem { Classes = { "switch" }, IconKey = "Raffica.Icon.Save", Command = item.Command };
        bar.Trailing.Add(item);
        bar.Trailing.Add(view);
        bar.CommandInvoked += c => log.Add("invoked " + c.Id);
        Show(bar);

        Click(item);
        Assert.Equal(["ran", "invoked annotate.marks"], log);

        // The bar asks every item again.
        on = true;
        enabled = false;
        Assert.True(item.IsEnabled);
        bar.RefreshStates();
        Assert.False(item.IsEnabled);
        Assert.True(view.IsOn);
        Assert.False(item.IsOn);
    }

    [AvaloniaFact]
    public void ZoomChangedRaisesWhenTheSliderMoves()
    {
        var (_, bar) = Show();
        var raised = new List<double>();
        bar.ZoomChanged += (_, z) => raised.Add(z);

        ControlHarness.Part<Slider>(bar, "PART_ZoomSlider").Value = 150;

        Assert.Equal([150d], raised);
        Assert.Equal(150, bar.Zoom);
    }

    [AvaloniaFact]
    public void ZoomChangedReportsMultiplesOfTen()
    {
        var (_, bar) = Show();
        var raised = new List<double>();
        bar.ZoomChanged += (_, z) => raised.Add(z);
        var slider = ControlHarness.Part<Slider>(bar, "PART_ZoomSlider");

        slider.Value = 147;
        slider.Value = 203;
        slider.Value = 12;

        Assert.NotEmpty(raised);
        Assert.All(raised, z => Assert.Equal(0, z % 10));
        Assert.Equal(10, bar.Zoom);
    }

    [AvaloniaFact]
    public void TheZoomRangeReachesEightHundredPercent()
    {
        var (_, bar) = Show();
        var slider = ControlHarness.Part<Slider>(bar, "PART_ZoomSlider");
        var raised = new List<double>();
        bar.ZoomChanged += (_, z) => raised.Add(z);

        bar.Zoom = 800;
        Assert.Equal(800, bar.Zoom);
        Assert.Equal(800, slider.Value);
        Assert.Equal(800, slider.Maximum);

        // The app may set any value of the viewer range, and one above it is limited.
        bar.Zoom = 5000;
        Assert.Equal(800, bar.Zoom);

        // From 800 the plus button cannot go further, and the minus button steps down by ten from the real value.
        Click(ControlHarness.Part<Button>(bar, "PART_ZoomIn"));
        Click(ControlHarness.Part<Button>(bar, "PART_ZoomOut"));
        Assert.Equal([800d, 790d], raised);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAppWithStepsAndALimitOfItsOwnZoomsByThem(bool isShownFirst)
    {
        double[] steps = [50, 75, 125, 400];
        var (_, bar) = isShownFirst ? Show() : (null, new StatusBar());
        bar.LargestZoom = 400;
        bar.NextZoom = (zoom, isUp) => isUp ? steps.FirstOrDefault(s => s > zoom, 400) : steps.LastOrDefault(s => s < zoom, 50);
        if (!isShownFirst)
        {
            Show(bar);
        }

        var slider = ControlHarness.Part<Slider>(bar, "PART_ZoomSlider");
        var raised = new List<double>();
        bar.ZoomChanged += (_, z) => raised.Add(z);
        Click(ControlHarness.Part<Button>(bar, "PART_ZoomIn"));
        Click(ControlHarness.Part<Button>(bar, "PART_ZoomIn"));
        Click(ControlHarness.Part<Button>(bar, "PART_ZoomIn"));
        Click(ControlHarness.Part<Button>(bar, "PART_ZoomOut"));
        Click(ControlHarness.Part<Button>(bar, "PART_ZoomOut"));
        Assert.Equal([125d, 400d, 400d, 125d, 75d], raised);
        Assert.Equal((400, 75, 75), (slider.Maximum, slider.Value, bar.Zoom));

        bar.Zoom = 800;
        Assert.Equal((400, 400), (slider.Value, bar.Zoom));
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light, false)]
    [InlineData(ThemeMode.Dark, false)]
    [InlineData(ThemeMode.Light, true)]
    public void TheZoomSliderUsesNeutralTokensNotTheFluentAccent(ThemeMode mode, bool highContrast)
    {
        var (window, bar) = Show();
        try
        {
            ShellTheme.Apply(Application.Current!, mode, AppInk.Write, highContrast);
            ControlHarness.Settle(window);
            var slider = ControlHarness.Part<Slider>(bar, "PART_ZoomSlider");
            var thumb = ControlHarness.Part<Border>(slider, "PART_ThumbShape");
            ControlHarness.AssertToken("Raffica.Brush.Text.Primary", thumb.Background, "slider thumb");
            var app = Application.Current!;
            Assert.True(app.TryGetResource("SystemAccentColor", app.ActualThemeVariant, out var accent), "Fluent accent not found");
            Assert.NotEqual((Color)accent!, ControlHarness.Strict(thumb.Background));

            // The thumb is 6 x 14 with a radius of 2 and fully inside the slider (no half-clipped edge).
            var shape = new Rect(thumb.TranslatePoint(default, slider)!.Value, thumb.Bounds.Size);
            Assert.Equal(new Size(6, 14), thumb.Bounds.Size);
            Assert.Equal(new CornerRadius(2), thumb.CornerRadius);
            Assert.True(shape.Top >= 0 && shape.Bottom <= slider.Bounds.Height, $"thumb {shape} in slider {slider.Bounds}");
        }
        finally
        {
            ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        }
    }

    [AvaloniaFact]
    public void TheZoomTrackIsALineAcrossTheSliderThatTakesClicks()
    {
        var (window, bar) = Show();
        var slider = ControlHarness.Part<Slider>(bar, "PART_ZoomSlider");
        bar.Zoom = 400;
        ControlHarness.Settle(window);

        // The two lines and the thumb between them fill the 96 px (each line ends on a whole pixel, so together they can be 1 px longer).
        Assert.InRange(Line("PART_DecreaseButton", "Raffica.Brush.Text.Secondary") + Line("PART_IncreaseButton", "Raffica.Brush.Border.Control"), 96 - 6, 96 - 6 + 1);

        // A click on the track beside the thumb zooms.
        var left = slider.TranslatePoint(new Point(4, slider.Bounds.Height / 2), window)!.Value;
        window.MouseDown(left, MouseButton.Left);
        window.MouseUp(left, MouseButton.Left);
        ControlHarness.Settle(window);
        Assert.True(bar.Zoom < 400, $"{bar.Zoom}");

        double Line(string name, string token)
        {
            var button = ControlHarness.Part<Control>(slider, name);
            Assert.Equal(slider.Bounds.Height, button.Bounds.Height, 0.01);
            var line = ControlHarness.Descendants(button).OfType<Border>().Single();
            Assert.Equal(2, line.Bounds.Height);
            ControlHarness.AssertToken(token, line.Background);
            return line.Bounds.Width;
        }
    }

    [AvaloniaFact]
    public void NumbersUseTabularFiguresOfTheIndexFace()
    {
        var (_, bar) = Show();
        Assert.True(Application.Current!.TryGetResource("Raffica.Font.Index", Application.Current!.ActualThemeVariant, out var index));

        // The item, the three notes and the zoom value.
        var texts = s_notes.Select(n => ControlHarness.Part<TextBlock>(bar, n))
            .Concat(ControlHarness.Descendants(bar).OfType<StatusItem>().Where(i => i.Text is not null).Select(i => ControlHarness.Descendants(i).OfType<TextBlock>().Single()))
            .ToList();
        Assert.Equal(5, texts.Count);
        foreach (var text in texts)
        {
            Assert.Contains("index-figure", text.Classes);
            Assert.Contains(text.FontFeatures!, f => f.Tag == "tnum");
            Assert.Equal(((FontFamily)index!).Name, text.FontFamily.Name);
        }
    }

    [AvaloniaFact]
    public void TheZoomClusterHasTheSizesOfTheBoard()
    {
        var (_, bar) = Show();
        foreach (var name in new[] { "PART_ZoomOut", "PART_ZoomIn" })
        {
            Assert.Equal(new Size(26, 20), Part(bar, name).Bounds.Size);
        }

        Assert.Equal(96, Part(bar, "PART_ZoomSlider").Bounds.Width, 0.01);
        var value = ControlHarness.Part<StatusItem>(bar, "PART_ZoomValue");
        Assert.Equal(new Size(54, 25), value.Bounds.Size);

        // The value is right-aligned: its text ends at the padding.
        var text = ControlHarness.Descendants(value).OfType<TextBlock>().Single();
        Assert.Equal(54 - 9, text.TranslatePoint(new Point(text.Bounds.Width, 0), value)!.Value.X, 0.5);
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public void TheZoomButtonsAndTheSliderHaveTooltipsInTheUiLanguage(string lang)
    {
        ShellStrings.Culture = CultureInfo.GetCultureInfo(lang);
        var (_, bar) = Show();

        foreach (var (name, expected) in new[]
        {
            ("PART_ZoomOut", ShellStrings.ZoomOut),
            ("PART_ZoomIn", ShellStrings.ZoomIn),
            ("PART_ZoomSlider", ShellStrings.ZoomLevel),
        })
        {
            var tip = Assert.IsType<TooltipContent>(ToolTip.GetTip(Part(bar, name)));
            Assert.Equal(expected, tip.Title);
            Assert.False(string.IsNullOrWhiteSpace(tip.Title));
            Assert.Equal(expected, AutomationProperties.GetName(Part(bar, name)));
        }
    }

    // A left click of the pointer in the middle of a part of the window.
    private static void PointerClick(Window window, Visual part, double share = 0.5)
    {
        ControlHarness.SettleFrame(window);
        var at = part.TranslatePoint(new Point(part.Bounds.Width * share, part.Bounds.Height / 2), window)!.Value;
        window.MouseMove(at);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        ControlHarness.Settle(window);
    }

    [AvaloniaFact]
    public void AMessageStandsBeforeEveryNoteAndIsReadOut()
    {
        var (window, bar) = Show();
        bar.Hint = "Hint";
        bar.Context = "Body";
        var message = ControlHarness.Part<TextBlock>(bar, "PART_MessageText");
        var hint = ControlHarness.Part<TextBlock>(bar, "PART_HintText");
        Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(message));
        ControlHarness.AssertToken("Raffica.Brush.Danger", message.Foreground);
        Assert.True(hint.IsVisible);

        var peer = ControlAutomationPeer.CreatePeerForElement(message);
        Assert.True(peer.IsControlElement());
        var names = new List<string?>();
        peer.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutomationElementIdentifiers.NameProperty)
            {
                names.Add(e.NewValue as string);
            }
        };

        bar.Message = "There is no page 99.";
        ControlHarness.Settle(window);
        Assert.Equal("There is no page 99.", message.Text);
        Assert.Equal("There is no page 99.", peer.GetName());
        Assert.False(hint.IsVisible);
        bar.Hint = null;
        bar.FocusPane = "Focus: Pages";
        Assert.False(bar.IsFocusTextShown);
        Assert.False(bar.IsContextShown);

        bar.Message = null;
        Assert.True(bar.IsFocusTextShown);
        bar.FocusPane = null;
        Assert.True(bar.IsContextShown);

        // The same words said again are read again. A message that goes is no event: an empty name is nothing to read out.
        bar.Message = "There is no page 99.";
        Assert.Equal(["There is no page 99.", "There is no page 99."], names);
    }

    // The page field and the bar wired as an app wires them: Enter on the same wrong number twice is told twice, and typing on says nothing.
    [AvaloniaFact]
    public void AnItemWhoseClickWouldRefuseSaysWhyInItsHelpText()
    {
        string? refusal = null;
        var item = new StatusItem { Text = "German", Command = Command("language", "Proofing language", () => { }), RefusesWith = () => refusal };
        ToolTip.SetTip(item, "Proofing language");
        var bar = new StatusBar { Leading = { item } };
        Show(bar);
        Assert.Equal("Proofing language", AutomationProperties.GetHelpText(item));

        // The item stays enabled and keeps its tooltip.
        refusal = "There is no word.";
        bar.RefreshStates();
        Assert.Equal("There is no word.", AutomationProperties.GetHelpText(item));
        Assert.True(item.IsEnabled);
        Assert.Equal("Proofing language", ToolTip.GetTip(item));

        refusal = null;
        bar.RefreshStates();
        Assert.Equal("Proofing language", AutomationProperties.GetHelpText(item));
    }

    [AvaloniaFact]
    public void TheSameRefusalTwiceIsReadOutTwice()
    {
        var (window, bar) = Show();
        var page = new StatusPageField { PageCount = 12 };
        page.Refused += reason => bar.Message = reason;
        page.RefusalEnded += () => bar.Message = null;
        bar.Leading.Add(page);
        ControlHarness.Settle(window);
        var names = new List<string?>();
        ControlAutomationPeer.CreatePeerForElement(ControlHarness.Part<TextBlock>(bar, "PART_MessageText")).PropertyChanged += (_, e) =>
        {
            if (e.Property == AutomationElementIdentifiers.NameProperty)
            {
                names.Add(e.NewValue as string);
            }
        };

        var field = ControlHarness.Part<TextBox>(page, "PART_Field");
        field.Focus();
        field.Text = "99";
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        var refusal = ShellStrings.StatusPageRefused(12);
        Assert.Equal([refusal, refusal], names);

        field.Text = "9";
        Assert.Null(bar.Message);
        Assert.Equal(2, names.Count);
    }

    [AvaloniaFact]
    public void WhatActsInPlaceGivesTheKeyboardBackAfterAClickOfThePointer()
    {
        var bar = new StatusBar { ZoomText = "100%" };
        var opens = new StatusItem { Text = "Page 1 of 3", Command = Command("opens", "Opens a pane", () => { }) };
        var view = new StatusItem { Classes = { "switch" }, IconKey = "Raffica.Icon.Save", Command = Command("view", "Page view", () => { }) };
        bar.Leading.Add(opens);
        bar.Trailing.Add(view);
        var window = Show(bar);
        var released = 0;
        bar.FocusReleased += () => released++;

        PointerClick(window, view);
        Assert.Equal(1, released);
        PointerClick(window, Part(bar, "PART_ZoomOut"));
        Assert.Equal(2, released);
        Assert.Equal(90, bar.Zoom);
        PointerClick(window, Part(bar, "PART_ZoomSlider"), 0.9);
        Assert.Equal(3, released);

        // An item that opens something keeps the keyboard, or what it opened has it.
        PointerClick(window, opens);
        Assert.Equal(3, released);

        // The keyboard that went to the bar stays there, whatever it presses.
        view.Focus(NavigationMethod.Tab);
        Press(window, PhysicalKey.Enter);
        ControlHarness.Settle(window);
        Assert.Equal(3, released);
        Assert.True(view.IsFocused);
    }

    // The menu closed without a choice: after a press of the pointer, wherever it was, the keyboard goes back to the document; closed by a key it stays at the value.
    [AvaloniaTheory]
    [InlineData(false, "value")]
    [InlineData(false, "beside")]
    [InlineData(true, "value")]
    [InlineData(true, "beside")]
    [InlineData(false, "escape")]
    [InlineData(true, "escape")]
    public void AZoomMenuClosedWithThePointerGivesTheKeyboardBack(bool openedByKey, string closedBy)
    {
        var bar = new StatusBar { ZoomText = "100%", ZoomCommands = [Command("z.one", "Actual size", () => { })] };
        var window = Show(bar);
        var released = 0;
        bar.FocusReleased += () => released++;
        var value = ControlHarness.Part<StatusItem>(bar, "PART_ZoomValue");

        if (openedByKey)
        {
            value.Focus(NavigationMethod.Tab);
            Press(window, PhysicalKey.Enter);
            ControlHarness.Settle(window);
        }
        else
        {
            PointerClick(window, value);
        }

        Assert.True(bar.ZoomMenu!.IsOpen);
        Assert.Equal(0, released);

        switch (closedBy)
        {
            case "value":
                PointerClick(window, value);
                break;
            case "beside":
                var at = new Point(4, 4);
                window.MouseMove(at);
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
                ControlHarness.Settle(window);
                break;
            default:
                Press(window, PhysicalKey.Escape);
                ControlHarness.Settle(window);
                break;
        }

        Assert.False(bar.ZoomMenu.IsOpen);
        Assert.Equal(closedBy == "escape" ? 0 : 1, released);
        if (closedBy == "escape")
        {
            Assert.True(value.IsFocused);
        }
    }

    [AvaloniaFact]
    public void TheZoomMenuOpensAtAnItemOfTheAppAndGivesTheKeyboardBackAfterAClick()
    {
        var bar = new StatusBar { ZoomText = "100%" };
        var ran = new List<string>();
        bar.ZoomCommands = [Command("z.one", "Actual size", () => ran.Add("one")), Command("z.two", "Fit width", () => ran.Add("two"))];
        var fit = new StatusItem { Text = "Fit width" };
        fit.Click += (_, _) => bar.OpenZoomMenu(fit);
        bar.Trailing.Add(fit);
        var window = Show(bar);
        var released = 0;
        bar.FocusReleased += () => released++;

        PointerClick(window, fit);
        var menu = bar.ZoomMenu!;
        Assert.True(menu.IsOpen);
        Assert.Same(fit, menu.Target);
        Assert.Equal(0, released);

        var entry = menu.Items.OfType<MenuItem>().ElementAt(1);
        var root = TopLevel.GetTopLevel(entry)!;
        var at = entry.TranslatePoint(new Point(entry.Bounds.Width / 2, entry.Bounds.Height / 2), root)!.Value;
        root.MouseMove(at);
        root.MouseDown(at, MouseButton.Left);
        root.MouseUp(at, MouseButton.Left);
        ControlHarness.Settle(window);
        Assert.Equal(["two"], ran);
        Assert.False(menu.IsOpen);
        Assert.Equal(1, released);

        // The value opens the same menu at its own place; without commands nothing opens.
        Click(ControlHarness.Part<StatusItem>(bar, "PART_ZoomValue"));
        Assert.Same(menu, bar.ZoomMenu);
        Assert.Equal("PART_ZoomValue", menu.Target!.Name);
        menu.Hide();
        bar.ZoomCommands = [];
        bar.OpenZoomMenu(fit);
        Assert.Null(bar.ZoomMenu);
    }
}
