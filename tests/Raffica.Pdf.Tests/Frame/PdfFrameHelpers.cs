using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Pdf.Documents;
using Raffica.Pdf.Tests.Viewing;
using Raffica.Shell;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Theming;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Pdf.Tests.Frame;

/// <summary>What the frame tests of the PDF window share: copies of a test file, the chips, the badges, a click, a key and the language of a test.</summary>
internal static class PdfFrameHelpers
{
    /// <summary>The chip of a document in the title bar.</summary>
    public static DocumentTabItem ChipOf(PdfWindow window, PdfTab tab) =>
        window.Bar.Tabs.GetVisualDescendants().OfType<DocumentTabItem>().Single(c => ReferenceEquals(c.Model, tab.Tab));

    /// <summary>The text of the field-code badge on <paramref name="target"/>, or null when it has none.</summary>
    public static string? BadgeOn(Control target) =>
        AdornerLayer.GetAdornerLayer(target)?.Children.OfType<FieldCodeBadge>().Where(b => ReferenceEquals(AdornerLayer.GetAdornedElement(b), target)).Select(b => b.Text).SingleOrDefault();

    public static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ViewFixture.Pump();
    }

    /// <summary>The centre of <paramref name="control"/> in window coordinates.</summary>
    public static Point CentreOf(PdfWindow window, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    /// <summary>A left click of the pointer in the middle of <paramref name="control"/>, which must be what the pointer finds there.</summary>
    public static void PointerClick(PdfWindow window, Control control)
    {
        // Without the tints of the app a pressed button has no fill, and the pointer would find nothing where it is released.
        if (!window.TryFindResource("Raffica.Brush.Tint.Strong", window.ActualThemeVariant, out _))
        {
            ShellTheme.Apply(Application.Current!, ThemeMode.System, AppInk.Pdf, null);
        }

        SettleFrame(window);
        var at = CentreOf(window, control);
        var hit = window.InputHitTest(at) as Visual;
        Assert.True(hit is not null && (ReferenceEquals(hit, control) || control.IsVisualAncestorOf(hit)), $"the pointer finds {hit} in place of {control}");
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Layout(window);
    }

    public static void Layout(PdfWindow window)
    {
        ViewFixture.Pump();
        window.UpdateLayout();
        ViewFixture.Pump();
        window.UpdateLayout();
    }

    /// <summary>
    /// Settles the layout and renders it, for the pointer, which meets the rendered scene and not the layout. The compositor has one commit in flight, so the first tick may still render an
    /// earlier layout and the second one renders this one.
    /// </summary>
    public static void SettleFrame(PdfWindow window)
    {
        Layout(window);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Layout(window);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    /// <summary>The command with an id, as the ribbon, the side indexes and the status bar share it.</summary>
    public static CommandDefinition Command(PdfWindow window, string id) => window.CommandOf(id) ?? throw new InvalidOperationException(id + " is no command");

    /// <summary>The side tab of a command, on either side.</summary>
    public static SideTab TabOf(PdfWindow window, string id) =>
        window.LeftIndex.GetVisualDescendants().Concat(window.RightIndex.GetVisualDescendants()).OfType<SideTab>().Single(t => ReferenceEquals(t.Definition.Command, Command(window, id)));

    public static void ClickTab(PdfWindow window, string id) => PointerClick(window, TabOf(window, id));

    public static Button CloseButton(Pane pane) => pane.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Close");

    /// <summary>Waits until the page of the active document has the keyboard.</summary>
    public static Task PageHasFocusAsync(PdfWindow window) => ViewFixture.WaitAsync(() => window.ActiveView is { IsFocused: true });

    /// <summary>A click on the chip of <paramref name="tab"/> with the mouse, as a user does.</summary>
    public static void ClickChip(PdfWindow window, PdfTab tab)
    {
        PdfRibbonLayoutTests.Layout(window);
        var at = CentreOf(window, ChipOf(window, tab));
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        ViewFixture.Pump();
    }

    public static void PressKey(PdfWindow window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        ViewFixture.Pump();
    }

    /// <summary>The "+" at the end of the chips.</summary>
    public static Button Plus(PdfWindow window) => window.Bar.Tabs.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_New");

    /// <summary>Runs <paramref name="body"/> with the UI language <paramref name="language"/> and puts the language back afterwards.</summary>
    public static async Task InLanguageAsync(string language, Func<Task> body)
    {
        var shell = ShellStrings.Culture;
        var pdf = PdfStrings.Culture;
        var culture = CultureInfo.GetCultureInfo(language);
        ShellStrings.Culture = culture;
        PdfStrings.Culture = culture;
        try
        {
            await body();
        }
        finally
        {
            ShellStrings.Culture = shell;
            PdfStrings.Culture = pdf;
        }
    }

    /// <summary>A copy of a test file in the settings folder of the fixture, under <paramref name="name"/> (the files of the repo are never opened for writing).</summary>
    public static string Copy(WindowFixture fixture, string name, string file = "pages-marked.pdf")
    {
        var path = Path.Combine(fixture.Folder, name);
        File.Copy(TestData.Pdf(file), path, overwrite: true);
        return path;
    }

    /// <summary>Opens copies of a test file under the given names, in order (the last one is active), and waits until its first page is sharp and its view has the focus.</summary>
    public static async Task<List<PdfTab>> OpenCopiesAsync(WindowFixture fixture, params string[] names)
    {
        var window = fixture.Window;
        var tabs = new List<PdfTab>();
        foreach (var name in names)
        {
            tabs.Add(await window.Flow.OpenAsync(Copy(fixture, name)) ?? throw new InvalidOperationException(name + " did not open"));
            ViewFixture.Pump();
        }

        await ViewFixture.WaitAsync(() => window.ActiveView is { FirstSharpPageShown: true, IsFocused: true });
        return tabs;
    }
}
