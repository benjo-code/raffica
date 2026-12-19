using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>The left column of Start: the locations, the folders of recent files, Settings and About (one Tab stop).</summary>
public partial class StartView
{
    private static readonly (StartPlaceKind Kind, string Icon)[] LocationKinds =
    [
        (StartPlaceKind.Documents, "Raffica.Icon.Folder"),
        (StartPlaceKind.Desktop, "Raffica.Icon.Monitor"),
        (StartPlaceKind.Downloads, "Raffica.Icon.Download"),
    ];

    private readonly Dictionary<StartPlaceKind, Button> _locationButtons = [];
    private Panel? _navList;
    private TextBlock? _locationsHeading;
    private StackPanel? _locations;
    private Control? _foldersRule;
    private TextBlock? _foldersHeading;
    private StackPanel? _folders;
    private StackPanel? _navEnd;

    // The places once they are known (null before), the resolution that runs and the location clicked before they were known.
    private IReadOnlyList<StartPlace>? _places;
    private Task? _placesTask;
    private StartPlaceKind? _pendingLocation;

    private void ApplyNavTemplate(TemplateAppliedEventArgs e)
    {
        if (_navList is not null)
        {
            _navList.KeyDown -= OnNavKeyDown;
        }

        _navList = e.NameScope.Find<Panel>("PART_NavList");
        _locationsHeading = e.NameScope.Find<TextBlock>("PART_LocationsHeading");
        _locations = e.NameScope.Find<StackPanel>("PART_Locations");
        _foldersRule = e.NameScope.Find<Control>("PART_FoldersRule");
        _foldersHeading = e.NameScope.Find<TextBlock>("PART_FoldersHeading");
        _folders = e.NameScope.Find<StackPanel>("PART_Folders");
        _navEnd = e.NameScope.Find<StackPanel>("PART_NavEnd");

        if (_navList is not null)
        {
            _navList.KeyDown += OnNavKeyDown;
        }

        if (_locationsHeading is not null)
        {
            _locationsHeading.Text = ShellStrings.StartLocations;
        }

        if (_foldersHeading is not null)
        {
            _foldersHeading.Text = ShellStrings.StartRecentFolders;
        }

        BuildLocations();
        if (_filesPart is not null)
        {
            RebuildFolders();
        }

        RebuildNavEnd();
    }

    // The three locations are on show from the start (they cost three buttons); once the places are known, one that does not resolve is left out.
    private void BuildLocations()
    {
        _locationButtons.Clear();
        if (_locations is null)
        {
            return;
        }

        _locations.Children.Clear();
        foreach (var (kind, icon) in LocationKinds)
        {
            var button = NavItem(icon, PlaceName(kind), count: null);
            button.Click += (_, _) => OnLocationClick(kind);
            _locationButtons[kind] = button;
            _locations.Children.Add(button);
        }

        ApplyPlacesToLocations();
    }

    private static string PlaceName(StartPlaceKind kind) => kind switch
    {
        StartPlaceKind.Documents => ShellStrings.StartDocuments,
        StartPlaceKind.Desktop => ShellStrings.StartDesktop,
        _ => ShellStrings.StartDownloads,
    };

    // An item of the left column: the 18 px icon in Text.Secondary, 10 px, the name and, for a folder, its count at the right.
    private static Button NavItem(string iconKey, string label, int? count)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
        grid.Children.Add(Icon(iconKey, "start-nav-icon"));
        var name = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        name.Classes.Add("start-nav-name");
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        if (count is { } n)
        {
            var figure = new TextBlock { Text = n.ToString(CultureInfo.InvariantCulture), VerticalAlignment = VerticalAlignment.Center };
            figure.Classes.Add("index-small");
            figure.Classes.Add("start-count");
            Grid.SetColumn(figure, 2);
            grid.Children.Add(figure);
        }

