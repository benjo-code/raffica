using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Raffica.Core.Saving;

namespace Raffica.Hosting.Recovery;

/// <summary>What <see cref="RecoveryStore.List"/> found: the complete copies and the ids that are not.</summary>
/// <param name="Entries">The pairs with a readable sidecar and a copy.</param>
/// <param name="Problems">Ids whose sidecar is unreadable or whose copy is missing; kept on disk, never deleted by listing.</param>
internal sealed record RecoveryListing(IReadOnlyList<RecoveryEntry> Entries, IReadOnlyList<string> Problems);

/// <summary>
/// The recovery folder of one app: pairs of a copy <c>&lt;id&gt;</c> + <paramref name="extension"/> and <c>&lt;id&gt;.json</c>. The sidecar is written after the copy and is the commit marker: a copy without
/// a sidecar is never listed. Nothing touches the folder before the first call; ids are checked before a path is built, so a hostile name cannot leave the folder.
/// </summary>
/// <param name="folder">The folder (<see cref="AppFiles.RecoveryFolderFor"/>).</param>
/// <param name="extension">The extension of the copies, with its dot (<see cref="AppFiles.RecoveryExtension"/>).</param>
internal sealed class RecoveryStore(string folder, string extension)
{
    private const string SidecarExtension = ".json";

    public static string NewId() => Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

    public string Folder { get; } = folder;

