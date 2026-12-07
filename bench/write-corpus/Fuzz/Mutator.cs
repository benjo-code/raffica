using System.Text;

namespace WriteCorpus.Fuzz;

/// <summary>Every kind of change the fuzzer makes to a file. The names are what a journal and a finding print: never any text of a document.</summary>
internal enum MutationKind
{
    ByteFlip,
    ByteTruncate,
    ByteSplice,
    ZipDropEntry,
    ZipDuplicateEntry,
    ZipRenameEntry,
    ZipSwapData,
    ZipDeclaredSize,
    ZipFloodEntries,
    ZipSecondEndOfDirectory,
    XmlDeleteElement,
    XmlDuplicateElement,
    XmlMoveElement,
    XmlAttributeValue,
    XmlWrapSubtree,
    XmlUnclosedField,
    XmlUnclosedBookmark,
    XmlNestedTable,
}

/// <summary>How often each <see cref="MutationKind"/> was really applied (a kind that does not fit the file at hand is not counted).</summary>
internal sealed class MutationStats
{
    private readonly int[] _applied = new int[Enum.GetValues<MutationKind>().Length];

    public int Applied(MutationKind kind) => _applied[(int)kind];

    internal void Count(MutationKind kind) => _applied[(int)kind]++;
}

/// <summary>A file made from a corpus file by one seed: the bytes and the kinds that were applied (in order).</summary>
internal sealed record Mutant(string CorpusId, ulong Seed, byte[] Bytes, IReadOnlyList<MutationKind> Kinds)
{
    public string KindList => Kinds.Count == 0 ? "none" : string.Join(',', Kinds);
}

/// <summary>A small deterministic generator (SplitMix64): the same seed gives the same numbers on every platform and runtime.</summary>
internal sealed class Rng(ulong seed)
{
    private ulong _state = seed;

    public ulong Next()
    {
        _state += 0x9E3779B97F4A7C15UL;
        var z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>A number from 0 to <paramref name="count"/> - 1 (0 for a count of 0 or less).</summary>
    public int Below(int count) => count <= 0 ? 0 : (int)(Next() % (ulong)count);

    public bool Chance(int percent) => Below(100) < percent;
}

/// <summary>The case seed: FNV-1a over the corpus id, the run seed and the case index (never <c>GetHashCode</c>, which differs from run to run).</summary>
internal static class CaseSeed
{
    private const ulong Offset = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;

    public static ulong Of(string corpusId, ulong runSeed, long index)
    {
        var hash = Offset;
        foreach (var b in Encoding.UTF8.GetBytes(corpusId))
        {
            hash = (hash ^ b) * Prime;
        }

        hash = Mix(hash, runSeed);
        return Mix(hash, unchecked((ulong)index));
    }

    private static ulong Mix(ulong hash, ulong value)
    {
        for (var i = 0; i < 8; i++)
        {
            hash = (hash ^ ((value >> (8 * i)) & 0xFF)) * Prime;
        }

        return hash;
    }
}

/// <summary>Makes a mutant: one to three changes at byte, zip or XML level, chosen only by the seed.</summary>
internal static class Mutator
{
    public static Mutant Make(string corpusId, ReadOnlyMemory<byte> original, ulong seed, MutationStats? stats = null)
    {
        var rng = new Rng(seed);
        var bytes = original.ToArray();
        var kinds = new List<MutationKind>();
        var rounds = 1 + rng.Below(3);
        for (var round = 0; round < rounds; round++)
        {
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var kind = Pick(rng);
                var changed = Apply(kind, bytes, rng);
                if (changed is null)
                {
                    continue;
                }

                bytes = changed;
                kinds.Add(kind);
                stats?.Count(kind);
                break;
            }
        }

        return new Mutant(corpusId, seed, bytes, kinds);
    }

    private static MutationKind Pick(Rng rng)
    {
        var roll = rng.Below(100);
        if (roll < 20)
        {
            return (MutationKind)rng.Below((int)MutationKind.ZipDropEntry);
        }

        if (roll < 50)
        {
            return (MutationKind)((int)MutationKind.ZipDropEntry + rng.Below((int)MutationKind.XmlDeleteElement - (int)MutationKind.ZipDropEntry));
        }

        return (MutationKind)((int)MutationKind.XmlDeleteElement + rng.Below(Enum.GetValues<MutationKind>().Length - (int)MutationKind.XmlDeleteElement));
    }

    /// <summary>The changed bytes, or null when the kind does not fit this file.</summary>
    internal static byte[]? Apply(MutationKind kind, byte[] bytes, Rng rng) => kind switch
    {
        MutationKind.ByteFlip => ByteFlip(bytes, rng),
        MutationKind.ByteTruncate => ByteTruncate(bytes, rng),
        MutationKind.ByteSplice => ByteSplice(bytes, rng),
        >= MutationKind.ZipDropEntry and <= MutationKind.ZipSecondEndOfDirectory => ZipMutations.Apply(kind, bytes, rng),
        _ => XmlMutations.Apply(kind, bytes, rng),
    };

    private static byte[]? ByteFlip(byte[] bytes, Rng rng)
    {
        if (bytes.Length == 0)
        {
            return null;
        }

        var copy = (byte[])bytes.Clone();
        var flips = 1 + rng.Below(8);
        for (var i = 0; i < flips; i++)
        {
            // Half of the flips go to the first and last 512 bytes (local headers, the central directory, the end record).
            var at = rng.Chance(50) ? EdgeIndex(bytes.Length, rng) : rng.Below(bytes.Length);
            copy[at] ^= (byte)(1 << rng.Below(8));
        }

        return copy;
    }

    private static int EdgeIndex(int length, Rng rng)
    {
        var span = Math.Min(512, length);
        return rng.Chance(50) ? rng.Below(span) : length - 1 - rng.Below(span);
    }

    private static byte[]? ByteTruncate(byte[] bytes, Rng rng)
    {
        if (bytes.Length < 2)
        {
            return null;
        }

        var keep = rng.Chance(50) ? bytes.Length - 1 - rng.Below(Math.Min(bytes.Length - 1, 100)) : rng.Below(bytes.Length);
        return bytes[..keep];
    }

    private static byte[]? ByteSplice(byte[] bytes, Rng rng)
    {
        if (bytes.Length < 4)
        {
            return null;
        }

        var length = 1 + rng.Below(Math.Min(256, bytes.Length / 2));
        var from = rng.Below(bytes.Length - length + 1);
        var to = rng.Below(bytes.Length + 1);
        var chunk = bytes.AsSpan(from, length);
        var result = new byte[bytes.Length + length];
        bytes.AsSpan(0, to).CopyTo(result);
        chunk.CopyTo(result.AsSpan(to));
        bytes.AsSpan(to).CopyTo(result.AsSpan(to + length));
        return result;
    }
}
