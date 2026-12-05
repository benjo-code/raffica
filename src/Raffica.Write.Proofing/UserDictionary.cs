using System.Text;
using Raffica.Core.Saving;

namespace Raffica.Write.Proofing;

/// <summary>
/// The user's own words: a UTF-8 file with one word per line. The file is untrusted input: it is read once, on first use, at most
/// <see cref="MaxFileBytes"/> bytes of it; a line over <see cref="MaxWordLength"/> characters, with an invalid sequence, with whitespace inside it or with a control
/// character is skipped, at most <see cref="MaxWords"/> words are kept, and nothing here throws or puts a word or a path into a message.
/// A lower-case entry also matches a capitalized word. A word is added to the file by an atomic replace. The file I/O of <see cref="Add"/> runs under the gate (a caller on the UI thread waits for the write), and every write rewrites the whole list from memory: what a hand-edited file held beyond the caps or in lines that were skipped is dropped by the next <see cref="Add"/>. A file that cannot be read (locked, a permission, UTF-16 or UTF-32) is never replaced: the word stays in memory for the session, the one note is given, and the next <see cref="Add"/> reads the file again and resumes writing (with the file's words and the added ones) once it can be read. A word with whitespace inside is refused (a user dictionary holds single words), which is not a write failure and gives no note.
/// </summary>
internal sealed class UserDictionary(string path)
{
    /// <summary>The longest word kept, in characters.</summary>
    public const int MaxWordLength = 100;

    /// <summary>The most words kept in memory and in the file.</summary>
    public const int MaxWords = 100_000;

    /// <summary>The most bytes read from the file; a larger file is read up to here and the rest is ignored (100,000 words of 100 characters would be 10 MB, real files are a few KB).</summary>
    public const int MaxFileBytes = 4 * 1024 * 1024;

    private static readonly UTF8Encoding s_strict = new(false, true);
    private static readonly byte[] s_bom = [0xEF, 0xBB, 0xBF];
    private const char ByteOrderMark = (char)0xFEFF; // U+FEFF

