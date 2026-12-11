using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>
/// An open document in the title bar. Two tabs are the same only if they are the same instance, so two untitled documents stay apart
/// (this holds although <see cref="IsDirty"/> can change). <see cref="IsDirty"/> says the document has unsaved changes; <see cref="Title"/> and
/// <see cref="Path"/> change when the document is saved under another name.
/// </summary>
public sealed record DocumentTab : INotifyPropertyChanged
{
    public DocumentTab(string title, string? path = null)
    {
        Title = title;
        Path = path;
    }

    /// <summary>Raised when <see cref="IsDirty"/>, <see cref="Title"/> or <see cref="Path"/> changes.</summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The name shown on the tab.</summary>
    public string Title
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
            }
        }
    }

    /// <summary>The full path shown as the tooltip, or null.</summary>
    public string? Path
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Path)));
            }
        }
    }

    /// <summary>Whether the document has unsaved changes; the tab then shows a mark before its close button.</summary>
    public bool IsDirty
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDirty)));
            }
        }
    }

    public bool Equals(DocumentTab? other) => ReferenceEquals(this, other);

    public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);
}

/// <summary>Shortens a text in the middle ("Quarterly-plan...v12.docx") so that both the start and the end of a file name stay readable.</summary>
public static class MiddleEllipsis
{
    private const string Ellipsis = "…";

    /// <summary>The text itself if <paramref name="measure"/> says it fits in <paramref name="maxWidth"/>, otherwise the longest start + ellipsis + end that does (just the ellipsis when nothing else fits).</summary>
    public static string Fit(string text, double maxWidth, Func<string, double> measure)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(measure);
        if (text.Length == 0 || measure(text) <= maxWidth)
        {
            return text;
        }

        // The number of kept characters: the start takes the extra one of an odd count.
        string Candidate(int kept) => text[..((kept + 1) / 2)] + Ellipsis + text[^(kept / 2)..];

        var low = 0;
        var high = text.Length - 1;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (measure(Candidate(mid)) <= maxWidth)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        return Candidate(low);
    }

    /// <summary>The fewest characters of the name that stay visible beside an extension; with less room the extension goes first.</summary>
    public const int MinKeptWithExtension = 8;

    /// <summary>
    /// A file name that does not fit: the name is shortened in the middle before its extension (<c>Quarterly-pl…v12.pdf</c>), and the extension stays only while at least
    /// <see cref="MinKeptWithExtension"/> characters of the name stay beside it; with less room the extension is dropped and the name alone takes the room
    /// (<c>Quarte…L-v12</c>), because the start and the end of the name say more than ".pdf". The extension is the last dot with one to five letters or digits after it
    /// (not a leading dot, no space); a text without one is shortened in the middle as a whole.
    /// </summary>
    public static string FitFileName(string text, double maxWidth, Func<string, double> measure)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(measure);
        if (text.Length == 0 || measure(text) <= maxWidth)
        {
            return text;
        }

        var dot = text.LastIndexOf('.');
        var extension = dot > 0 && IsExtension(text.AsSpan(dot + 1)) ? text[dot..] : string.Empty;
        var name = text[..(text.Length - extension.Length)];
        if (extension.Length > 0)
        {
            var shortened = Fit(name, maxWidth - measure(extension), measure);
            if (shortened.Length - 1 >= MinKeptWithExtension && measure(shortened + extension) <= maxWidth)
            {
                return shortened + extension;
            }
        }

        return Fit(name, maxWidth, measure);
    }

    private static bool IsExtension(ReadOnlySpan<char> text)
    {
        if (text.Length is 0 or > 5)
        {
            return false;
        }

        foreach (var c in text)
        {
            if (!char.IsLetterOrDigit(c))
            {
                return false;
            }
        }

        return true;
    }
}


