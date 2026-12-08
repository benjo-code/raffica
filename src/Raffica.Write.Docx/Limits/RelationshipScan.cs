using System.IO.Compression;
using System.IO.Packaging;
using System.Xml;
using Raffica.Write.Docx.Xml;

namespace Raffica.Write.Docx;

/// <summary>
/// Judges every relationships part of a package (<c>*.rels</c>, also the ones of parts the open never touches) for the values the package layer refuses. The Open XML SDK reads the relationships of a part only when
/// it first needs them, and the save reads them all, so a value it cannot parse (a <c>TargetMode</c> that is no member of the enum, a number too large for it, an empty target, an id that is no XML name, an id used twice) in a
/// part the open skipped would open fine and fail every later save, under every name. The check applies the framework's own parse (<see cref="Enum.Parse(Type, string, bool)"/>), so it refuses exactly what the package layer
/// would. A part that cannot be read as XML or is over a limit is not judged here: it keeps the behaviour it had (the part is refused when something reads it, or never read at all).
/// </summary>
internal static class RelationshipScan
{
    private const string RelationshipsNamespace = "http://schemas.openxmlformats.org/package/2006/relationships";

    /// <summary>Refuses a package one of whose relationships the package layer would not parse. The message is fixed: no name, value or text of the file.</summary>
    /// <exception cref="DocxFormatException">A relationship has a value the package layer refuses.</exception>
    public static void Check(byte[] snapshot, DocxLimits limits)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(limits);
        try
        {
            using var memory = new MemoryStream(snapshot, writable: false);
            using var zip = new ZipArchive(memory, ZipArchiveMode.Read);
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) && entry.Length <= limits.MaxPartBytes)
                {
                    Check(entry, limits);
                }
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
        {
            // Not a package the framework can read: the package layer refuses it with its own exception when the file is opened.
        }
    }

    private static void Check(ZipArchiveEntry entry, DocxLimits limits)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            using var stream = entry.Open();
            using var reader = XmlKit.CreateReader(stream, limits, string.Empty);
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Relationship" && reader.NamespaceURI == RelationshipsNamespace && !IsParsable(reader, ids))
                {
                    throw new DocxFormatException("A relationship of the file has a value that cannot be read.");
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or DocxLimitException or InvalidDataException or IOException)
        {
            // Unreadable XML or a part over a limit: judged by whoever reads the part, as before.
        }
    }

    private static bool IsParsable(XmlReader reader, HashSet<string> ids)
    {
        var mode = reader.GetAttribute("TargetMode");
        var external = false;
        if (mode is not null && !IsTargetMode(mode, out external))
        {
            return false;
        }

        var target = reader.GetAttribute("Target");
        if (string.IsNullOrEmpty(target) || string.IsNullOrEmpty(reader.GetAttribute("Type")))
        {
            return false;
        }

        // An internal relationship (the default) must name its target relative to the part; the package layer refuses an absolute address there with an ArgumentException when it adds the relationship. A target that begins with a
        // slash is a part name and judged by nobody here (System.Uri reads it as a file path on Unix).
        if (mode is null || !external)
        {
            if (!target.StartsWith('/') && Uri.TryCreate(target, UriKind.Absolute, out _))
            {
                return false;
            }
        }

        var id = reader.GetAttribute("Id");
        return !string.IsNullOrEmpty(id) && IsXmlName(id) && ids.Add(id);
    }

    private static bool IsTargetMode(string value, out bool external)
    {
        external = false;
        try
        {
            var mode = Enum.Parse<TargetMode>(value, ignoreCase: false);
            external = mode == TargetMode.External;
            return Enum.IsDefined(mode);
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException)
        {
            return false;
        }
    }

    private static bool IsXmlName(string id)
    {
        try
        {
            _ = XmlConvert.VerifyNCName(id);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }
}
