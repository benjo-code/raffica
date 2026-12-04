using System.Collections.Concurrent;
using Raffica.Hosting;
using Raffica.Write.Proofing;

namespace Raffica.Write.Spelling;

/// <summary>
/// The spell checker of the process: one per config folder, so every window and tab of a run shares the loaded dictionaries, the user dictionary and the ignore list. Nothing is made until a tab asks for it (the first
/// sharp page of a tab with spelling on); the checker itself loads a dictionary only when its first word is looked up.
/// </summary>
internal static class SpellServices
{
    /// <summary>The file name of the user's own words, in the config folder.</summary>
    public const string UserDictionaryName = "user-dictionary.txt";

    private static readonly ConcurrentDictionary<string, SpellChecker> s_checkers = new(StringComparer.Ordinal);

    /// <summary>The checker for the config folder of <paramref name="settingsFile"/> (null: the user's default folder).</summary>
    public static SpellChecker CheckerFor(string? settingsFile)
    {
        var folder = AppFiles.ConfigDirectoryFor(settingsFile);
        return s_checkers.GetOrAdd(folder, static f => new SpellChecker(new UserDictionary(Path.Combine(f, UserDictionaryName)), new IgnoreList()));
    }
}