        var button = new Button { Content = grid };
        button.Classes.Add("start-nav-item");
        AutomationProperties.SetName(button, count is { } c ? $"{label} ({c.ToString(CultureInfo.InvariantCulture)})" : label);
        return button;
    }

    private void OnLocationClick(StartPlaceKind kind)
    {
        if (_places is null)
        {
            // The first click before the places are known asks for them; the folder opens once they are there.
            _pendingLocation = kind;
            ResolvePlaces();
            return;
        }

        RaiseLocation(kind);
    }

    private void RaiseLocation(StartPlaceKind kind)
    {
        if (_places?.FirstOrDefault(p => p.Kind == kind) is { } place)
        {
            OpenInRequested?.Invoke(place.Path);
        }
    }

    // Asks for the places once per view. A source that answers at once (a test, a cached answer) is applied before anything is drawn with it.
    private void ResolvePlaces()
    {
        if (_placesTask is not null || _places is not null)
        {
            return;
        }

        PlacesResolved = true;
        var source = Places ?? (TopLevel.GetTopLevel(this) is { } top ? new StoragePlaces(top) : null);
        if (source is null)
        {
            ApplyPlaces([]);
            return;
        }

        Task<IReadOnlyList<StartPlace>> task;
        try
        {
            task = source.ResolveAsync();
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or IOException or UnauthorizedAccessException
            or System.Runtime.InteropServices.ExternalException)
        {
            ApplyPlaces([]);
            return;
        }

        if (task.IsCompletedSuccessfully)
        {
            ApplyPlaces(task.Result);
            return;
        }

        _placesTask = AwaitPlacesAsync(task);
    }

    // Whatever the source throws (a platform error, any exception of a custom source) leaves the places out; the fault is observed here, so no task is left faulted and unobserved.
    private async Task AwaitPlacesAsync(Task<IReadOnlyList<StartPlace>> task)
    {
        await ((Task)task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        _ = task.Exception;
        _placesTask = null;
        ApplyPlaces(task.IsCompletedSuccessfully ? task.Result : []);
    }

    private void ApplyPlaces(IReadOnlyList<StartPlace> places)
    {
        _places = places;
        ApplyPlacesToLocations();
        if (_filesPart is not null && Recent is { Count: > 0 } && places.Count > 0)
        {
            // The folder text of the rows names the places now; away, the next show makes the rows.
            if (ReadyForFiles)
            {
                RebuildRows();
            }
            else
            {
                _filesDirty = true;
            }
        }

        if (_pendingLocation is { } pending)
        {
            _pendingLocation = null;

            // A click that waited for the places opens its folder only while Start is still on show: left or closed meanwhile, it is dropped.
            if (IsVisible && this.IsAttachedToVisualTree())
            {
                RaiseLocation(pending);
            }
        }
    }

    private void ApplyPlacesToLocations()
    {
        var any = false;
        foreach (var (kind, button) in _locationButtons)
        {
            var place = _places?.FirstOrDefault(p => p.Kind == kind);
            button.IsVisible = _places is null || place is not null;
            AutomationProperties.SetHelpText(button, place?.Path ?? string.Empty);
            any |= button.IsVisible;
        }

        if (_locationsHeading is not null)
        {
            _locationsHeading.IsVisible = any;
        }
    }

    // The folders of recent files with their counts; with none the heading and the rule above it go.
    private void RebuildFolders()
    {
        if (_folders is null)
        {
            return;
        }

        _folders.Children.Clear();
        var folders = Recent is { } recent ? StartFolders.Of(recent) : [];
        foreach (var folder in folders)
        {
            var button = NavItem("Raffica.Icon.Folder", folder.Name, folder.Count);
            AutomationProperties.SetHelpText(button, folder.Path);
            button.Click += (_, _) => OpenInRequested?.Invoke(folder.Path);
            _folders.Children.Add(button);
        }

        var shown = folders.Count > 0;
        _folders.IsVisible = shown;
        if (_foldersHeading is not null)
        {
            _foldersHeading.IsVisible = shown;
        }

        if (_foldersRule is not null)
        {
            _foldersRule.IsVisible = shown;
        }
    }

    // Settings and About at the bottom of the left column, labelled with the names of their commands.
    private void RebuildNavEnd()
    {
        if (_navEnd is null)
        {
            return;
        }

        _navEnd.Children.Clear();
        foreach (var command in new[] { SettingsCommand, AboutCommand })
        {
            if (command is null)
            {
                continue;
            }

            var button = NavItem(command.IconKey, command.Name, count: null);
            button.Tag = command;
            button.Click += (_, _) => Run(command);
            ApplyCommand(button, command);
            _navEnd.Children.Add(button);
        }
    }

    private void RefreshNavEnd()
    {
        foreach (var button in _navEnd?.Children.OfType<Button>() ?? [])
        {
            if (button.Tag is CommandDefinition command)
            {
                ApplyCommand(button, command);
            }
        }
    }

    // The items of the left column that take the keyboard, top to bottom.
    private List<Control> NavButtons() =>
        [.. new[] { _locations, _folders, _navEnd }
            .Where(panel => panel is { IsVisible: true })
            .SelectMany(panel => panel!.Children.OfType<Button>())
            .Where(b => b.IsVisible && b.IsEffectivelyEnabled)];

    // Up, Down, Home and End move between the items of the left column (one Tab stop); Enter and Space are the buttons' own.
    private void OnNavKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        var step = e.Key switch
        {
            Key.Up => -1,
            Key.Down => 1,
            Key.Home => int.MinValue,
            Key.End => int.MaxValue,
            _ => 0,
        };
        if (step != 0)
        {
            e.Handled = MoveFocus(NavButtons(), e.Source, step);
        }
    }
}
