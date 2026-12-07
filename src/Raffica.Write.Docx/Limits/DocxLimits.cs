namespace Raffica.Write.Docx;

/// <summary>
/// What a package may hold before it is refused whole (a truncated document would lose content on the next save). The byte limits are judged on the central directory of the
/// zip (the sizes it declares) before anything is inflated; the XML limits are enforced by the readers.
/// </summary>
/// <param name="MaxEntries">The most entries (parts and folders) a package may have.</param>
/// <param name="MaxPartBytes">The most bytes one entry may inflate to.</param>
/// <param name="MaxTotalBytes">The most bytes all entries together may inflate to.</param>
/// <param name="MaxRatio">The largest inflated-to-compressed ratio (judged only for an entry over <paramref name="RatioFloorBytes"/>).</param>
/// <param name="RatioFloorBytes">An entry of this many inflated bytes or fewer is never judged by its ratio (a small repetitive part is legitimate).</param>
/// <param name="MaxXmlDepth">The deepest element nesting an XML part may have: the root element has depth 0 and an element is refused when its depth is more than this (an element at depth <c>MaxXmlDepth</c> is allowed, one more level is not).</param>
/// <param name="MaxPartCharacters">The most characters one XML part may have.</param>
public sealed record DocxLimits(int MaxEntries, long MaxPartBytes, long MaxTotalBytes, int MaxRatio, long RatioFloorBytes, int MaxXmlDepth, long MaxPartCharacters)
{
    /// <summary>The limits of the app: 10,000 entries, 256 MiB an entry, 1 GiB in all, 1000:1 above 1 MiB, depth 256, 256 Mi characters a part.</summary>
    public static DocxLimits Default { get; } = new(
        MaxEntries: 10_000,
        MaxPartBytes: 256L * 1024 * 1024,
        MaxTotalBytes: 1024L * 1024 * 1024,
        MaxRatio: 1000,
        RatioFloorBytes: 1024L * 1024,
        MaxXmlDepth: 256,
        MaxPartCharacters: 256L * 1024 * 1024);
}

/// <summary>Which limit a package went over.</summary>
public enum DocxLimitKind
{
    /// <summary>More entries than <see cref="DocxLimits.MaxEntries"/>.</summary>
    Entries,

    /// <summary>One entry inflates to more than <see cref="DocxLimits.MaxPartBytes"/>.</summary>
    PartSize,

    /// <summary>All entries together inflate to more than <see cref="DocxLimits.MaxTotalBytes"/>.</summary>
    TotalSize,

    /// <summary>An entry over the floor inflates to more than <see cref="DocxLimits.MaxRatio"/> times its compressed size.</summary>
    Ratio,

    /// <summary>An entry does not inflate to the size the zip declares for it.</summary>
    LyingSize,

    /// <summary>An entry name that is not a plain relative name (absolute, a <c>..</c> segment, a backslash) or one that appears twice (case ignored).</summary>
    Names,

    /// <summary>An XML part nests deeper than <see cref="DocxLimits.MaxXmlDepth"/>.</summary>
    Depth,

    /// <summary>An XML part has more characters than <see cref="DocxLimits.MaxPartCharacters"/>.</summary>
    Characters,
}

/// <summary>A package is larger, more deeply nested or more oddly built than the limits allow. The message names the kind and the part name only, never bytes or text of the document.</summary>
public sealed class DocxLimitException : Exception
{
    public DocxLimitException()
        : this(DocxLimitKind.PartSize, string.Empty)
    {
    }

    public DocxLimitException(string message)
        : base(message)
    {
    }

    public DocxLimitException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public DocxLimitException(DocxLimitKind kind, string partName)
        : base(Describe(kind, Printable(partName)))
    {
        Kind = kind;
        PartName = Printable(partName);
    }

    /// <summary>The limit that was exceeded.</summary>
    public DocxLimitKind Kind { get; }

    /// <summary>The part the limit was exceeded on (cut to at most 120 printable ASCII characters; anything else is ?); empty when it applies to the package.</summary>
    public string PartName { get; } = string.Empty;

    private static string Describe(DocxLimitKind kind, string partName) =>
        partName.Length == 0 ? $"The package is over a limit ({kind})." : $"The part '{partName}' is over a limit ({kind}).";

    /// <summary>A part name made safe to put into a message: at most 120 characters, printable ASCII only (anything else becomes <c>?</c>).</summary>
    internal static string Printable(string name)
    {
        var length = Math.Min(name.Length, 120);
        return string.Create(length, name, static (span, source) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                var c = source[i];
                span[i] = c is >= ' ' and <= '~' ? c : '?';
            }
        });
    }
}
