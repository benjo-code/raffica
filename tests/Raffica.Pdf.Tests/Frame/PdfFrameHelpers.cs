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
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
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
