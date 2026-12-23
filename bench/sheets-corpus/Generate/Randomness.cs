using System.Text;

namespace SheetsCorpus.Generate;

/// <summary>
/// The numbers of the generated files: splitmix64 on a state that FNV-1a makes of the seed and an index, so a row is the same whatever was made before it, on every
/// system and with every version of .NET.
/// </summary>
internal sealed class Randomness(ulong state)
{
    private const ulong Seed = 4242;
    private const ulong FnvOffset = 14695981039346656037;
    private const ulong FnvPrime = 1099511628211;

    private ulong _state = state;

    public static Randomness For(long index)
    {
        Span<byte> bytes = stackalloc byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes, Seed);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(bytes[8..], index);
        return new Randomness(Fnv(bytes));
    }

    public static Randomness For(string name) => new(Fnv(Encoding.UTF8.GetBytes(name)));

    /// <summary>A number from 0 to <paramref name="count"/> - 1.</summary>
    public int Next(int count)
    {
        var z = _state += 0x9E3779B97F4A7C15;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return (int)((z ^ (z >> 31)) % (ulong)count);
    }

    /// <summary>A number of a range, both ends included.</summary>
    public int Range(int first, int last) => first + Next(last - first + 1);

    public T Pick<T>(IReadOnlyList<T> items) => items[Next(items.Count)];

    private static ulong Fnv(ReadOnlySpan<byte> bytes)
    {
        var hash = FnvOffset;
        foreach (var b in bytes)
        {
            hash = (hash ^ b) * FnvPrime;
        }

        return hash;
    }
}
