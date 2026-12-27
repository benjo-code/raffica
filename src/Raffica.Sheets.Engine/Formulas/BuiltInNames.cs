namespace Raffica.Sheets.Engine.Formulas;

/// <summary>
/// The names Excel makes itself and writes with a prefix, in a file also inside a formula (probed 2026-12-27). Others of the format, such as "Criteria" or
/// "Database", are words a user may well choose and are left as they are.
/// </summary>
internal static class BuiltInNames
{
    public const string Prefix = "_xlnm.";

    private static readonly string[] s_names = ["Print_Area", "Print_Titles", "_FilterDatabase"];

    /// <summary>The name without prefix in Excel's case of letters, null for another word.</summary>
    public static string? Find(string word)
    {
        var bare = word.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ? word[Prefix.Length..] : word;
        return Array.Find(s_names, name => string.Equals(name, bare, StringComparison.OrdinalIgnoreCase));
    }
}
