using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Tests.Support;
using Raffica.Shell.Controls;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Accessibility;

/// <summary>Every control a person can operate has a name a screen reader can say, and no two of one row have the same.</summary>
public sealed class AutomationNameTests
{
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task EveryControlHasAnAutomationName(string language)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        fixture.SeedRecent(fixture.NewFile("a.xlsx"), fixture.NewFile("b.csv"));
        var window = await fixture.ShowWithAsync(fixture.NewFile("c.xlsx"));
        window.ShowStart();
        Layout(window);
        await WaitAsync(() => window.Start.RowBuildCount > 0);
        var problems = new List<string>();
        Check("Start", window);

        window.HideStart();
        Layout(window);

        // The cells, their two bars, and below them a tab with the two buttons that scroll the tabs and the one that adds a sheet.
        var page = window.Workspace.Active!.View;
        Assert.Equal(9, page.GetVisualDescendants().OfType<Control>().Count(IsOperated));
        foreach (var tab in window.Ribbon.Definition!.Tabs)
        {
            window.Ribbon.ActiveTab = tab;
            Layout(window);
            Check(tab.Name, window);
        }

        foreach (var card in new[] { SheetsCommandIds.Settings, SheetsCommandIds.About })
        {
            window.RunCommand(card);
            Check(card, Card(window));
            window.Host.Close();
            Pump();
        }

        // The bar of a text file, and the one that says what is not shown.
        var rightToLeft = new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>", before: "<sheetViews><sheetView rightToLeft=\"1\" workbookViewId=\"0\"/></sheetViews>");
        foreach (var (file, lists) in new[] { (fixture.NewFile("d.csv"), 3), (fixture.NewFile("e.xlsx", rightToLeft.Build()), 0) })
        {
            await window.OpenFilesAsync([file]);
            Layout(window);
            window.CaptureRenderedFrame()?.Dispose();
            var bars = window.Workspace.Active!.View;
            await WaitAsync(() => (bars.GetVisualDescendants().OfType<SelectBox>().Count(), bars.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("icon"))) == (lists, 1));
            Check(Path.GetExtension(file), window);
        }

        Assert.Empty(problems);

        void Check(string where, Control root)
        {
            var (found, count) = Problems(root);
            problems.AddRange(found.Select(p => $"{where}: {p}"));
            Assert.True(count > 3, $"{where}: the walk found {count} controls");
        }
    }

    [AvaloniaFact]
    public void AnIconWithoutANameAndTwoEqualNamesInARowAreFound()
    {
        var row = new StackPanel { Children = { new Button { Content = new StrokeIcon { Size = 16 } }, new Button { Content = "Close" }, new Button { Content = "Close" } } };
        var window = new Window { Content = row };
        window.Show();
        Assert.Equal(2, Problems(window).Found.Count);
        window.Close();
    }

    private static (List<string> Found, int Count) Problems(Control root)
    {
        var controls = root.GetVisualDescendants().OfType<Control>().Concat(root.GetLogicalDescendants().OfType<Control>()).Where(IsOperated).Distinct().ToList();
        var found = controls.Where(c => NameOf(c) is null).Select(c => $"{c.GetType().Name} '{c.Name}' has no name").ToList();
        found.AddRange(controls
            .Where(c => c is not ListBoxItem && NameOf(c) is not null)
            .GroupBy(c => (Parent: c.GetVisualParent(), Name: NameOf(c)))
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Count()} controls of {g.Key.Parent?.GetType().Name} are called '{g.Key.Name}'"));
        return (found, controls.Count);
    }

    // A peer without a name of its own falls back to ToString() of the content, which for an icon is its type: that is no name.
    private static string? NameOf(Control control)
    {
        var content = (control as ContentControl)?.Content;
        var name = AutomationProperties.GetName(control) is { Length: > 0 } own ? own
            : AutomationProperties.GetLabeledBy(control) is TextBlock { Text.Length: > 0 } label ? label.Text
            : ControlAutomationPeer.CreatePeerForElement(control).GetName() is { } peer && (content is null or string || peer != content.ToString()) ? peer
            : null;
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    // The line buttons in a scroll bar are parts of the bar, and the bars of a scroll viewer are parts of that.
    private static bool IsOperated(Control c) =>
        c is Button or TextBox or ComboBox or MenuItem or ListBoxItem or TabItem or ScrollBar or GridView
        && !(c is RepeatButton && c.FindAncestorOfType<RangeBase>() is not null) && !(c is ScrollBar && c.TemplatedParent is ScrollViewer);
}
