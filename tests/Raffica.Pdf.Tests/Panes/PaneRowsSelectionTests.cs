using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Pdf.Panes;
using Raffica.Pdf.Tests.Viewing;
using Raffica.Shell;
using Raffica.Shell.Theming;
using Xunit;
using static Raffica.Pdf.Tests.Frame.PdfFrameHelpers;

namespace Raffica.Pdf.Tests.Panes;

/// <summary>The lists of the panes have the rows of the shell: the selected one is the tint with the accent text, without an edge, and its content does not move when it is selected.</summary>
public sealed class PaneRowsSelectionTests
{
    private static Color Resource(string key)
    {
        Assert.True(Application.Current!.TryGetResource(key, Application.Current.ActualThemeVariant, out var found), key);
        return ((ISolidColorBrush)found!).Color;
    }

    // The selected row is the tint edge to edge, and every text of it that is not a hint is the accent.
    private static void AssertRows(ListBox list, int index, params string[] inkClasses)
    {
        Assert.Contains("pane-rows", list.Classes);
        Assert.DoesNotContain("nav-list", list.Classes);
        list.SelectedIndex = index;
        ViewFixture.Pump();
        var row = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(index), exactMatch: false);
        var presenter = row.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");
        Assert.Equal(default, presenter.BorderThickness);
        Assert.Equal(Resource("Raffica.Brush.Tint"), ((ISolidColorBrush)presenter.Background!).Color);
        Assert.Equal(list.Bounds.Width, row.Bounds.Width, 0.5);
        foreach (var name in inkClasses)
        {
            var text = row.GetVisualDescendants().OfType<TextBlock>().First(t => name.Length == 0 || t.Classes.Contains(name));
            Assert.Equal(Resource("Raffica.Brush.Ink"), ((ISolidColorBrush)text.Foreground!).Color);
        }
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light, false)]
    [InlineData(ThemeMode.Dark, false)]
    [InlineData(ThemeMode.Dark, true)]
    public async Task TheSelectedRowIsTheTintWithTheAccentText(ThemeMode mode, bool highContrast)
    {
        using var fixture = WindowFixture.Create(height: 900);
        var window = fixture.Window;
        try
        {
            var tab = await fixture.OpenAsync("outline.pdf");
            await ViewFixture.WaitAsync(() => window.ViewOf(tab)!.FirstSharpPageShown);
            ShellTheme.Apply(Application.Current!, mode, AppInk.Pdf, highContrast);
            Layout(window);
            AssertRows(Assert.IsType<PagesPane>(window.NavigationPane.Content).List, 1, "thumbnail-number");

            window.ShowOutlinePane();
            var outline = Assert.IsType<OutlinePane>(window.NavigationPane.Content);
            await outline.LoadTask;
            Layout(window);
            AssertRows(outline.List, 1, "outline-title");

            var marked = await fixture.OpenAsync("annotations.pdf");
            await ViewFixture.WaitAsync(() => window.ViewOf(marked)!.FirstSharpPageShown);
            window.ToggleMarksPane();
            var marks = window.MarksOf(marked)!;
            await ViewFixture.WaitAsync(() => marks.Model.IsLoaded);
            Layout(window);
            AssertRows(marks.List, Enumerable.Range(0, marks.RowCount).First(i => marks.EntryAt(i) is not null), "");
        }
        finally
        {
            ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Pdf, forceHighContrast: false);
        }
    }
}
