using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Raffica.Shell.Controls;
using Path = Avalonia.Controls.Shapes.Path;

namespace Raffica.Shell.Frame;

/// <summary>The word that names an app of the suite in its spine label.</summary>
public enum SuiteWord
{
    Write,
    Sheets,
    Pdf,
    Slides,
}

/// <summary>
/// The spine label at the left of the title bar (B1 spec 5, item 1): a button of fixed width (<c>Raffica.Size.SpineLabel</c>, 92 px,
/// set by the widest word, Sheets) filled with the brand ink of the app to the full height of the bar, square, with the three
/// streaks of the app icon (<c>Raffica.Brush.Brand.Streak</c>, the app's dark ink) and the app's word. The word is not text: it is
/// one of the four path geometries <c>Raffica.Geometry.Spine.&lt;Word&gt;</c> that <c>tools/spine-words.cs</c> makes from Barlow Semi
/// Condensed Bold Italic at 18 px, filled with <c>Raffica.Brush.Text.OnBrand</c>; so the chrome ships no fifth font file and the
/// label is equally wide in every app. <see cref="AppName"/> ("Raffica Write: start page") is its automation name and tooltip;
/// a click, Enter or Space raises <see cref="Button.Click"/> (the app opens Start). It takes input inside the window's drag
/// area, so it is a <see cref="WindowDecorationsElementRole.User"/> element.
/// </summary>
public sealed class SpineLabel : Button
{
    /// <summary>The word the label shows.</summary>
    public static readonly StyledProperty<SuiteWord> WordProperty = AvaloniaProperty.Register<SpineLabel, SuiteWord>(nameof(Word));

    /// <summary>The app's own string for the label, such as "Raffica Write: start page" / "Raffica Write: Startseite".</summary>
    public static readonly StyledProperty<string> AppNameProperty = AvaloniaProperty.Register<SpineLabel, string>(nameof(AppName), string.Empty);

    private Path? _word;

    public SpineLabel()
    {
        WindowDecorationProperties.SetElementRole(this, WindowDecorationsElementRole.User);
        ApplyName();
    }

    public SuiteWord Word { get => GetValue(WordProperty); set => SetValue(WordProperty, value); }

    public string AppName { get => GetValue(AppNameProperty); set => SetValue(AppNameProperty, value); }

    protected override Type StyleKeyOverride => typeof(SpineLabel);

    /// <summary>The resource key of the geometry of <paramref name="word"/>.</summary>
    internal static string GeometryKey(SuiteWord word) => "Raffica.Geometry.Spine." + word;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _word = e.NameScope.Find<Path>("PART_Word");
        ApplyWord();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == AppNameProperty)
        {
            ApplyName();
        }
        else if (change.Property == WordProperty)
        {
            ApplyWord();
        }
    }

    private void ApplyName()
    {
        AutomationProperties.SetName(this, AppName);
        ToolTip.SetTip(this, string.IsNullOrEmpty(AppName) ? null : new TooltipContent { Title = AppName });
    }

    private void ApplyWord()
    {
        if (_word is not null)
        {
            _word.Data = this.TryFindResource(GeometryKey(Word), out var value) ? value as Geometry : null;
        }
    }
}