/// <summary>A single-line file name that is shortened before its extension when it does not fit (<see cref="MiddleEllipsis.FitFileName"/>). <see cref="DisplayText"/> is what is drawn.</summary>
public sealed class MiddleTrimTextBlock : Control
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<MiddleTrimTextBlock, string?>(nameof(Text));

    private string _display = string.Empty;

    static MiddleTrimTextBlock()
    {
        AffectsMeasure<MiddleTrimTextBlock>(TextProperty, TextElement.FontSizeProperty, TextElement.FontFamilyProperty, TextElement.FontWeightProperty);
        AffectsRender<MiddleTrimTextBlock>(TextProperty, TextElement.ForegroundProperty);
    }

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>The text as drawn: <see cref="Text"/>, or its middle-shortened form after layout.</summary>
    public string DisplayText => _display;

    protected override Size MeasureOverride(Size availableSize)
    {
        var text = Text ?? string.Empty;
        var full = Format(text);
        _display = text;
        return new Size(Math.Min(full.WidthIncludingTrailingWhitespace, availableSize.Width), full.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var display = MiddleEllipsis.FitFileName(Text ?? string.Empty, finalSize.Width, s => Format(s).WidthIncludingTrailingWhitespace);
        if (display != _display)
        {
            _display = display;
            InvalidateVisual();
        }

        return finalSize;
    }

    public override void Render(DrawingContext context)
    {
        var formatted = Format(_display);
        context.DrawText(formatted, new Point(0, Math.Max(0, (Bounds.Height - formatted.Height) / 2)));
    }

    private FormattedText Format(string text) => new(
        text,
        CultureInfo.CurrentUICulture,
        FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), FontStyle.Normal, TextElement.GetFontWeight(this)),
        TextElement.GetFontSize(this),
        TextElement.GetForeground(this));
}

/// <summary>
/// The view of one <see cref="DocumentTab"/> in <see cref="DocumentTabs"/>, a chip (B1 spec 5, item 1, author's call 5): 26 px high, at least
/// 120 and at most 232 px wide (the cap comes from the row), radius 3. The title is shortened in the middle; the close button (24 x 24) is
/// no tab stop, so a chip is one. The current chip is a small sheet (<c>Surface.Band</c> with the <c>Edge.Sheet</c> edge, 600 weight);
/// the others are text on the board with the board's hover. A dirty chip shows a 7 px dot where the close button is, and the close
/// button while the pointer is over it or it has the keyboard focus. Delete and Ctrl+W ask to close it, Enter and Space select it,
/// Shift+F10, the Menu key and a right click ask for its context menu.
/// </summary>
public sealed class DocumentTabItem : Border
{
    private readonly MiddleTrimTextBlock _title = new() { Name = "PART_Title", VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly Ellipse _dirtyMark = new() { Name = "PART_DirtyMark", IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _close;
    private readonly Action<DocumentTab> _select;

    internal DocumentTabItem(DocumentTab model, Action<DocumentTab> select, Action<DocumentTab> close, Action<DocumentTabItem, bool> menu)
    {
        Model = model;
        _select = select;
        Classes.Add("document-chip");
        Focusable = true;
        _title.Text = model.Title;
        ToolTip.SetTip(this, string.IsNullOrEmpty(model.Path) ? model.Title : model.Path);
        _dirtyMark.Classes.Add("document-chip-dot");
        _close = new Button { Name = "PART_Close", Content = RibbonButton.CreateIcon("Raffica.Icon.X", 16), IsTabStop = false };
        _close.Classes.Add("document-chip-close");
        AutomationProperties.SetName(_close, ShellStrings.CloseDocument);
        ToolTip.SetTip(_close, ShellStrings.CloseDocument);
        WindowDecorationProperties.SetElementRole(_close, WindowDecorationsElementRole.User);
        _close.Click += (_, e) =>
        {
            close(model);
            e.Handled = true;
        };
        UpdateDirty();

        // The dot and the close button share one slot, so the chip keeps its width when the dot gives way.
        var slot = new Panel { Name = "PART_Slot" };
        slot.Classes.Add("document-chip-slot");
        slot.Children.Add(_dirtyMark);
        slot.Children.Add(_close);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        _title.Margin = new Thickness(9, 0, 2, 0);
        row.Children.Add(_title);
        Grid.SetColumn(slot, 1);
        row.Children.Add(slot);
        Child = row;

        PointerPressed += (_, e) =>
        {
            var point = e.GetCurrentPoint(this);
            if (point.Properties.IsMiddleButtonPressed)
            {
                close(model);
                e.Handled = true;
            }
            else if (point.Properties.IsLeftButtonPressed)
            {
                select(model);
            }
        };
        KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space && e.KeyModifiers == KeyModifiers.None && ReferenceEquals(e.Source, this))
            {
                select(model);
                e.Handled = true;
            }
            else if ((e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None) || (e.Key == Key.W && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta))
            {
                close(model);
                e.Handled = true;
            }
            else if (IsMenuKey(e))
            {
                e.Handled = true;
            }
        };

        // The menu opens when the key goes up, as Avalonia's own context menus do: opened on the key going down, the open menu took the
        // key going up and closed again. A platform that also raises ContextRequested for these keys finds the menu already open for this chip.
        // A menu asked for by a key stands below the chip; one asked for by the pointer (a right click) stands at the pointer.
        KeyUp += (_, e) =>
        {
            if (IsMenuKey(e))
            {
                menu(this, true);
                e.Handled = true;
            }
        };
        ContextRequested += (_, e) =>
        {
            menu(this, !e.TryGetPosition(this, out Point _));
            e.Handled = true;
        };
        GotFocus += (_, e) => PseudoClasses.Set(":keyboard-focus", e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional);
    }

