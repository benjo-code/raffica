using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Bars;

// The box for another name of a sheet. It stands over the tab and not in it: the tabs are made anew and used for other sheets, and the box stays what it is. Enter takes the name and Esc
// gives it up; whoever goes elsewhere in the window takes it too, as he ends an entry. In another program he may only look something up, so the box waits for him.
internal sealed partial class SheetTabStrip
{
    // More than any sheet of Excel has. A file of another program can have a name of any length.
    private const int MaxShownName = 300;

    private SheetNameBox? _nameBox;
    private TopLevel? _boxWindow;

    /// <summary>A sheet gets another name. The box is closed by then.</summary>
    public event Action<SheetId, string>? RenameRequested;

    /// <summary>The box had the keyboard and is about to go, so the cells get it. True when the user gave the name up.</summary>
    public event Action<bool>? RenameEnding;

    /// <summary>The box was opened or closed.</summary>
    public event Action? RenameChanged;

    /// <summary>A name was refused, and the user is to hear why.</summary>
    public event Action<string>? NameRefused;

    /// <summary>Why a sheet cannot have a name, null when it can.</summary>
    public Func<SheetId, string, string?>? ReasonAgainst { get; set; }

    /// <summary>The box for a name, null while there is none.</summary>
    internal TextBox? NameBox => _nameBox;

    /// <summary>Opens the box for the name of a sheet on its tab, which comes into view. Nothing happens for a sheet without a tab.</summary>
    /// <param name="name">What stands in it, null for the name that the sheet has.</param>
    public void BeginRename(SheetId sheet, string? name = null) => Dispatcher.Post(
        () =>
        {
            // After the layout: behind Start the strip has none yet.
            if (!this.IsAttachedToVisualTree() || _tabs.FindIndex(tab => tab.Sheet == sheet) is not (>= 0 and var at) || (_nameBox is not null && !TryEndRename()))
            {
                return;
            }

            _drag?.Cancel();
            List.ScrollIntoView(at);
            OpenBox(_sheets!.Single(each => each.Id == sheet), name);
        },
        DispatcherPriority.Loaded);

    /// <summary>Takes the name that is being typed, as Enter does. False when it is refused: the box stays, and it is said why.</summary>
    public bool TryEndRename()
    {
        if (_nameBox is not { } box)
        {
            return true;
        }

        if (ReasonOfName(box) is { } reason)
        {
            box.Focus();
            box.SelectAll();
            NameRefused?.Invoke(reason);
            return false;
        }

        Close(box, isGivenUp: false);
        Request(box);
        return true;
    }

    /// <summary>The user goes elsewhere. The name is taken, and one that is refused is dropped, which is said.</summary>
    public void LeaveRename()
    {
        if (_nameBox is { } box)
        {
            Close(box, isGivenUp: false);
            if (ReasonOfName(box) is { } reason)
            {
                // Behind what the user does, which takes away what was said before.
                Dispatcher.Post(() => NameRefused?.Invoke(reason), DispatcherPriority.Background);
                return;
            }

            Request(box);
        }
    }

    private string? ReasonOfName(SheetNameBox box) => box.IsSame ? null : ReasonAgainst?.Invoke(box.Sheet, box.Typed);

    private void Request(SheetNameBox box)
    {
        if (!box.IsSame)
        {
            RenameRequested?.Invoke(box.Sheet, box.Typed);
        }
    }

    private void OpenBox(SheetEntry sheet, string? name)
    {
        var box = new SheetNameBox(sheet.Id, _active, CellContent.Cut(sheet.Name, MaxShownName), name);
        box.Ended += isTaken =>
        {
            if (isTaken)
            {
                TryEndRename();
            }
            else
            {
                Close(box, isGivenUp: true);
            }
        };
        box.Left += () =>
        {
            if (_nameBox == box)
            {
                LeaveRename();
            }
        };
        _nameBox = box;
        PlaceBox();
        _parts.Children.Add(box);
        List.LayoutUpdated += OnTabsLaidOut;
        _boxWindow = TopLevel.GetTopLevel(this);
        _boxWindow?.AddHandler(GotFocusEvent, OnFocusMoved, RoutingStrategies.Bubble, handledEventsToo: true);

        box.Focus();
        box.SelectAll();
        RenameChanged?.Invoke();
    }

    // The keyboard goes first: a box that goes while it has it would lose it to nobody.
    private void Close(SheetNameBox box, bool isGivenUp)
    {
        _nameBox = null;
        List.LayoutUpdated -= OnTabsLaidOut;
        _boxWindow?.RemoveHandler(GotFocusEvent, OnFocusMoved);

        // While the window is in the background nobody has it, and it would come back to nobody.
        if (box.IsFocused || _boxWindow?.FocusManager?.GetFocusedElement() is null)
        {
            RenameEnding?.Invoke(isGivenUp);
        }

        _boxWindow = null;
        _parts.Children.Remove(box);
        RenameChanged?.Invoke();
    }

