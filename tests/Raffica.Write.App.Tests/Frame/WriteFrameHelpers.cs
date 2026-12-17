using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Write;
using Raffica.Write.Documents;
using Xunit;

namespace Raffica.WriteApp.Tests.Frame;

/// <summary>What the frame tests of the Write window share: the chips, the badges, a click and the language of a test.</summary>
internal static class WriteFrameHelpers
{
    /// <summary>The chip of a document in the title bar.</summary>
    public static DocumentTabItem ChipOf(WriteWindow window, WriteTab tab) =>
        window.Bar.Tabs.GetVisualDescendants().OfType<DocumentTabItem>().Single(c => ReferenceEquals(c.Model, tab.Tab));

    /// <summary>The text of the field-code badge on <paramref name="target"/>, or null when it has none.</summary>
    public static string? BadgeOn(Control target) =>
        AdornerLayer.GetAdornerLayer(target)?.Children.OfType<FieldCodeBadge>().Where(b => ReferenceEquals(AdornerLayer.GetAdornedElement(b), target)).Select(b => b.Text).SingleOrDefault();

    public static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WindowFixture.Pump();
    }

    /// <summary>A left click of the pointer in the middle of <paramref name="control"/>, which must be what the pointer finds there.</summary>
    public static void PointerClick(WriteWindow window, Control control)
    {
        SettleFrame(window);
        var at = CentreOf(window, control);
        var hit = window.InputHitTest(at) as Visual;
        Assert.True(hit is not null && (ReferenceEquals(hit, control) || control.IsVisualAncestorOf(hit)), $"the pointer finds {hit} in place of {control}");
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Layout(window);
    }

    /// <summary>The centre of <paramref name="control"/> in window coordinates.</summary>
    public static Point CentreOf(WriteWindow window, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    public static void Layout(WriteWindow window)
    {
        WindowFixture.Pump();
        window.UpdateLayout();
        WindowFixture.Pump();
        window.UpdateLayout();
    }

    /// <summary>
    /// Settles the layout and renders it, for the pointer, which meets the rendered scene and not the layout. The compositor has one commit in flight, so the first tick may still render an
    /// earlier layout and the second one renders this one.
    /// </summary>
    public static void SettleFrame(WriteWindow window)
    {
        Layout(window);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Layout(window);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    /// <summary>Runs <paramref name="body"/> with the UI language <paramref name="language"/> and puts the language back afterwards.</summary>
    public static async Task InLanguageAsync(string language, Func<Task> body)
    {
        var shell = ShellStrings.Culture;
        var write = WriteStrings.Culture;
        var culture = CultureInfo.GetCultureInfo(language);
        ShellStrings.Culture = culture;
        WriteStrings.Culture = culture;
        try
        {
            await body();
        }
        finally
        {
            ShellStrings.Culture = shell;
            WriteStrings.Culture = write;
        }
    }

    /// <summary>Opens copies of the small corpus file under the given names, in order (the last one is active).</summary>
    public static async Task<List<WriteTab>> OpenCopiesAsync(WindowFixture fixture, WriteWindow window, params string[] names)
    {
        var tabs = new List<WriteTab>();
        foreach (var name in names)
        {
            tabs.Add(Assert.IsType<Opened>(await window.Flow.OpenAsync(fixture.Copy(WindowFixture.Poi, name))).Tab);
        }

        WindowFixture.Pump();

        // The page of the last one takes the focus a few turns later (FocusActiveView, which tries again every 50 ms up to six times while the page is not
        // shown yet); a test that moves the focus elsewhere does so after the last of those tries.
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsFocused: true });
        await Task.Delay(350);
        WindowFixture.Pump();
        return tabs;
    }
}
