using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>
/// A new name of a sheet, or a sheet that goes, for the parts of the file that the model does not hold. What these say of a formula is found out without the workbook, which
/// is another one by then or belongs to another thread.
/// </summary>
internal static class SheetRecords
{
    /// <summary>A rename and what takes it back.</summary>
    public static (RecordedRename Done, RecordedRename Back) OfRename(Workbook workbook, Worksheet sheet, string to)
    {
        var edit = new object();
        string[] sheets = [.. workbook.Sheets.Select(each => each.Name)];
        return (Recorded(sheet.Name, to), Recorded(to, sheet.Name));

        RecordedRename Recorded(string from, string now)
        {
            var words = new SheetWords([from, now], []);
            return new RecordedRename(
                sheet.Id,
                from,
                now,
                text => !words.AreIn(text) ? text
                    : !ReferenceRewrite.IsEndOfSpan(text, from, sheets) && ReferenceRewrite.TryRenameSheet(text, from, now, out var renamed) ? renamed : null,
                edit);
        }
    }

    public static RecordedRemoval OfRemoval(Workbook workbook, Worksheet sheet)
    {
        var (id, name) = (sheet.Id, sheet.Name);
        HashSet<string> tables = [.. sheet.Tables.Select(table => table.Name)];
        string[] sheets = [.. workbook.Sheets.Select(each => each.Name)];
        var words = new SheetWords([name], tables);
        var lost = new LostNames(workbook, sheet, tables, words);
        return new RecordedRemoval(id, name, Follow, new object());

        (string Text, bool IsLost)? Follow(string text, SheetId? home)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return (text, false);
            }

            if (ReferenceRewrite.HasReferenceWithoutSheet(text) is not { } hasPlainReference)
            {
                return words.AreIn(text) || lost.MayBeIn(text) ? null : (text, false);
            }

            // It can mean the cells of the sheet.
            if (hasPlainReference && (home is null || home == id))
            {
                return null;
            }

            var now = text;
            if (words.AreIn(text))
            {
                // Excel was not asked what becomes of a name in a chart or a shape that is read by the sheet ("Data!rate").
                if (ReferenceRewrite.IsEndOfSpan(text, name, sheets)
                    || ReferenceRewrite.WordsOf(text).Any(word => word.Sheet is { } on && ReferenceRewrite.IsSameWord(on, name))
                    || !ReferenceRewrite.TryRemoveSheet(text, name, tables, out now))
                {
                    return null;
                }
            }

            return now == text ? (text, lost.AreReadBy(text, home)) : (now, true);
        }
    }

    /// <summary>
    /// The names that stand for something else once a sheet is gone, because they read it, one of its tables or another such name. One with INDIRECT counts as well: which cells
    /// it reads is not written in it.
    /// </summary>
    private sealed class LostNames
    {
        private readonly HashSet<(string Word, SheetId? Sheet)> _lost = [];

        // Those of sheets that have the word of a lost name and are not lost themselves: they are what is read there.
        private readonly HashSet<(string Word, SheetId? Sheet)> _others = [];

        private readonly HashSet<string> _lostWords;
        private readonly Dictionary<string, SheetId> _sheets = new(StringComparer.Ordinal);

        public LostNames(Workbook workbook, Worksheet sheet, HashSet<string> tables, SheetWords words)
        {
            foreach (var each in workbook.Sheets)
            {
                _sheets.TryAdd(ExcelCase.ForSearch(each.Name), each.Id);
            }

            var known = workbook.Names.Select(KeyOf).ToHashSet();
            var readers = new Dictionary<(string, SheetId?), List<(string, SheetId?)>>();
            var open = new Queue<(string, SheetId?)>();
            foreach (var name in workbook.Names)
            {
                var key = KeyOf(name);
                var read = WordsOf(name.Formula).ToList();
                if (name.Sheet == sheet.Id || read.Exists(word => string.Equals(word.Word, "INDIRECT", StringComparison.OrdinalIgnoreCase)) || ReadsSheet(name.Formula))
                {
                    Lose(key);
                }

                foreach (var (on, word) in read)
                {
                    var source = Resolve(on, word, name.Sheet, known.Contains);
                    if (!readers.TryGetValue(source, out var list))
                    {
                        readers.Add(source, list = []);
                    }

                    list.Add(key);
                }
            }

            while (open.TryDequeue(out var source))
            {
                readers.GetValueOrDefault(source)?.ForEach(Lose);
            }

            _lostWords = _lost.Select(key => key.Word).ToHashSet(StringComparer.Ordinal);
            _others.UnionWith(known.Where(key => key.Sheet is not null && _lostWords.Contains(key.Word) && !_lost.Contains(key)));

            void Lose((string, SheetId?) key)
            {
                if (_lost.Add(key))
                {
                    open.Enqueue(key);
                }
            }

            // What cannot be read counts when the name of the sheet is in it.
            bool ReadsSheet(string formula) => words.AreIn(formula) && (!ReferenceRewrite.TryRemoveSheet(formula, sheet.Name, tables, out var now) || now != formula);
        }

        public bool AreReadBy(string formula, SheetId? home) =>
            _lost.Count > 0 && WordsOf(formula).Any(word => _lost.Contains(Resolve(word.Sheet, word.Word, home, key => _lost.Contains(key) || _others.Contains(key))));

        /// <summary>
        /// For a formula that cannot be read. Its words are looked up, for a file can have as many names as such formulas. What is no sign of ASCII that ends a name, and no white
        /// space, belongs to a word here.
        /// </summary>
        public bool MayBeIn(string formula)
        {
            if (_lost.Count == 0)
            {
                return false;
            }

            var (words, folded, start) = (_lostWords.GetAlternateLookup<ReadOnlySpan<char>>(), ExcelCase.ForSearch(formula), 0);
            for (var i = 0; i <= folded.Length; i++)
            {
                if (i == folded.Length || IsEndOfWord(folded[i]))
                {
                    if (words.Contains(folded.AsSpan(start..i)))
                    {
                        return true;
                    }

                    start = i + 1;
                }
            }

            return false;

            static bool IsEndOfWord(char c) => char.IsWhiteSpace(c) || (c < '\u0080' && !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '.' or '\\' or '?'));
        }

        // No sheet has an empty name, so a name that is called by the workbook is the one of the workbook.
        private static IEnumerable<(string? Sheet, string Word)> WordsOf(string formula) =>
            ReferenceRewrite.WordsOf(formula).Concat(ReferenceRewrite.NamesOfWorkbookIn(formula).Select(word => ((string?)string.Empty, word)));

        private static (string Word, SheetId? Sheet) KeyOf(DefinedName name) => (ExcelCase.ForSearch(name.Name), name.Sheet);

        /// <summary>The name that a word means: that of the sheet in front of it, or else of the formula, when it has one, and the one of the workbook otherwise.</summary>
        private (string Word, SheetId? Sheet) Resolve(string? on, string word, SheetId? home, Predicate<(string, SheetId?)> isThere)
        {
            var folded = ExcelCase.ForSearch(word);
            var sheet = on is null ? home : _sheets.TryGetValue(ExcelCase.ForSearch(on), out var id) ? id : null;
            return sheet is not null && isThere((folded, sheet)) ? (folded, sheet) : (folded, null);
        }
    }
}
