using System.Text;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>The words of which one is in every formula that can have to do with a change of a sheet: its names, as a formula writes them too, and those of its tables.</summary>
internal sealed class SheetWords
{
    // As they are and as Excel compares them.
    private readonly (string Word, string Folded)[] _words;
    private readonly bool _isPlain;

    public SheetWords(IReadOnlyCollection<string> sheets, IEnumerable<string> tables)
    {
        _words = [.. sheets.Concat(sheets.Select(name => name.Replace("'", "''", StringComparison.Ordinal))).Concat(tables).Distinct().Select(word => (word, ExcelCase.ForSearch(word)))];
        _isPlain = Array.TrueForAll(_words, word => Ascii.IsValid(word.Word));
    }

    public bool AreIn(string text)
    {
        if (Array.Exists(_words, word => text.Contains(word.Word, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (_isPlain && Ascii.IsValid(text))
        {
            return false;
        }

        var folded = ExcelCase.ForSearch(text);
        return Array.Exists(_words, word => folded.Contains(word.Folded, StringComparison.Ordinal));
    }
}
