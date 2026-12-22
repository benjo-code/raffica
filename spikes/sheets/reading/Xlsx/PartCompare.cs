using System.IO.Compression;
using System.IO.Packaging;

namespace ReadBench.Xlsx;

/// <summary>What two packages differ in, part by part (zip entries compared by their decompressed bytes).</summary>
public sealed record PartDiff(IReadOnlyList<string> Changed, IReadOnlyList<string> OnlyInFirst, IReadOnlyList<string> OnlyInSecond, bool SameOrder)
{
    public bool OnlyChanged(string entry) =>
        OnlyInFirst.Count == 0 && OnlyInSecond.Count == 0 && SameOrder && Changed.Count == 1 && Changed[0] == entry.TrimStart('/');

    public override string ToString() =>
        $"changed [{string.Join(", ", Changed)}], only in the original [{string.Join(", ", OnlyInFirst)}], only in the saved file [{string.Join(", ", OnlyInSecond)}], same order {SameOrder}";
}

/// <summary>
/// The guard of the round trip (as milestone 4.1's save guard for DOCX): every zip entry of the original and of the saved file
/// decompressed and compared byte for byte; the entry lists compared by name and order; and the saved file opened as a package,
/// every internal relationship of every part (and of the package) resolved to a part that exists.
/// </summary>
public static class PartCompare
{
    public static PartDiff Compare(string first, string second)
    {
        using var a = ZipFile.OpenRead(first);
        using var b = ZipFile.OpenRead(second);
        var namesA = a.Entries.Select(e => e.FullName).ToList();
        var namesB = b.Entries.Select(e => e.FullName).ToList();
        var changed = new List<string>();
        foreach (var ea in a.Entries)
        {
            var eb = b.GetEntry(ea.FullName);
            if (eb is null) continue;
            if (!SameBytes(ea, eb)) changed.Add(ea.FullName);
        }
        return new PartDiff(changed, namesA.Except(namesB).ToList(), namesB.Except(namesA).ToList(), namesA.SequenceEqual(namesB));
    }

    static bool SameBytes(ZipArchiveEntry x, ZipArchiveEntry y)
    {
        if (x.Length != y.Length) return false;
        using var sx = x.Open();
        using var sy = y.Open();
        var bx = new byte[1 << 16];
        var by = new byte[1 << 16];
        while (true)
        {
            int nx = sx.ReadAtLeast(bx, bx.Length, false);
            int ny = sy.ReadAtLeast(by, by.Length, false);
            if (nx != ny || !bx.AsSpan(0, nx).SequenceEqual(by.AsSpan(0, ny))) return false;
            if (nx == 0) return true;
        }
    }

    /// <summary>Problems of the package structure of a file: one line per broken relationship, empty when it is intact.</summary>
    public static List<string> CheckStructure(string path)
    {
        var problems = new List<string>();
        using var package = Package.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var root = new Uri("/", UriKind.Relative);
        foreach (var r in package.GetRelationships())
            if (r.TargetMode == TargetMode.Internal && !package.PartExists(PackUriHelper.ResolvePartUri(root, r.TargetUri)))
                problems.Add("package relationship " + r.Id + " points at a missing part");
        foreach (var part in package.GetParts())
        {
            if (part.ContentType.Length == 0) problems.Add(part.Uri + " has no content type");
            if (PackUriHelper.IsRelationshipPartUri(part.Uri)) continue;
            foreach (var r in part.GetRelationships())
                if (r.TargetMode == TargetMode.Internal && !package.PartExists(PackUriHelper.ResolvePartUri(part.Uri, r.TargetUri)))
                    problems.Add(part.Uri + " relationship " + r.Id + " points at a missing part");
        }
        return problems;
    }
}
