using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Raffica.Gallery;
using Raffica.Gallery.FrameDemo;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>
/// The frame in German at the full width (1440 px, full ribbon) and at the compact width (1024 px, compact command bar): no ribbon
/// label, document tab or status item text may be clipped (design spec: the layout holds for the longest language, German).
/// </summary>
public sealed class GermanLayoutTests
{
    public static TheoryData<int, bool> Sizes => new() { { 1440, false }, { 1024, true } };

    public static TheoryData<int, bool, ThemeMode> SizesAndThemes
    {
        get
        {
            var data = new TheoryData<int, bool, ThemeMode>();
            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                data.Add(1440, false, mode);
                data.Add(1024, true, mode);
            }

            return data;
        }
    }

    // Shows the frame demo in a language and size; the previous cultures come back on dispose.
    private sealed class Demo : IDisposable
    {
        private readonly (CultureInfo Gallery, CultureInfo Shell) _previous = (GalleryStrings.Culture, ShellStrings.Culture);

        public Demo(string lang, int width, bool compact, ThemeMode mode)
        {
            GalleryStrings.Culture = ShellStrings.Culture = CultureInfo.GetCultureInfo(lang);
            ShellTheme.Apply(Application.Current!, mode, AppInk.Write, forceHighContrast: false);
            SettingsPath = Path.Combine(Path.GetTempPath(), "raffica-german-layout-" + Guid.NewGuid().ToString("N") + ".json");
            Window = new FrameDemoWindow(GalleryOptions.Parse(["--view", "frame", "--lang", lang, "--settings-file", SettingsPath]))
            {
                Width = width,
                Height = 700,
            };
            Window.SetCompact(compact);
            Window.Show();
            ControlHarness.Settle(Window);
        }

        public FrameDemoWindow Window { get; }

        private string SettingsPath { get; }

        public void Dispose()
        {
            Window.Close();
            GalleryStrings.Culture = _previous.Gallery;
            ShellStrings.Culture = _previous.Shell;
            File.Delete(SettingsPath);
        }
    }

    private static IEnumerable<string> ClippedOnEveryTab(FrameDemoWindow window)
    {
        foreach (var tab in window.Ribbon.Definition!.Tabs)
        {
            window.Ribbon.ActiveTab = tab;
            ControlHarness.Settle(window);
            foreach (var clipped in LabelFit.FindClipped(window))
            {
                yield return $"{tab.Name}: {clipped}";
            }
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(SizesAndThemes))]
    public void NoRibbonLabelIsClippedInGerman(int width, bool compact, ThemeMode mode)
    {
        using var demo = new Demo("de", width, compact, mode);

        var clipped = ClippedOnEveryTab(demo.Window).ToList();

        Assert.True(clipped.Count == 0, $"Clipped at {width} px (compact {compact}, {mode}):{Environment.NewLine}{string.Join(Environment.NewLine, clipped)}");
    }

    [AvaloniaTheory]
    [MemberData(nameof(Sizes))]
    public void EnglishFitsToo(int width, bool compact)
    {
        using var demo = new Demo("en", width, compact, ThemeMode.Light);

        var clipped = ClippedOnEveryTab(demo.Window).ToList();

        Assert.True(clipped.Count == 0, $"Clipped at {width} px (compact {compact}):{Environment.NewLine}{string.Join(Environment.NewLine, clipped)}");
    }

    [AvaloniaTheory]
    [MemberData(nameof(Sizes))]
    public void NoDocumentTabOrStatusItemIsClippedInGerman(int width, bool compact) => AssertTabsAndStatusFit("de", width, compact);

    [AvaloniaTheory]
    [MemberData(nameof(Sizes))]
    public void TabsAndStatusItemsFitInEnglishToo(int width, bool compact) => AssertTabsAndStatusFit("en", width, compact);

    // Start at the compact width in German: Open, the locations and folders, New and the file table show their text whole (file names, folders and folder names in the
    // left column trim by design).
    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void StartFitsAt1024InGerman(ThemeMode mode)
    {
        var previous = ShellStrings.Culture;
        try
        {
            ShellStrings.Culture = CultureInfo.GetCultureInfo("de");
            var now = DateTimeOffset.Now;
            var documents = Path.Combine(Path.GetTempPath(), "german-start", "Dokumente");
            var command = new CommandDefinition("open", ShellStrings.StartOpen, "Raffica.Icon.FolderOpen", "O", () => { }, Shortcut: "Ctrl+O");
            var view = new StartView
            {
                Places = new FixedPlaces(new StartPlace(StartPlaceKind.Documents, documents)),
                OpenCommand = command,
                Tiles = [new StartTile(ShellStrings.StartBlankDocument, command with { Id = "new", Shortcut = "Ctrl+N" })],
                SettingsCommand = command with { Id = "settings", Name = "Einstellungen", Shortcut = null },
                AboutCommand = command with { Id = "about", Name = "Über Raffica Write", Shortcut = null },
                Recent =
                [
                    new RecentFile("Quartalsbericht mit sehr langem Namen.docx", Path.Combine(documents, "Berichte", "2026"), now, Pinned: true),
                    new RecentFile("Brief.docx", documents, now.AddHours(-1)),
                    new RecentFile("Rechnung.pdf", Path.Combine(Path.GetTempPath(), "german-start", "Downloads"), now.AddDays(-40)),
                ],
            };
            var window = ControlHarness.Show(view, mode);
            window.Width = 1024;
            window.Height = 700;
            ControlHarness.Settle(window);

            // Names and folders (and the folder names of the left column) are meant to trim: they are checked as trimming text (an ellipsis, inside the window and
            // every clipping parent), every other text must show whole, and no two cells of a row overlap.
            var clipped = LabelFit.FindClipped(
                window,
                _ => false,
                trims: block => block.Classes.Contains("start-name") || block.Classes.Contains("start-folder") || block.Classes.Contains("start-nav-name"));
            clipped = [.. clipped, .. StartViewTests.RowCellProblems(view)];

            Assert.True(clipped.Count == 0, $"Clipped on Start ({mode}):{Environment.NewLine}{string.Join(Environment.NewLine, clipped)}");
            window.Close();
        }
        finally
        {
            ShellStrings.Culture = previous;
        }
    }

    private sealed class FixedPlaces(params StartPlace[] places) : IStartPlaces
    {
        public Task<IReadOnlyList<StartPlace>> ResolveAsync() => Task.FromResult<IReadOnlyList<StartPlace>>(places);
    }

    private static void AssertTabsAndStatusFit(string lang, int width, bool compact)
    {
        using var demo = new Demo(lang, width, compact, ThemeMode.Light);
        var status = demo.Window.Status;
        var texts = new List<string>();

        // The long items of a real document: the largest page, a three-digit page count with a page size and a language, together
        // with the F6 text (which takes what the items leave over).
        status.Leading.Clear();
        var page = new StatusItem { Text = lang == "de" ? "Seite 1000 von 1000" : "Page 1000 of 1000" };
        var count = new StatusItem { Text = lang == "de" ? "128 Seiten · 210 × 297 mm" : "128 pages · 210 × 297 mm" };
        status.Leading.AddRange([page, count]);
        status.Trailing.Add(new StatusItem { Text = lang == "de" ? "Englisch (US)" : "German (DE)" });
        status.FocusPane = ShellStrings.FocusPane(ShellStrings.PaneComments);
        ControlHarness.Settle(demo.Window);
        texts.AddRange(LabelFit.FindClipped(demo.Window));

        // The Alt hint takes the slot of the F6 text; at the minimum width it is checked with ordinary page and count texts (the
        // longest ones plus the language leave it less than its text).
        page.Text = lang == "de" ? "Seite 3 von 12" : "Page 3 of 12";
        count.Text = lang == "de" ? "12 Seiten" : "12 pages";
        status.Hint = ShellStrings.FieldCodeHint;
        ControlHarness.Settle(demo.Window);
        texts.AddRange(LabelFit.FindClipped(demo.Window));

        // A document tab with the longest sample name and a new, numbered one.
        demo.Window.Tabs.Items.Add(new Raffica.Shell.Frame.DocumentTab(GalleryStrings.DocTabNew(12)));
        ControlHarness.Settle(demo.Window);
        texts.AddRange(LabelFit.FindClipped(demo.Window));

        Assert.True(texts.Count == 0, $"Clipped at {width} px ({lang}):{Environment.NewLine}{string.Join(Environment.NewLine, texts.Distinct())}");
    }

    [Fact]
    public void TheGermanDemoNamesAreRealGermanAndAsLongAsTheSpecShows()
    {
        var previous = (GalleryStrings.Culture, ShellStrings.Culture);
        try
        {
            GalleryStrings.Culture = ShellStrings.Culture = CultureInfo.GetCultureInfo("en");
            var english = (GalleryStrings.CmdApply, GalleryStrings.CmdCompact, GalleryStrings.CmdCut);
            GalleryStrings.Culture = ShellStrings.Culture = CultureInfo.GetCultureInfo("de");

            Assert.True(GalleryStrings.CmdApply.Length >= "Endgültig anwenden".Length);
            Assert.True(GalleryStrings.CmdCompact.Length >= "Kompakte Befehlsleiste".Length);
            Assert.Equal("Ausschneiden", GalleryStrings.CmdCut.Length >= 8 ? GalleryStrings.CmdCut : null);
            Assert.NotEqual(english.CmdApply, GalleryStrings.CmdApply);
            Assert.NotEqual(english.CmdCompact, GalleryStrings.CmdCompact);
            Assert.Equal("Start", GalleryStrings.TabHome);
        }
        finally
        {
            (GalleryStrings.Culture, ShellStrings.Culture) = previous;
        }
    }
}
