using System.Globalization;

namespace WriteCorpus.Fuzz;

/// <summary>
/// The journal of a run: one line before each case (index, corpus id, seed, mutation kinds) and one line per finding, written through to the operating system at once, so a case that ends the process (a stack overflow) leaves its
/// seed as the last line. It holds ids, seeds and kind names only, never text of a document.
/// </summary>
internal sealed class Journal : IDisposable
{
    private readonly StreamWriter? _writer;
    private readonly object _gate = new();

    public Journal(string? path)
    {
        if (path is not null)
        {
            _writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new System.Text.UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        }
    }

    public static string Hex(ulong seed) => "0x" + seed.ToString("x16", CultureInfo.InvariantCulture);

    public void Write(string line)
    {
        lock (_gate)
        {
            _writer?.WriteLine(line);
        }
    }

    public void BeforeCase(long index, Mutant mutant) =>
        Write(string.Create(CultureInfo.InvariantCulture, $"case {index} {mutant.CorpusId} {Hex(mutant.Seed)} {mutant.KindList}"));

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
        }
    }
}