    private readonly Lock _gate = new();
    private readonly string _path = path;
    private readonly HashSet<string> _words = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];
    private bool _loaded;
    private bool _note;
    private bool _unreadable;
    private int _generation;

    /// <summary>Rises whenever a word is added that was not there.</summary>
    public int Generation => Volatile.Read(ref _generation);

    /// <summary>Whether the file has been read (a probe for the tests: nothing is read before the first use).</summary>
    internal bool IsLoaded
    {
        get
        {
            lock (_gate)
            {
                return _loaded;
            }
        }
    }

    public bool Contains(string word)
    {
        if (!IsAcceptable(word))
        {
            return false;
        }

        lock (_gate)
        {
            EnsureLoaded();
            return _words.Contains(word) || _words.Contains(word.ToLowerInvariant());
        }
    }

    /// <summary>Adds a word. False when the word is not acceptable (empty, too long, whitespace or a control character inside, a broken surrogate pair; no note then, it is a refusal of the word and nothing is written), the list is full, or the file could not be written (then the word stays in memory for this session and <see cref="TryTakeNote"/> answers true once).</summary>
    public bool Add(string word)
    {
        word = word?.Trim() ?? string.Empty;
        if (!IsAcceptable(word))
        {
            return false;
        }

        lock (_gate)
        {
            EnsureLoaded();
            if (_words.Contains(word))
            {
                return true;
            }

            if (_words.Count >= MaxWords)
            {
                return false;
            }

            _words.Add(word);
            _order.Add(word);
            Interlocked.Increment(ref _generation);
            if ((!_unreadable || Recover()) && TryWrite())
            {
                return true;
            }

            _note = true;
            return false;
        }
    }

    /// <summary>True once after a write failed: the caller shows its one note.</summary>
    public bool TryTakeNote()
    {
        lock (_gate)
        {
            var note = _note;
            _note = false;
            return note;
        }
    }

    private static bool IsAcceptable(string word)
    {
        if (string.IsNullOrEmpty(word) || word.Length > MaxWordLength)
        {
            return false;
        }

        for (var i = 0; i < word.Length; i++)
        {
            var c = word[i];
            if (char.IsControl(c) || char.IsWhiteSpace(c) || c == ByteOrderMark)
            {
                return false;
            }

            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= word.Length || !char.IsLowSurrogate(word[i + 1]))
                {
                    return false;
                }

                i++;
            }
            else if (char.IsLowSurrogate(c))
            {
                return false;
            }
        }

        return true;
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        _unreadable = ReadFile() == ReadState.Unreadable;
    }

    // Reads the file into the lists. A file that is not there is no failure (the first Add makes it); any other failure, and a file in an encoding this reader does not understand, leaves the lists as they are and says so, so no write replaces what could not be read.
    private ReadState ReadFile()
    {
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.SequentialScan);
            var buffer = new byte[(int)Math.Min(stream.Length, MaxFileBytes)];
            var read = 0;
            while (read < buffer.Length)
            {
                var n = stream.Read(buffer, read, buffer.Length - read);
                if (n == 0)
                {
                    break;
                }

                read += n;
            }

            var bytes = buffer.AsSpan(0, read);
            if (IsNotUtf8Text(bytes))
            {
                return ReadState.Unreadable;
            }

            var cut = stream.Length > read; // the last line may be incomplete
            Parse(bytes, cut);
            return ReadState.Read;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return ReadState.Missing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or SaveFailureException)
        {
            return ReadState.Unreadable;
        }
    }

    // UTF-16 and UTF-32 (a byte order mark, or NUL bytes between the letters) are not what this file is: every line of such a file would be skipped, and the next write would replace it with the words in memory alone.
    private static bool IsNotUtf8Text(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith<byte>([0xFF, 0xFE]) || bytes.StartsWith<byte>([0xFE, 0xFF]) || bytes.Contains((byte)0);

    // After a failed read: reads the file again; when it can be read now, its words and the ones added meanwhile are one list (the file's first) and writing resumes. False while it still cannot be read.
    private bool Recover()
    {
        var added = _order.ToArray();
        _words.Clear();
        _order.Clear();
        var state = ReadFile();
        if (state == ReadState.Unreadable)
        {
            _words.Clear();
            _order.Clear();
            foreach (var word in added)
            {
                _words.Add(word);
                _order.Add(word);
            }

            return false;
        }

        var fromFile = _order.Count;
        foreach (var word in added)
        {
            if (_words.Count < MaxWords && _words.Add(word))
            {
                _order.Add(word);
            }
        }

        _unreadable = false;
        if (fromFile > 0)
        {
            Interlocked.Increment(ref _generation);
        }

        return true;
    }

    private enum ReadState
    {
        Read,
        Missing,
        Unreadable,
    }

    private void Parse(ReadOnlySpan<byte> bytes, bool dropLastLine)
    {
        if (bytes.StartsWith(s_bom))
        {
            bytes = bytes[3..];
        }

        if (dropLastLine)
        {
            var last = bytes.LastIndexOf((byte)'\n');
            bytes = last < 0 ? default : bytes[..last];
        }

        while (!bytes.IsEmpty && _words.Count < MaxWords)
        {
            var end = bytes.IndexOf((byte)'\n');
            var line = end < 0 ? bytes : bytes[..end];
            bytes = end < 0 ? default : bytes[(end + 1)..];
            if (line.Length > MaxWordLength * 4)
            {
                continue;
            }

            string text;
            try
            {
                text = s_strict.GetString(line).Trim();
            }
            catch (ArgumentException)
            {
                continue; // an invalid sequence
            }

            if (IsAcceptable(text) && _words.Add(text))
            {
                _order.Add(text);
            }
        }
    }

    private bool TryWrite()
    {
        string? temporary = null;
        try
        {
            var full = Path.GetFullPath(_path);
            var folder = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            temporary = AtomicFile.NewTemporaryPath(full);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n" })
            {
                foreach (var w in _order)
                {
                    writer.WriteLine(w);
                }
            }

            AtomicFile.FlushToDisk(temporary);
            AtomicFile.MoveIntoPlace(temporary, AtomicFile.ResolveLink(full));
            temporary = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or SaveFailureException)
        {
            return false;
        }
        finally
        {
            if (temporary is not null)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
