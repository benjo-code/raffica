using System.Globalization;
using Avalonia;
using Raffica.Shell.Frame;

namespace Raffica.Gallery.FrameDemo;

/// <summary>
/// The status bar of the frame demo, filled as Write's is: the page, the word count and the language as items that run a command, a view switch of
/// two buttons, and the zoom cluster whose value opens a menu of Actual size, Fit width and Fit page. The page item runs the command given to it (the
/// demo gives it the outline pane command, whose on state only the pane's tab shows); every other command reports "Ran: name" through <c>ran</c>, the switch and the zoom menu act on the bar.
/// </summary>
internal sealed class DemoStatus
{
    private const double FitWidthZoom = 118;
    private const double FitPageZoom = 72;

    private string _view = "page";
    private string _zoomMode = "actual";

    public DemoStatus(Action<string> ran, CommandDefinition page)
    {
        Bar = new StatusBar { ZoomText = GalleryStrings.StatusZoom };
        Bar.ZoomChanged += (_, zoom) =>
        {
            _zoomMode = "free";
            Bar.ZoomText = Percent(zoom);
        };

        CommandDefinition Plain(string id, string name, string icon) => new(id, name, "Raffica.Icon." + icon, "0", () => ran(name));
        var words = Plain("status.words", GalleryStrings.CmdWordCount, "Info");
        var language = Plain("status.language", GalleryStrings.StatusLanguageName, "Languages");
        var spelling = Plain("status.spelling", GalleryStrings.CmdSpelling, "SpellCheck");

        Bar.Leading.Add(new StatusItem { Text = GalleryStrings.StatusPosition, FigureMinWidth = 78, Command = page });
        Bar.Leading.Add(new StatusItem { Text = GalleryStrings.StatusCount, Command = words });
        Bar.Leading.Add(new StatusItem { Text = GalleryStrings.StatusLanguage, Command = language });
        Bar.Leading.Add(new StatusItem { Text = GalleryStrings.CmdSpelling, IconKey = spelling.IconKey, Command = spelling });

        Bar.Trailing.Add(Switch("view.page", GalleryStrings.StatusViewPage, "File", "page"));
        Bar.Trailing.Add(Switch("view.writing", GalleryStrings.StatusViewWriting, "AlignLeft", "writing"));

        Bar.ZoomCommands =
        [
            Zoom("view.actualSize", GalleryStrings.StatusActualSize, "Maximize", "actual", 100),
            Zoom("view.fitWidth", GalleryStrings.StatusFitWidth, "MoveHorizontal", "width", FitWidthZoom),
            Zoom("view.fitPage", GalleryStrings.CmdFitPage, "File", "page", FitPageZoom),
        ];
    }

    /// <summary>The bar.</summary>
    public StatusBar Bar { get; }

    private static string Percent(double zoom) => string.Create(CultureInfo.InvariantCulture, $"{zoom:0}%");

    private StatusItem Switch(string id, string name, string icon, string view)
    {
        var command = new CommandDefinition(id, name, "Raffica.Icon." + icon, "0", () =>
        {
            _view = view;
            Bar.RefreshStates();
        }, CheckedWhen: () => _view == view);
        var item = new StatusItem { IconKey = command.IconKey, Command = command };
        item.Classes.Add("switch");
        return item;
    }

    private CommandDefinition Zoom(string id, string name, string icon, string mode, double zoom) =>
        new(id, name, "Raffica.Icon." + icon, "0", () =>
        {
            _zoomMode = mode;
            Bar.Zoom = zoom;
            Bar.ZoomText = Percent(zoom);
        }, CheckedWhen: () => _zoomMode == mode);
}
