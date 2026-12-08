using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Core.Distribution;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Distribution.About;

/// <summary>
/// The About card: the name, the version (with the note of a test build when there is one), the license, the project address (a link button: the
/// window asks first, like for a link in a document) and the notices of the third-party components, one section per component that fills only when it is opened (the whole text in one box froze the card for a second).
/// Nothing in it is destructive, so one Close button closes it; Esc does too.
/// The notices text is handed in by the caller, who reads it when the card is opened.
/// </summary>
internal static class AboutCard
{
    /// <summary>The license of the app.</summary>
    public const string License = "GPL-3.0-or-later";

    /// <summary>The address of the project (the link button of the card hands it to the window, which asks before it opens it).</summary>
    public const string ProjectAddress = "https://github.com/benjo-code/raffica";

    private const double BoxHeight = 260;

    /// <param name="app">The app the card is about: its name is in the title and the first line.</param>
    /// <param name="version">The version of the app.</param>
    /// <param name="testBuildNote">The note after the version of a test build, or null in a release.</param>
    /// <param name="notices">The notices text of the third-party components.</param>
    /// <param name="done">Called once when the card is closed.</param>
    /// <param name="openProject">Called after the card was closed by a click on the project address; the window then shows the confirmation of the address. Null: the link does nothing more than close the card.</param>
    public static Dialog Create(SuiteApp app, string version, string? testBuildNote, string notices, Action done, Action? openProject = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(notices);
        ArgumentNullException.ThrowIfNull(done);

        var name = new TextBlock { Name = "PART_Name", Text = app.ProductName };
        name.Classes.Add("heading-dialog");
        var versionText = DistributionStrings.Fill(DistributionStrings.AboutVersionFormat, version);
        var versionLine = new TextBlock
        {
            Name = "PART_Version",
            Text = string.IsNullOrEmpty(testBuildNote) ? versionText : versionText + " " + testBuildNote,
        };
        var license = new TextBlock { Name = "PART_License", Text = DistributionStrings.Fill(DistributionStrings.AboutLicenseFormat, License) };
        var projectLabel = new TextBlock { Text = DistributionStrings.AboutProjectLabel, VerticalAlignment = VerticalAlignment.Center };
        var linkText = new TextBlock { Text = ProjectAddress };
        linkText.Classes.Add("link");
        var projectLink = new Button
        {
            Name = "PART_ProjectLink",
            Content = linkText,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        projectLink.Classes.Add("link");
        AutomationProperties.SetName(projectLink, DistributionStrings.Fill(DistributionStrings.AboutProjectFormat, ProjectAddress));
        var project = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { projectLabel, projectLink } };
        var heading = new TextBlock { Text = DistributionStrings.AboutNoticesHeading, Margin = new Thickness(0, 8, 0, 0) };
        heading.Classes.Add("secondary");

        // The notices are about 450 KB: one box with all of it takes the text engine a second or more to lay out, so the card would freeze when it opens. They are cut
        // into their sections (the separator lines of tools/licenses.cs) and each section's text goes into its box only when the user opens it.
        var (intro, sections) = SplitNotices(notices);
        var list = new StackPanel { Spacing = 2, Margin = new Thickness(2, 2, 6, 2) };
        list.Children.Add(CreateBox("PART_Notices", intro, wrap: true));
        for (var i = 0; i < sections.Count; i++)
        {
            list.Children.Add(CreateSection(i, sections[i]));
        }

        var scroll = new ScrollViewer
        {
            Name = "PART_NoticesScroll",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Height = BoxHeight,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content = list,
        };
        AutomationProperties.SetName(scroll, DistributionStrings.AboutNoticesName);

        var ok = new Button { Name = "PART_Ok", Content = ShellStrings.Close };
        ok.Classes.Add("primary");
        var dialog = new Dialog
        {
            Title = DistributionStrings.For(DistributionStrings.AboutTitle, app),
            Content = new StackPanel { Spacing = 4, Children = { name, versionLine, license, project, heading, scroll } },
            Footer = CardFooter.Only(ok),
        };
        ok.Click += (_, _) => done();
        projectLink.Click += (_, _) =>
        {
            done();
            openProject?.Invoke();
        };
        dialog.CancelRequested += (_, _) => done();
        return dialog;
    }

