namespace Raffica.Sheets.Model;

/// <summary>
/// What the model reads of the theme of a workbook; it is never written. <paramref name="Colors"/> are 12 ARGB values in the order of the theme index of a colour:
/// lt1, dk1, lt2, dk2, accent1 to accent6, hlink, folHlink. A font the theme does not name is empty.
/// </summary>
public sealed record WorkbookTheme(IReadOnlyList<uint> Colors, string MajorFont, string MinorFont);
