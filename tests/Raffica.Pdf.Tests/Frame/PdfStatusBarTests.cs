using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Core.Viewing;
using Raffica.Pdf.Annotating;
using Raffica.Pdf.Commands;
using Raffica.Pdf.Documents;
using Raffica.Pdf.Panes;
using Raffica.Pdf.Tests.Annotating;
using Raffica.Pdf.Tests.Printing;
using Raffica.Pdf.Tests.Viewing;
using Raffica.Shell;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Theming;
using Raffica.TestSupport;
using Xunit;
using static Raffica.Pdf.Tests.Frame.PdfFrameHelpers;

namespace Raffica.Pdf.Tests.Frame;

/// <summary>
/// The status bar of the PDF window (B1 spec 5.9): the page field, the size of the page, the marks, then the fit mode in front of the zoom. Each item does something, and nothing of the bar is
/// computed before it is used.
/// </summary>
public sealed class PdfStatusBarTests
{
    private static async Task<PdfTab> OpenAsync(WindowFixture fixture, string name = "a.pdf", string file = "pages-marked.pdf")
    {
        var window = fixture.Window;
        var tab = await window.Flow.OpenAsync(Copy(fixture, name, file)) ?? throw new InvalidOperationException(name + " did not open");
        await ViewFixture.WaitAsync(() => window.ActiveView is { FirstSharpPageShown: true, IsFocused: true });
        Layout(window);
        return tab;
    }

    private static T Part<T>(Visual root, string name)
        where T : Control => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static TextBox Field(PdfWindow window) => Part<TextBox>(window.StatusItems.Page, "PART_Field");

    // Types a number into the page field, as a user who clicked into it does (the click selects the number that is there).
    private static void Type(PdfWindow window, string digits)
    {
        var field = Field(window);
        if (!field.IsFocused)
        {
            PointerClick(window, field);
        }

        Assert.True(field.IsFocused);
        window.KeyTextInput(digits);
        ViewFixture.Pump();
        Assert.Equal(digits, field.Text);
    }

