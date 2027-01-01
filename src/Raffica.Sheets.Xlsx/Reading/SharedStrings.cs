using System.Runtime.ExceptionServices;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>
/// The shared strings of a file, read from the start only as far as a cell needs them. The numbers the table claims to hold are not believed.
/// After the first entries (a first screen) a pool thread reads the next batch while the cells use the last one; only the thread that reads the cells touches the pool,
/// and an entry goes into it when a cell needs it or one behind it. A batch ends at a number of characters too, so little more than two of them is ever held, and
/// <see cref="Dispose"/> stops the one that is read, inside an entry if need be. After a failure every call that needs an entry behind it fails the same way.
/// </summary>
internal sealed class SharedStrings : IDisposable
{
    /// <summary>The entries of a batch, and as many are read on the thread of the caller before batches begin.</summary>
    internal const int BatchSize = 1024;

    /// <summary>The characters (text and markup) after which a batch ends, the entry that reaches them included.</summary>
    internal const int BatchCharacters = 1024 * 1024;

    private readonly Func<CancellationToken, XmlReader>? _open;
    private readonly CancellationTokenSource _stop = new();
    private readonly string _partName;
    private readonly int _max;
    private readonly StringPool _pool;
    private readonly StringItemReader _items;
    private readonly List<int> _ids = [];
    private Task<Batch>? _next;
    private Batch _batch = new([], IsLast: false, null);
    private int _taken;

    // Used by one thread at a time: by the batch that is read, and by the caller only when there is none.
    private XmlReader? _reader;
    private int _read;

    // A name table of its own, because it is read beside a sheet.
    public SharedStrings(PackageIndex package, StringPool pool, XlsxLimits limits)
        : this(
            package.SharedStrings is { } part ? stop => package.CreateReaderAhead(part, new NameTable(), stop) : null,
            package.SharedStrings?.OriginalString ?? string.Empty,
            pool,
            limits)
    {
    }

    /// <summary>The table of a reader that <paramref name="open"/> makes when it is needed (null: there is none). It must fail once the token is cancelled.</summary>
    internal SharedStrings(Func<CancellationToken, XmlReader>? open, string partName, StringPool pool, XlsxLimits limits)
    {
        _partName = partName;
        _open = open;
        _max = limits.MaxSharedStrings;
        _pool = pool;
        _items = new StringItemReader(pool, _partName);
        IsComplete = _open is null;
    }

    /// <summary>Whether the table was read to its end.</summary>
    public bool IsComplete { get; private set; }

    /// <summary>How many entries were read, those included that no cell needed yet.</summary>
    internal int EntriesRead => Volatile.Read(ref _read);

    /// <summary>The pool id of an entry, -1 when the table does not have it.</summary>
    public int IdOf(long index)
    {
        while (index >= _ids.Count && !IsComplete)
        {
            ReadMore(isAll: false, CancellationToken.None);
        }

        return (ulong)index < (ulong)_ids.Count ? _ids[(int)index] : -1;
    }

    /// <summary>Reads the rest. A cancellation ends the wait at once, inside an entry too; the batch goes on beside, and the next call with it.</summary>
    public void ReadAll(CancellationToken token)
    {
        while (!IsComplete)
        {
            token.ThrowIfCancellationRequested();
            ReadMore(isAll: true, token);
        }
    }

    public void Dispose()
    {
        if (_next is { } next)
        {
            // It reads from what is closed here. It never fails: a failure is a part of its result.
            _stop.Cancel();
            next.Wait();
            _next = null;
        }

        _reader?.Dispose();
        _items.Dispose();
        _stop.Dispose();
    }

    /// <summary>Adds the next entry to the pool, or finds that there is none.</summary>
    private void ReadMore(bool isAll, CancellationToken token)
    {
        if (_taken == _batch.Entries.Count)
        {
            NextBatch(isAll, token);
            if (IsComplete)
            {
                return;
            }
        }

        var entry = _batch.Entries[_taken++];
        _ids.Add(_pool.AddShared(entry.SharedIndex, entry.Text, entry.RichXml));
    }

    private void NextBatch(bool isAll, CancellationToken token)
    {
        // What was read before a failure is used first; the failure is thrown again each time.
        _batch.Failure?.Throw();
        if (!_batch.IsLast)
        {
            if (isAll)
            {
                _next ??= BeginBatch();
            }

            if (_next is { } next)
            {
                next.Wait(token);
                _next = null;
                _batch = next.Result;
            }
            else
            {
                // One entry at a time at first: what a first screen does not need is not read for it.
                _batch = ReadBatch(1);
            }

            _taken = 0;
            if (_batch.IsLast || _batch.Failure is not null)
            {
                Dispose();
            }
            else if (_read >= BatchSize)
            {
                _next = BeginBatch();
            }

            if (_batch.Entries.Count > 0)
            {
                return;
            }

            _batch.Failure?.Throw();
        }

        IsComplete = true;
    }

    private Task<Batch> BeginBatch() => Task.Run(() => ReadBatch(BatchSize));

    private Batch ReadBatch(int count)
    {
        var entries = new List<PooledText>(count);
        var characters = 0L;
        try
        {
            while (entries.Count < count && characters < BatchCharacters)
            {
                if (!NextItem(out var reader))
                {
                    return new Batch(entries, IsLast: true, null);
                }

                if (_read == _max)
                {
                    throw new XlsxLimitException(XlsxLimitKind.SharedStrings, _partName);
                }

                var entry = _items.ReadShared(reader, _read);
                entries.Add(entry);
                characters += entry.Text.Length + (entry.RichXml?.Length ?? 0);
                _read++;
            }

            return new Batch(entries, IsLast: false, null);
        }
        catch (Exception ex)
        {
            return new Batch(entries, IsLast: false, ExceptionDispatchInfo.Capture(ex));
        }
    }

    /// <summary>Goes to the next <c>si</c>. False at the end of the table.</summary>
    private bool NextItem(out XmlReader reader)
    {
        if (_reader is null)
        {
            _reader = _open!(_stop.Token);
            _reader.MoveToRoot("sst", _partName);
            if (!_reader.Enter())
            {
                reader = _reader;
                return false;
            }
        }

        reader = _reader;
        while (reader.NextChild(0))
        {
            if (reader.IsMain("si"))
            {
                return true;
            }

            // An extension, say. The model does not hold it; a save keeps it, see SharedStringsWriter.
            reader.Skip();
        }

        return false;
    }

    private sealed record Batch(List<PooledText> Entries, bool IsLast, ExceptionDispatchInfo? Failure);
}