    /// <summary>Creates the folder when it is missing (the writer of a copy calls it; listing and deleting never do).</summary>
    /// <remarks>On Linux and macOS the folder is made for its owner only (0700; the copies are unsaved document text); an existing folder keeps its mode. Windows ignores the mode.</remarks>
    public void EnsureFolder()
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(Folder);
        }
        else
        {
            Directory.CreateDirectory(Folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>The path of the copy of an id (a DOCX for Raffica Write, hence the name; an XLSX for Raffica Sheets).</summary>
    public string DocxPathOf(string id) => Path.Combine(Folder, CheckedId(id) + extension);

    private string SidecarPathOf(string id) => Path.Combine(Folder, CheckedId(id) + SidecarExtension);

    /// <summary>Test seam: runs right before the sidecar's temporary file is moved into place.</summary>
    internal Action? BeforeSidecarMove { get; set; }

    /// <summary>Whether a sidecar file stands for the id (a complete pair is not required: this is about the commit marker only).</summary>
    public bool SidecarExists(string id) => File.Exists(SidecarPathOf(id));

    /// <summary>Writes the sidecar of an entry atomically; the copy must exist already.</summary>
    public async Task WriteSidecarAsync(RecoveryEntry entry)
    {
        var target = SidecarPathOf(entry.Id);
        EnsureFolder();
        var temporary = AtomicFile.NewTemporaryPath(target);
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, entry, RecoveryJsonContext.Default.RecoveryEntry).ConfigureAwait(false);
            }

            AtomicFile.FlushToDisk(temporary);
            BeforeSidecarMove?.Invoke();
            AtomicFile.MoveIntoPlace(temporary, target);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    public RecoveryListing List()
    {
        var entries = new List<RecoveryEntry>();
        var problems = new List<string>();
        if (!Directory.Exists(Folder))
        {
            return new RecoveryListing(entries, problems);
        }

        List<string> sidecars;
        try
        {
            sidecars = Directory.EnumerateFiles(Folder, "*" + SidecarExtension).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new RecoveryListing(entries, problems);
        }

        foreach (var path in sidecars)
        {
            var id = Path.GetFileNameWithoutExtension(path);
            if (!IsValidId(id))
            {
                continue;
            }

            var entry = Read(path);
            if (entry is null || !IsComplete(entry) || entry.Id != id || !File.Exists(DocxPathOf(id)))
            {
                problems.Add(id);
                continue;
            }

            entries.Add(entry);
        }

        entries.Sort((a, b) => b.Written.CompareTo(a.Written));
        return new RecoveryListing(entries, problems);
    }

    /// <summary>Removes the pair of an id and nothing else; a missing or locked file is not an error.</summary>
    public void Delete(string id)
    {
        if (!IsValidId(id))
        {
            return;
        }

        // The copy goes first: the sidecar is the commit marker, so a copy that cannot be removed stays listed and a later Delete retries it.
        if (TryDelete(DocxPathOf(id)))
        {
            TryDelete(SidecarPathOf(id));
        }
    }

    /// <summary>
    /// Deletes what a crash can leave in the folder and nothing else: a <c>&lt;32 lower-case hex&gt;</c> copy of this store's extension with no sidecar of the same id (a first copy whose sidecar was never written) and a
    /// temporary file named <c>.pw-&lt;12 lower-case hex&gt;.tmp</c> (what <see cref="AtomicFile.NewTemporaryPath"/> makes; it holds document text and nothing ever removes it), each only when its last
    /// write is more than <paramref name="minAge"/> before <see cref="IRecoveryClock.UtcNow"/>. A complete pair is an entry of the offer, whoever owned it (a live owner's copy is never an orphan: its
    /// sidecar is there), a sidecar of an unreadable entry stays and so does its copy (a sidecar means "not an orphan"), and every other name, folder and link is left alone. A file that cannot be
    /// deleted now stays for the next run. Never throws.
    /// </summary>
    /// <returns>How many files were deleted.</returns>
    public int SweepOrphans(TimeSpan minAge, IRecoveryClock clock)
    {
        try
        {
            if (minAge < TimeSpan.Zero || !Directory.Exists(Folder))
            {
                return 0;
            }

            var now = clock.UtcNow;
            var deleted = 0;
            foreach (var path in Directory.EnumerateFiles(Folder))
            {
                try
                {
                    if (IsSweepable(path, now, minAge) && TryDelete(path))
                    {
                        deleted++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    // One file that cannot be looked at stays; the others are still swept.
                }
            }

            return deleted;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The sweep is housekeeping: whatever goes wrong, nothing is reported and nothing else runs differently.
            return 0;
        }
    }

    private bool IsSweepable(string path, DateTimeOffset now, TimeSpan minAge)
    {
        var name = Path.GetFileName(path);
        var orphanDocx = name.EndsWith(extension, StringComparison.Ordinal) && IsValidId(name[..^extension.Length]) && !File.Exists(SidecarPathOf(name[..^extension.Length]));
        if (!orphanDocx && !IsTemporaryName(name))
        {
            return false;
        }

        var info = new FileInfo(path);
        return info.Exists && now - new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero) > minAge;
    }

    // ".pw-" + 12 lower-case hex digits + ".tmp": the exact shape of AtomicFile.TemporaryName.
    private static bool IsTemporaryName(string name) =>
        name.Length == 4 + 12 + 4 && name.StartsWith(".pw-", StringComparison.Ordinal) && name.EndsWith(".tmp", StringComparison.Ordinal) && IsLowerHex(name.AsSpan(4, 12));

    private static bool IsLowerHex(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }


    public static bool IsValidId(string id) =>
        id.Length == 32 && id.All(static c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    // A sidecar is untrusted data: a parsed value can still lack fields the callers dereference.
    private static bool IsComplete(RecoveryEntry entry) =>
        entry.Title is not null && entry.Bytes >= 0 && entry.OwnerProcessId > 0;

    private static string CheckedId(string id) =>
        IsValidId(id) ? id : throw new ArgumentException("Not a recovery id.", nameof(id));

    private static RecoveryEntry? Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize(stream, RecoveryJsonContext.Default.RecoveryEntry);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file that cannot be removed now stays; Delete keeps the sidecar then, so the next listing still shows the entry.
            return false;
        }
    }
}

/// <summary>Source-generated JSON metadata for the sidecar (no reflection, Native AOT safe).</summary>
[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(RecoveryEntry))]
internal sealed partial class RecoveryJsonContext : JsonSerializerContext;