    [AvaloniaFact]
    public void EveryItemHasANameBeforeADocument()
    {
        using var fixture = WindowFixture.Create();
        var items = fixture.Window.StatusItems;

        Assert.All([items.Size, items.Marks, items.Fit], item => Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(item))));
        Assert.Equal(ShellStrings.ZoomLevel, AutomationProperties.GetName(items.Fit));
    }

    [AvaloniaTheory]
    [InlineData("en", "210 × 297 mm", "Marks", "Actual size")]
    [InlineData("de", "210 × 297 mm", "Markierungen", "Originalgröße")]
    public async Task TheItemsAreTheTable(string language, string size, string marks, string fit) => await InLanguageAsync(language, async () =>
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture, file: "dark-sample.pdf");
        var items = window.StatusItems;

        // No save state and no other item: the dot of the chip says what is unsaved.
        Assert.Equal([items.Page, items.Size, items.Marks], window.Status.Leading);
        Assert.Equal([items.Fit], window.Status.Trailing);
        Assert.All(new Control[] { items.Page, items.Size, items.Marks, items.Fit }, item => Assert.True(item.IsEffectivelyVisible, item.ToString()));
        Assert.Equal(size, items.Size.Text);
        Assert.Equal(marks, items.Marks.Text);
        Assert.Equal(fit, items.Fit.Text);
        Assert.Equal(1, items.Page.Page);
        Assert.Equal(window.ActiveView!.PageCount, items.Page.PageCount);
        Assert.Same(Command(window, PdfCommandIds.PreviousPage), items.Page.Previous);
        Assert.Same(Command(window, PdfCommandIds.NextPage), items.Page.Next);
        Assert.Same(Command(window, PdfCommandIds.DocumentInfo), items.Size.Command);
        Assert.Same(Command(window, PdfCommandIds.MarksPane), items.Marks.Command);
        Assert.Equal(
            [PdfCommandIds.ActualSize, PdfCommandIds.FitWidth, PdfCommandIds.FitPage],
            window.Status.ZoomCommands.Select(c => c.Id));

        // What each item does is its tooltip and its help text.
        Assert.Equal(Command(window, PdfCommandIds.DocumentInfo).Name, ToolTip.GetTip(items.Size));
        Assert.Equal(Command(window, PdfCommandIds.DocumentInfo).Name, AutomationProperties.GetHelpText(items.Size));
        Assert.Equal(Command(window, PdfCommandIds.MarksPane).Name, ToolTip.GetTip(items.Marks));
        Assert.Equal(ShellStrings.ZoomLevel, ToolTip.GetTip(items.Fit));
    });

    [AvaloniaFact]
    public async Task TheItemsComeAndGoWithTheDocument()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var items = window.StatusItems;
        Control[] all = [items.Page, items.Size, items.Marks, items.Fit];
        Assert.All(all, item => Assert.False(item.IsVisible, item.ToString()));

        var first = await OpenAsync(fixture);
        var second = await OpenAsync(fixture, "b.pdf", "wide-page.pdf");
        Assert.All(all, item => Assert.True(item.IsVisible, item.ToString()));
        Assert.Equal(1, items.Page.PageCount);
        var wide = items.Size.Text;

        window.Workspace.Select(first);
        Layout(window);
        Assert.Equal(6, items.Page.PageCount);
        Assert.NotEqual(wide, items.Size.Text);

        await window.Workspace.CloseAsync(first);
        Layout(window);
        Assert.Equal(1, items.Page.PageCount);
        Assert.Equal(wide, items.Size.Text);
        await window.Workspace.CloseAsync(second);
        Layout(window);
        Assert.All(all, item => Assert.False(item.IsVisible, item.ToString()));
    }

    [AvaloniaFact]
    public async Task ThePageFieldGoesToAPage()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture, file: "text-dense.pdf");
        var view = window.ActiveView!;
        var page = window.StatusItems.Page;

        // The typed page; the keyboard stays in the field until Enter, then it is the document's.
        Type(window, "4");
        Assert.Equal(0, view.CurrentPage);
        PressKey(window, PhysicalKey.Enter);
        Assert.Equal(3, view.CurrentPage);
        await PageHasFocusAsync(window);
        Assert.Equal(4, page.Page);
        Assert.Equal("4", Field(window).Text);

        // The two buttons; the keyboard goes back to the page.
        PointerClick(window, Part<StatusItem>(page, "PART_Next"));
        Assert.Equal(4, view.CurrentPage);
        Assert.Equal(5, page.Page);
        await PageHasFocusAsync(window);
        PointerClick(window, Part<StatusItem>(page, "PART_Previous"));
        Assert.Equal(3, view.CurrentPage);
        await PageHasFocusAsync(window);

        // Esc gives up and restores the number.
        Type(window, "2");
        PressKey(window, PhysicalKey.Escape);
        Assert.Equal("4", Field(window).Text);
        Assert.Equal(3, view.CurrentPage);
        Assert.Null(window.Status.Message);
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task ARefusedPageShowsTheReason(string language) => await InLanguageAsync(language, async () =>
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await OpenAsync(fixture);
        var view = window.ActiveView!;
        var reason = ShellStrings.StatusPageRefused(6);
        void Refuse()
        {
            Type(window, "99");
            PressKey(window, PhysicalKey.Enter);
            Assert.Equal(reason, window.Status.Message);
            Assert.True(Field(window).IsFocused, "the user types another number");
            Assert.Equal(0, view.CurrentPage);
        }

        // In the note slot, where a screen reader hears it at once.
        Refuse();
        var note = window.Status.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == reason && t.IsEffectivelyVisible);
        Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(note));
        Assert.True(note.Bounds.Width >= note.DesiredSize.Width - 0.5, "the reason is not cut");

        // It goes with the next number, with Esc, with a page and with another document.
        window.KeyTextInput("3");
        ViewFixture.Pump();
        Assert.Null(window.Status.Message);
        PressKey(window, PhysicalKey.Escape);
        Refuse();
        PressKey(window, PhysicalKey.Escape);
        Assert.Null(window.Status.Message);
        Refuse();
        view.GoToPage(2);
        ViewFixture.Pump();
        Assert.Null(window.Status.Message);
        view.GoToPage(0);
        ViewFixture.Pump();
        PressKey(window, PhysicalKey.Escape);
        Refuse();
        await OpenAsync(fixture, "b.pdf");
        Assert.Null(window.Status.Message);
        Assert.Equal("1", Field(window).Text);

        window.Workspace.Select(tab);
        await PageHasFocusAsync(window);
        Refuse();
        window.ShowStart();
        Layout(window);
        Assert.Null(window.Status.Message);
    });

    [AvaloniaFact]
    public async Task TheSizeItemOpensTheDocumentInfo()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);
        PointerClick(window, window.StatusItems.Size);
        await PrintHost.UntilAsync(() => window.Host.ActiveDialog is { });
        Assert.Equal(PdfStrings.InfoTitle, window.Host.ActiveDialog!.Title);
        window.Host.Close();
    }

    [AvaloniaFact]
    public async Task TheMarksItemCountsOnceLoaded()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await OpenAsync(fixture, file: "annotations.pdf");
        var item = window.StatusItems.Marks;

        // The marks are not read for the status bar: the item only says what it opens.
        Assert.Null(window.MarksOf(tab));
        Assert.Equal("Marks", item.Text);

        PointerClick(window, item);
        Assert.True(window.CommentsPane.IsOpen);
        Assert.True(window.CommentsPane.IsKeyboardFocusWithin);
        Assert.DoesNotContain("checked", item.Classes);
        var pane = window.MarksOf(tab)!;
        await ViewFixture.WaitAsync(() => pane.Model.IsLoaded && item.Text != "Marks");
        var all = pane.Model.Count(MarkFilter.All).Marks;
        Assert.True(all > 1);
        Assert.Equal($"{all} marks", item.Text);

        // Every mark of the document, whatever the list shows.
        pane.Filter.SelectedIndex = (int)MarkFilter.Underline;
        ViewFixture.Pump();
        Assert.Equal($"{all} marks", item.Text);

        // Another document has its own count; back here the number is the one that is known.
        await OpenAsync(fixture, "b.pdf");
        Assert.Equal("Marks", item.Text);
        window.Workspace.Select(tab);
        Layout(window);
        Assert.Equal($"{all} marks", item.Text);

        // The same item closes the pane and the keyboard goes to the page.
        PointerClick(window, item);
        Assert.False(window.CommentsPane.IsOpen);
        await PageHasFocusAsync(window);
        Assert.Equal($"{all} marks", item.Text);
    }

    // A save swaps the document and its marks are read again: the number that is known stays until then, in the bar and in the header of the pane, and another document still has its own.
    [AvaloniaFact]
    public async Task TheMarksCountStaysThroughASave()
    {
        using var fixture = WindowFixture.Create(realSave: true);
        var window = fixture.Window;
        var other = await OpenAsync(fixture, "b.pdf");

        // Many pages, so the second read takes a while after its first mark was found.
        var tab = await OpenAsync(fixture, file: "thousand-pages.pdf");
        var item = window.StatusItems.Marks;
        PointerClick(window, item);
        var model = window.MarksOf(tab)!.Model;
        await ViewFixture.WaitAsync(() => model.IsLoaded && item.Text == "0 marks");
        Assert.NotNull(await AnnotatedFile.HighlightAsync(tab.Annotations));
        await tab.Annotations.FlushAsync();
        await ViewFixture.WaitAsync(() => item.Text == "1 mark" && window.CommentsPane.Count == 1);

        var shown = new List<string?>();
        item.PropertyChanged += (_, e) =>
        {
            if (e.Property == StatusItem.TextProperty)
            {
                shown.Add(item.Text);
            }
        };
        window.CommentsPane.PropertyChanged += (_, e) =>
        {
            if (e.Property == Pane.CountProperty)
            {
                shown.Add($"pane: {window.CommentsPane.Count}");
            }
        };
        var (document, reads) = (tab.Session.Document, model.ReadCount);

        // The window asks the platform for the key of its commands, and the headless one says Control on macOS too.
        PressKey(window, PhysicalKey.S, (RawInputModifiers)(int)Application.Current!.PlatformSettings!.HotkeyConfiguration.CommandModifiers);
        await ViewFixture.WaitAsync(() => !tab.IsDirty && !ReferenceEquals(document, tab.Session.Document) && model.ReadCount >= reads + tab.Session.Document!.PageCount && model.IsLoaded);
        ViewFixture.Pump();
        Assert.Empty(shown);
        Assert.Equal("1 mark", item.Text);

        window.Workspace.Select(other);
        Layout(window);
        Assert.Equal("Marks", item.Text);
    }

    [AvaloniaFact]
    public async Task TheMarksItemSaysWhyItIsOff()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);
        await window.ToggleRedactAsync();
        Layout(window);
        var item = window.StatusItems.Marks;
        var reason = Command(window, PdfCommandIds.MarksPane).CurrentDisabledReason;
        Assert.False(item.IsEnabled);
        Assert.False(string.IsNullOrEmpty(reason));
        Assert.Equal(reason, AutomationProperties.GetHelpText(item));
        Assert.Equal(reason, Assert.IsType<TooltipContent>(ToolTip.GetTip(item)).Description);
        Assert.True(ToolTip.GetShowOnDisabled(item));

        await window.ToggleRedactAsync();
        await ViewFixture.WaitAsync(() => item.IsEnabled);
    }

    [AvaloniaFact]
    public async Task TheFitItemNamesTheZoomMode()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);
        var view = window.ActiveView!;
        var fit = window.StatusItems.Fit;
        foreach (var (mode, id) in new[] { (ZoomMode.FitWidth, PdfCommandIds.FitWidth), (ZoomMode.FitPage, PdfCommandIds.FitPage), (ZoomMode.ActualSize, PdfCommandIds.ActualSize) })
        {
            view.SetZoomMode(mode);
            ViewFixture.Pump();
            Assert.Equal(Command(window, id).Name, fit.Text);
            Assert.Equal(ShellStrings.ZoomLevel, ToolTip.GetTip(fit));
        }

        // A zoom of no mode is its percentage, and the tooltip says what that is.
        view.SetZoom(1.5);
        ViewFixture.Pump();
        Assert.Equal("150%", fit.Text);
        Assert.Equal("Free zoom", ToolTip.GetTip(fit));
        Assert.Equal("Free zoom", AutomationProperties.GetHelpText(fit));

        // A click opens the menu of the zoom value, at the item.
        PointerClick(window, fit);
        Layout(window);
        var menu = window.Status.ZoomMenu!;
        Assert.True(menu.IsOpen);
        Assert.Same(fit, menu.Target);
        Assert.Equal(["Actual size", "Fit width", "Fit page"], menu.Items.OfType<MenuItem>().Select(i => i.Header as string ?? AutomationProperties.GetName(i)));
        menu.Hide();
        Layout(window);
        Assert.False(menu.IsOpen);
    }

    [AvaloniaTheory]
    [InlineData("en", "Ctrl+")]
    [InlineData("de", "Strg+")]
    public async Task TheZoomMenuShowsTheShortcuts(string language, string command) => await InLanguageAsync(language, async () =>
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);
        PointerClick(window, window.StatusItems.Fit);
        Layout(window);
        var modifier = OperatingSystem.IsMacOS() ? "⌘" : command;
        Assert.Equal(
            [modifier + "0", modifier + "1", modifier + "2"],
            window.Status.ZoomMenu!.Items.OfType<MenuItem>().Select(i => Part<TextBlock>(i, "PART_InputGestureText").Text));
        window.Status.ZoomMenu.Hide();
    });

    [AvaloniaFact]
    public async Task AClickInTheBarGivesTheKeyboardBackToThePage()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);
        ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Pdf, forceHighContrast: false);
        foreach (var name in new[] { "PART_ZoomOut", "PART_ZoomIn" })
        {
            PointerClick(window, Part<Button>(window.Status, name));
            await PageHasFocusAsync(window);
        }

        // The slider too, once the pointer lets go of it.
        var slider = window.Status.GetVisualDescendants().OfType<Slider>().Single();
        SettleFrame(window);
        var at = CentreOf(window, slider);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        await PageHasFocusAsync(window);

        // And a second click on the zoom value, which lands on the layer of the open menu and only closes it.
        var value = Part<StatusItem>(window.Status, "PART_ZoomValue");
        PointerClick(window, value);
        Assert.True(window.Status.ZoomMenu!.IsOpen);
        at = CentreOf(window, value);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Assert.False(window.Status.ZoomMenu.IsOpen);
        await PageHasFocusAsync(window);

        // Reached with the keyboard, the bar keeps it.
        PressKey(window, PhysicalKey.F6, RawInputModifiers.Shift);
        var plus = Part<Button>(window.Status, "PART_ZoomIn");
        Assert.True(plus.Focus(NavigationMethod.Tab));
        PressKey(window, PhysicalKey.Enter);
        await Task.Delay(100);
        Layout(window);
        Assert.True(plus.IsFocused);
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task EveryItemFitsANarrowWindow(string language) => await InLanguageAsync(language, async () =>
    {
        using var fixture = WindowFixture.Create(width: 1024);
        var window = fixture.Window;
        await OpenAsync(fixture, file: "thousand-pages.pdf");
        var items = window.StatusItems;
        window.ActiveView!.SetZoomMode(ZoomMode.FitPage);
        ViewFixture.Pump();
        items.Size.Text = "1189 × 1189 mm";
        items.Marks.Text = PdfStrings.Fill(PdfStrings.StatusMarks, 1234);
        Layout(window);

        Control[] shown = [items.Page, items.Size, items.Marks, items.Fit, Part<StatusItem>(window.Status, "PART_ZoomValue")];
        var edge = 0.0;
        foreach (var control in shown)
        {
            var left = control.TranslatePoint(default, window)!.Value.X;
            Assert.True(left >= edge - 0.5, $"{control} starts at {left} before the one in front of it ends at {edge}");
            Assert.True(control.Bounds.Width >= control.DesiredSize.Width - control.Margin.Left - control.Margin.Right - 0.5, $"{control} is cut");
            edge = left + control.Bounds.Width;
        }

        Assert.True(edge <= window.ClientSize.Width, $"the zoom value ends at {edge}");

        // The note between them has room for the reason of a refused page.
        window.Status.Message = ShellStrings.StatusPageRefused(1000);
        Layout(window);
        var note = window.Status.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == window.Status.Message && t.IsEffectivelyVisible);
        Assert.True(note.Bounds.Width >= note.DesiredSize.Width - 0.5, "the reason is not cut");
        Assert.False(note.TextLayout.TextLines.Any(l => l.HasCollapsed), "the reason is not cut");
    });

    // A scrolled page changes the numbers and nothing else: no item moves beside the page field.
    [AvaloniaFact]
    public async Task TurningPagesMovesNoItem()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture, file: "thousand-pages.pdf");
        var before = window.StatusItems.Size.TranslatePoint(default, window)!.Value.X;
        foreach (var page in new[] { 9, 99, 999 })
        {
            window.ActiveView!.GoToPage(page);
            Layout(window);
            Assert.Equal(page + 1, window.StatusItems.Page.Page);
            Assert.Equal(before, window.StatusItems.Size.TranslatePoint(default, window)!.Value.X);
        }
    }

    [AvaloniaFact]
    public async Task StartupCreatesNoStatusWork()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await OpenAsync(fixture);
        Assert.Null(window.Status.ZoomMenu);
        Assert.Equal(0, window.Status.ZoomMenuBuildCount);
        Assert.Null(window.MarksOf(tab));
        Assert.Null(tab.OrganizeIfCreated);
        Assert.Null(tab.RedactIfCreated);
        Assert.Null(window.CommentsPane.Content);
        Assert.Null(Assert.IsType<PagesPane>(window.NavigationPane.Content).FooterIfCreated);

        // Turning pages between the ends refreshes no command states of the window, asks the two step commands of the page field nothing and reads no marks.
        window.ActiveView!.GoToPage(3);
        ViewFixture.Pump();
        var (refreshes, asked) = (0, 0);
        window.StatesChanged += () => refreshes++;
        var field = window.StatusItems.Page;
        var previous = field.Previous!;
        field.Previous = previous with { EnabledWhen = () => { asked++; return previous.IsEnabled; } };
        Assert.NotEqual(0, asked);
        asked = 0;
        window.ActiveView.GoToPage(1);
        ViewFixture.Pump();
        Assert.Equal(2, field.Page);
        Assert.Equal((0, 0), (refreshes, asked));
        Assert.Null(window.MarksOf(tab));
    }

    // The frame of the first sharp page shows the page field as text in its own room: its box and its buttons are made after that page (the start time, M1.3.4).
    [AvaloniaFact]
    public async Task StartupCreatesNoPageFieldBoxBeforeTheFirstSharpPage()
    {
        // As at the start of the app: the file is on the command line.
        using var fixture = WindowFixture.Create(show: false, file: TestData.Pdf("pages-marked.pdf"));
        var window = fixture.Window;
        var field = window.StatusItems.Page;
        Assert.True(field.IsDeferred);
        (bool Shown, int Boxes, int Buttons)? atSharpPage = null;
        window.FirstSharpPageDrawn += _ => atSharpPage ??= (field.IsEffectivelyVisible, field.GetVisualDescendants().OfType<TextBox>().Count(), field.GetVisualDescendants().OfType<StatusItem>().Count());

        window.Show();
        await ViewFixture.WaitAsync(() => window.ActiveView is { FirstSharpPageShown: true } && atSharpPage is not null);
        Layout(window);

        Assert.Equal((true, 0, 0), atSharpPage);
        Assert.False(field.IsDeferred);
        Assert.Equal("1", Field(window).Text);
        Assert.Equal(2, field.GetVisualDescendants().OfType<StatusItem>().Count());
    }
}