    // The sheets are others, or another one is on screen: the box goes with its sheet, and nobody goes to another one without leaving it.
    private void FollowSheets()
    {
        if (_nameBox is not { } box)
        {
            return;
        }

        if (!_tabs.Exists(tab => tab.Sheet == box.Sheet))
        {
            Close(box, isGivenUp: false);
        }
        else if (box.Active != _active)
        {
            // Behind whatever shows the other sheet now.
            Dispatcher.Post(box.Leave);
        }
    }

    // The box tells it itself, but not when something gets the keyboard that nobody had.
    private void OnFocusMoved(object? sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, _nameBox))
        {
            _nameBox?.Leave();
        }
    }

    private void OnTabsLaidOut(object? sender, EventArgs e) => PlaceBox();

    // Over its tab and as wide, or as wide as the name needs, but always inside the strip. A tab that was scrolled far away does not exist, and the box waits where it was.
    private void PlaceBox()
    {
        if (_nameBox is not { } box)
        {
            return;
        }

        var (room, start) = (List.Bounds.Width, List.TranslatePoint(default, _parts)?.X ?? 0);
        var tab = List.ContainerFromIndex(_tabs.FindIndex(each => each.Sheet == box.Sheet));
        box.MaxWidth = room;
        if (tab is not null)
        {
            box.MinWidth = Math.Min(tab.Bounds.Width, room);
            box.Place = tab.TranslatePoint(default, List)?.X ?? 0;
        }

        box.Margin = new Thickness(start + Math.Clamp(box.Place, 0, Math.Max(room - Math.Max(box.Bounds.Width, box.MinWidth), 0)), 0, 0, 0);
    }

    /// <summary>The box for the name of one sheet.</summary>
    private sealed class SheetNameBox : TextBox
    {
        private readonly string _old;

        /// <param name="active">The sheet on screen.</param>
        /// <param name="old">The name of the sheet as it is shown.</param>
        /// <param name="typed">What stands in the box, null for the name of the sheet.</param>
        public SheetNameBox(SheetId sheet, SheetId active, string old, string? typed)
        {
            (Sheet, Active, _old) = (sheet, active, old);

            // The text stands where that of the tab does.
            (FontSize, FontWeight, Height, MinHeight, Padding) = (14, FontWeight.Medium, 27, 0, new Thickness(14, 0));
            (HorizontalAlignment, VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
            Bind(FontFamilyProperty, this.GetResourceObservable("Raffica.Font.Index"));
            AutomationProperties.SetName(this, SheetsStrings.SheetNameBoxName);
            (Text, ClearSelectionOnLostFocus) = (typed ?? old, false);
        }

        /// <summary>The user is done: true for Enter, false for Esc.</summary>
        public event Action<bool>? Ended;

        /// <summary>The user went elsewhere.</summary>
        public event Action? Left;

        public SheetId Sheet { get; }

        public string Typed => Text ?? string.Empty;

        /// <summary>Whether the sheet has the name already.</summary>
        public bool IsSame => Typed == _old;

        /// <summary>The sheet that was on screen when the box was opened.</summary>
        public SheetId Active { get; }

        /// <summary>Where the tab begins in the list.</summary>
        public double Place { get; set; }

        protected override Type StyleKeyOverride => typeof(TextBox);

        /// <summary>The user went elsewhere, unless it is to the menu of this box.</summary>
        public void Leave()
        {
            if (ContextFlyout is not { IsOpen: true } menu)
            {
                Left?.Invoke();
                return;
            }

            menu.Closed -= OnMenuClosed;
            menu.Closed += OnMenuClosed;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e is { Handled: false, KeyModifiers: KeyModifiers.None, Key: Key.Enter or Key.Escape })
            {
                e.Handled = true;
                Ended?.Invoke(e.Key == Key.Enter);
                return;
            }

            base.OnKeyDown(e);
        }

        protected override void OnLostFocus(FocusChangedEventArgs e)
        {
            base.OnLostFocus(e);

            // To nobody it goes when the window does, which gives it back.
            if (e.NewFocusedElement is not null)
            {
                Leave();
            }
        }

        // The menu is the same one for every box. Whoever closed it is back in the text a moment later, or somewhere else.
        private void OnMenuClosed(object? sender, EventArgs e)
        {
            ((Avalonia.Controls.Primitives.FlyoutBase)sender!).Closed -= OnMenuClosed;
            Dispatcher.Post(
                () =>
                {
                    if (TopLevel.GetTopLevel(this)?.FocusManager is not { } focus)
                    {
                        return;
                    }

                    if (focus.GetFocusedElement() is null)
                    {
                        Focus();
                    }
                    else if (!IsFocused)
                    {
                        Left?.Invoke();
                    }
                },
                DispatcherPriority.Background);
        }
    }
}