    public DocumentTab Model { get; }

    protected override Type StyleKeyOverride => typeof(Border);

    private static bool IsMenuKey(KeyEventArgs e) => e.Key == Key.Apps || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift);

    /// <summary>Whether this is the current chip (the pseudo class <c>:selected</c>).</summary>
    public bool IsSelected
    {
        get => PseudoClasses.Contains(":selected");
        set
        {
            if (IsSelected == value)
            {
                return;
            }

            PseudoClasses.Set(":selected", value);
            (ControlAutomationPeer.FromElement(this) as DocumentTabItemAutomationPeer)?.SelectionChanged(!value, value);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // The close button replaces the dot while the keyboard focus is in the chip (a click that focuses it does not count: the pointer shows it then).
        if (change.Property == IsKeyboardFocusWithinProperty && !IsKeyboardFocusWithin)
        {
            PseudoClasses.Set(":keyboard-focus", false);
        }
    }

    // The model must not hold the view once the tab is closed: listen only while the view is in the tree.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Model.PropertyChanged += OnModelPropertyChanged;
        UpdateTitle();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Model.PropertyChanged -= OnModelPropertyChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DocumentTab.IsDirty))
        {
            UpdateDirty();
        }
        else if (e.PropertyName is nameof(DocumentTab.Title) or nameof(DocumentTab.Path))
        {
            UpdateTitle();
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new DocumentTabItemAutomationPeer(this);

    private void UpdateTitle()
    {
        _title.Text = Model.Title;
        ToolTip.SetTip(this, string.IsNullOrEmpty(Model.Path) ? Model.Title : Model.Path);
        UpdateDirty();
    }

    private void UpdateDirty()
    {
        PseudoClasses.Set(":dirty", Model.IsDirty);
        AutomationProperties.SetName(this, Model.IsDirty ? ShellStrings.TabUnsavedName(Model.Title) : Model.Title);
    }

    /// <summary>The chip as an automation tab item with the selection item pattern, so assistive technology hears which document is current.</summary>
    private sealed class DocumentTabItemAutomationPeer(DocumentTabItem owner) : ControlAutomationPeer(owner), ISelectionItemProvider
    {
        public bool IsSelected => owner.IsSelected;

        public ISelectionProvider? SelectionContainer => null;

        public void Select() => owner._select(owner.Model);

        public void AddToSelection() => Select();

        public void RemoveFromSelection()
        {
            // A chip cannot be made not current by itself: another chip or Start takes its place.
        }

        public void SelectionChanged(bool oldValue, bool newValue) =>
            RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, oldValue, newValue);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;
    }
}