    /// <summary>
    /// Cuts the notices text into the part before the first separator line (<c>====</c> alone on its line) and one section per component after it. The sections are
    /// verbatim: <c>intro + "====\n" + section</c> for each section in order gives the text back (a separator inside a licence text is longer than four characters and
    /// is no separator). A text without separator lines is all intro.
    /// </summary>
    internal static (string Intro, IReadOnlyList<string> Sections) SplitNotices(string notices)
    {
        ArgumentNullException.ThrowIfNull(notices);
        const string Separator = "====\n";
        var pieces = new List<string>();
        var start = 0;
        var at = 0;
        while ((at = notices.IndexOf(Separator, at, StringComparison.Ordinal)) >= 0)
        {
            if (at == 0 || notices[at - 1] == '\n')
            {
                pieces.Add(notices[start..at]);
                start = at + Separator.Length;
            }

            at += Separator.Length;
        }

        pieces.Add(notices[start..]);

        // The text ends with a separator in the shipped file, which leaves an empty piece at the end.
        var sections = pieces.Skip(1).ToList();
        if (sections.Count > 0 && sections[^1].Length == 0)
        {
            sections.RemoveAt(sections.Count - 1);
        }

        return (pieces[0], sections);
    }

    private static StrokeIcon Chevron(string key)
    {
        var icon = new StrokeIcon { Size = 16, VerticalAlignment = VerticalAlignment.Center };
        icon.Bind(StrokeIcon.DataProperty, icon.GetResourceObservable(key, value => value as Geometry));
        return icon;
    }

    // The licence texts are fixed-width columns: they scroll sideways inside their box. The intro is prose and wraps.
    private static TextBox CreateBox(string name, string text, bool wrap = false)
    {
        var box = new TextBox
        {
            Name = name,
            Text = text,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            MaxHeight = BoxHeight - 40,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(box, wrap ? Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled : Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(box, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        AutomationProperties.SetName(box, DistributionStrings.AboutNoticesName);
        return box;
    }

    /// <summary>
    /// The title of a section: the first component (name and version) and, when the section holds more, how many more, then the licence. The head of a section is
    /// the lines up to the first blank line: the components, one per line, and the licence as the last of them (<c>tools/licenses.cs</c> writes it so).
    /// </summary>
    internal static string SectionTitle(string section)
    {
        ArgumentNullException.ThrowIfNull(section);
        var head = section.Split('\n').TakeWhile(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToList();
        return head.Count switch
        {
            0 => DistributionStrings.AboutNoticesName,
            1 => head[0],
            2 => head[0] + " - " + head[1],
            _ => DistributionStrings.Fill(DistributionStrings.AboutNoticeTitleMoreFormat, head[0], head.Count - 2, head[^1]),
        };
    }

    // One component: a disclosure row with its name and licence and, below it, the text, put into its box on the first open.
    private static StackPanel CreateSection(int index, string text)
    {
        var title = SectionTitle(text);
        var closed = Chevron("Raffica.Icon.ChevronRight");
        var open = Chevron("Raffica.Icon.ChevronDown");
        open.IsVisible = false;
        var label = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(label, 1);
        var header = new ToggleButton
        {
            Name = "PART_NoticeToggle" + index,
            Content = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                ColumnSpacing = 6,
                Children = { new Panel { Children = { closed, open } }, label },
            },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        header.Classes.Add("disclosure");
        AutomationProperties.SetName(header, title);

        var body = new ContentControl { Name = "PART_NoticeBody" + index, IsVisible = false };
        var panel = new StackPanel { Children = { header, body } };
        header.IsCheckedChanged += (_, _) =>
        {
            var expanded = header.IsChecked == true;
            closed.IsVisible = !expanded;
            open.IsVisible = expanded;
            body.IsVisible = expanded;
            if (expanded && body.Content is null)
            {
                body.Content = CreateBox("PART_Notice" + index, text);
            }
        };
        return panel;
    }
}
