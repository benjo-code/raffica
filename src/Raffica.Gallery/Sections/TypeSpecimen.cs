using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Raffica.Gallery.Sections;

/// <summary>
/// The small-type specimen of milestone 1.3.1 (plan, task 9): every index style of the B1 scale with German and English words
/// that carry an i, j, l, 1 and ä, each followed by the same words in the other weight of the index face (500 where the style is
/// 600, 600 where it is 500), and the two small styles of the text face. It answers whether the dot of the i stays apart from its
/// stem at 100, 125 and 150 % (<c>TypeSpecimenRenderTests</c> renders it at 96, 120 and 144 dpi). The words are a fixed sample in
/// both languages on purpose, so they are not localized.
/// </summary>
internal sealed class TypeSpecimen : StackPanel
{
    /// <summary>The words of every row: i, j, l and 1 next to each other, an ä, figures with an en dash.</summary>
    internal const string Words = "Einfügen · Inhaltsverzeichnis · Seitenränder · Objekt · Zeilen 1–12 · Seite 11 von 111 · Insert · Find in file · jump list · Lines 1–12 · Page 11 of 111";

    /// <summary>The styles shown, in the order of the scale; <c>current</c> is the 600 form of a tab or side entry.</summary>
    internal static IReadOnlyList<string[]> TypeClasses { get; } =
    [
        ["index-tab"],
        ["index-tab", "current"],
        ["index-side"],
        ["index-side", "current"],
        ["index-figure"],
        ["index-small"],
        ["label"],
        ["ui"],
        ["secondary"],
    ];

    public TypeSpecimen()
    {
        Spacing = 4;
        foreach (var classes in TypeClasses)
        {
            var styled = Sample(classes);
            Children.Add(Row(classes, styled, comparison: false));
            if (classes[0] is "ui" or "secondary")
            {
                continue;
            }

            // The comparison row: the same style in the other weight of the index face (set once the styles have applied, so
            // this handler runs before the label reads the weight).
            var other = Sample(classes);
            other.AttachedToVisualTree += (_, _) => other.FontWeight = styled.FontWeight == FontWeight.SemiBold ? FontWeight.Medium : FontWeight.SemiBold;
            Children.Add(Row(classes, other, comparison: true));
        }
    }

    private static TextBlock Sample(string[] classes)
    {
        var sample = new TextBlock { Text = Words, Name = "Sample" };
        foreach (var c in classes)
        {
            sample.Classes.Add(c);
        }

        return sample;
    }

    private static Grid Row(string[] classes, TextBlock sample, bool comparison)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*"), Margin = new Thickness(0, comparison ? 0 : 6, 0, 0) };
        var label = new TextBlock { Classes = { "small" }, VerticalAlignment = VerticalAlignment.Center };
        label.Bind(TextBlock.ForegroundProperty, label.GetResourceObservable("Raffica.Brush.Text.Secondary"));

        // The label names what is drawn, read from the sample once the styles apply (so it cannot drift from the scale).
        sample.AttachedToVisualTree += (_, _) =>
            label.Text = string.Join('.', classes) + "  " + sample.FontSize.ToString(System.Globalization.CultureInfo.InvariantCulture) + " / " + (int)sample.FontWeight;
        Grid.SetColumn(sample, 1);
        row.Children.Add(label);
        row.Children.Add(sample);
        return row;
    }
}
