namespace Raffica.Shell.Tests.Tokens;

/// <summary>How a token takes part in the contrast test.</summary>
public enum ContrastKind
{
    /// <summary>Text on the six backgrounds, 4.5 : 1.</summary>
    Text,

    /// <summary>A UI part (edge, ring, icon) on the six backgrounds, 3 : 1.</summary>
    Ui,

    /// <summary>Not checked, with a reason.</summary>
    Exempt,

    /// <summary>Separators, gridlines and sheet edges that carry no meaning.</summary>
    Decorative,

    /// <summary>One of the six surfaces the foregrounds are checked against.</summary>
    Background,

    /// <summary>Checked on its own pairings only (a fill and the text drawn on it).</summary>
    Fill,

    /// <summary>Drawn over white paper (an editor over a page) in every theme: same value everywhere, checked against white, not against the backgrounds.</summary>
    OnPaper,
}

/// <summary>Classifies every token once. A token or an entry that is missing here fails <c>EveryTokenIsClassified</c>.</summary>
public static class ContrastPolicy
{
    public static readonly IReadOnlyDictionary<string, (ContrastKind Kind, string? Reason)> Tokens =
        new Dictionary<string, (ContrastKind, string?)>
        {
            ["Text.Primary"] = (ContrastKind.Text, null),
            ["Text.Secondary"] = (ContrastKind.Text, null),
            ["Ink.Write"] = (ContrastKind.Text, null),
            ["Ink.Sheets"] = (ContrastKind.Text, null),
            ["Ink.Slides"] = (ContrastKind.Text, null),
            ["Ink.Pdf"] = (ContrastKind.Text, null),
            ["Review.Violet"] = (ContrastKind.Text, null),
            ["Danger"] = (ContrastKind.Text, null),
            ["Border.Control"] = (ContrastKind.Ui, null),
            ["Warning.Icon"] = (ContrastKind.Ui, null),
            ["Text.Disabled"] = (ContrastKind.Exempt, "disabled controls are exempt from contrast"),
            ["Rule"] = (ContrastKind.Decorative, null),
            ["Grid.Line"] = (ContrastKind.Decorative, null),
            ["Edge.Sheet"] = (ContrastKind.Decorative, null),
            ["Surface.Desk"] = (ContrastKind.Background, null),
            ["Surface.DeskHover"] = (ContrastKind.Background, null),
            ["Surface.Band"] = (ContrastKind.Background, null),
            ["Surface.Field"] = (ContrastKind.Background, null),
            ["Surface.Fill"] = (ContrastKind.Background, null),
            ["State.Hover"] = (ContrastKind.Background, null),
            ["Review.Tint"] = (ContrastKind.Fill, null),

            // The page of a Start preview: white in both themes (the page is white, spec 4.1); the brand caret on it is checked in FilledPairingsMeetTheirThreshold.
            ["Surface.Paper"] = (ContrastKind.Fill, null),
            ["Scrim"] = (ContrastKind.Fill, null),

            // The brand inks fill the primary button and (from 1.3.2) the spine label; Text.OnBrand is the text on them and on their hover.
            ["Brand.Write"] = (ContrastKind.Fill, null),
            ["Brand.Sheets"] = (ContrastKind.Fill, null),
            ["Brand.Pdf"] = (ContrastKind.Fill, null),
            ["Brand.Slides"] = (ContrastKind.Fill, null),
            ["Text.OnBrand"] = (ContrastKind.Fill, null),

            // On paper (M2.7): caret, edge and selection of the editors over a page. The page paper is white in every theme, so these do not follow the theme.
            ["Paper.Caret"] = (ContrastKind.OnPaper, null),
            ["Paper.Edge"] = (ContrastKind.OnPaper, null),
            ["Paper.Selection"] = (ContrastKind.OnPaper, null),
            ["Paper.OnSelection"] = (ContrastKind.OnPaper, null),

            // Text.OnInk is the text drawn on an accent fill; it is checked against every such fill in FilledPairingsMeetTheirThreshold.
            ["Text.OnInk"] = (ContrastKind.Fill, null),
        };

    /// <summary>The six surfaces every foreground is checked against (B1 spec 4.1: board, board hover, sheet, field, fill, sheet hover).</summary>
    public static readonly string[] Backgrounds = ["Surface.Desk", "Surface.DeskHover", "Surface.Band", "Surface.Field", "Surface.Fill", "State.Hover"];

    /// <summary>
    /// Pairings that fail and must not be used: foreground, background, theme. Board hover is only the hover of title-bar
    /// buttons, chips and side tabs (B1 spec 4.1); accent text and control edges stand on the sheet, the board and fields.
    /// </summary>
    public static readonly (string Foreground, string Background, string Theme)[] Forbidden =
    [
        ("Ink.Sheets", "Surface.DeskHover", "Light"),
        ("Ink.Slides", "Surface.DeskHover", "Light"),
        ("Border.Control", "Surface.DeskHover", "Light"),
    ];

    /// <summary>Pairings below their threshold in both themes that are not meaningful, with the reason.</summary>
    public static readonly (string Foreground, string Background, string Reason)[] ExemptPairings = [];

    /// <summary>The paper of an editor over a page.</summary>
    public const string PaperWhite = "#FFFFFF";

    public static double Threshold(ContrastKind kind) => kind == ContrastKind.Ui ? 3.0 : 4.5;

    public static bool IsExempt(string foreground, string background, string theme) =>
        Forbidden.Any(f => f.Foreground == foreground && f.Background == background && f.Theme == theme) ||
        ExemptPairings.Any(e => e.Foreground == foreground && e.Background == background);
}
