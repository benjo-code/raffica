namespace Raffica.Shell.Frame;

/// <summary>
/// Where the fixed parts of the <see cref="TitleBar"/> stand (B1 spec 4.3 and 5, item 1): the x of each part within the bar when it keeps no
/// inset at the left (Windows and Linux; on macOS add <see cref="TitleBar.EffectiveInset"/>). The spine label takes 0 to 92, then after 4 px
/// the three quick-access buttons of 28 px, 1 px apart, then after 4 px the 1 px rule and after 4 px more the first document chip. Write and
/// PDF place nothing of their own in front of the chips, so these values hold in both apps and in every language; tests of both apps pin
/// their parts against them.
/// </summary>
public static class TitleBarMetrics
{
    /// <summary>The x of the Save button (the first quick-access button).</summary>
    public const double SaveX = 96;

    /// <summary>The x of the Undo button (the second quick-access button).</summary>
    public const double UndoX = 125;

    /// <summary>The x of the Redo button (the third quick-access button).</summary>
    public const double RedoX = 154;

    /// <summary>The x of the 1 px rule after the quick-access buttons.</summary>
    public const double RuleX = 186;

    /// <summary>The x of the first document chip while quick access shows (with it hidden the chips start 4 px after the spine label, at 96).</summary>
    public const double FirstChipX = 191;

    /// <summary>The width of the command search while the chips keep room for one chip of the minimum width, the "+" and the list button.</summary>
    public const double SearchMax = 280;

    /// <summary>The narrowest the command search gets in a narrow window.</summary>
    public const double SearchMin = 180;

    /// <summary>The narrowest a document chip gets before the chips at the far end go into the list (the token <c>Raffica.Size.ChipMin</c> has the same value).</summary>
    public const double ChipMin = 120;

    /// <summary>The widest a document chip gets (the token <c>Raffica.Size.ChipMax</c> has the same value).</summary>
    public const double ChipMax = 232;

    /// <summary>The width of the "+" and of the list button after the chips (the token <c>Raffica.Size.Button</c> has the same value).</summary>
    public const double ChipButton = 28;
}
