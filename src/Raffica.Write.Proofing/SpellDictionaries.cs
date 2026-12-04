using System.Reflection;

namespace Raffica.Write.Proofing;

/// <summary>The dictionaries that ship with Raffica Write.</summary>
internal enum SpellDictionaryId
{
    EnglishUs,
    EnglishGb,
    German,
}

/// <summary>
/// The shipped Hunspell dictionaries, unchanged upstream files embedded in this assembly (<c>third-party/dictionaries/README.md</c> has the source,
/// the hashes and the licences). Nothing is read until a caller opens a stream.
/// </summary>
internal static class SpellDictionaries
{
    private static readonly Assembly s_assembly = typeof(SpellDictionaries).Assembly;
    private static int s_streamsOpened;

    /// <summary>How many streams were opened in this process: a process-wide probe for the tests (naming a dictionary reads nothing). A test that asserts on it must not run beside a class that opens dictionaries.</summary>
    internal static int StreamsOpened => Volatile.Read(ref s_streamsOpened);

    /// <summary>The word list (<c>.dic</c>) of a dictionary; the caller disposes the stream.</summary>
    public static Stream OpenDic(SpellDictionaryId id) => Open(StemOf(id) + ".dic");

    /// <summary>The affix rules (<c>.aff</c>) of a dictionary; the caller disposes the stream.</summary>
    public static Stream OpenAff(SpellDictionaryId id) => Open(StemOf(id) + ".aff");

    /// <summary>The English name of a dictionary (the UI localizes it).</summary>
    public static string DisplayName(SpellDictionaryId id) => id switch
    {
        SpellDictionaryId.EnglishUs => "English (United States)",
        SpellDictionaryId.EnglishGb => "English (United Kingdom)",
        SpellDictionaryId.German => "German",
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    private static string StemOf(SpellDictionaryId id) => id switch
    {
        SpellDictionaryId.EnglishUs => "en_US",
        SpellDictionaryId.EnglishGb => "en_GB",
        SpellDictionaryId.German => "de_DE_frami",
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    private static Stream Open(string file)
    {
        var stream = s_assembly.GetManifestResourceStream("Raffica.Write.Proofing.Dictionaries." + file)
            ?? throw new InvalidOperationException("The embedded dictionary file " + file + " is missing.");
        Interlocked.Increment(ref s_streamsOpened);
        return stream;
    }
}
