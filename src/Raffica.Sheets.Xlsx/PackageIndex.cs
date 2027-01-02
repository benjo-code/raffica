using System.Globalization;
using System.IO.Packaging;
using System.Xml;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;

namespace Raffica.Sheets.Xlsx;

/// <summary>A sheet as the workbook part lists it. <paramref name="RelationshipType"/> tells a worksheet from a chart, dialog or macro sheet.</summary>
internal sealed record SheetPart(string Name, Uri Part, SheetVisibility Visibility, string RelationshipType)
{
    /// <summary>The number the file knows the sheet by (<c>sheetId</c>), which it keeps whatever becomes of its name and its place. Null when the file has none for it.</summary>
    public string? Number { get; init; }

    public string RelationshipId { get; init; } = string.Empty;

    /// <summary>What the list says of the sheet besides all this.</summary>
    public IReadOnlyList<RawAttr> OtherAttributes { get; init; } = [];
}

/// <summary>A relationship as its part has it. <paramref name="Target"/> is an address when <paramref name="IsExternal"/>, else a part.</summary>
internal readonly record struct PartRelationship(string Type, string Target, bool IsExternal);

/// <summary>
/// The parts of a workbook through the package layer: the workbook part, its sheets in workbook order with the active one, and the shared strings, styles and
/// calculation chain. <see cref="Open"/> scans the package first; every failure of a hostile file is an <see cref="XlsxFormatException"/> or an
/// <see cref="XlsxLimitException"/>.
/// </summary>
internal sealed class PackageIndex : IDisposable
{
    private readonly Package _package;
    private readonly FileImage _image;
    private readonly Lock _gate = new();
    private readonly XlsxLimits _limits;
    private readonly List<SheetPart> _sheets = [];

    private PackageIndex(Package package, FileImage image, XlsxLimits limits)
    {
        _image = image;
        _package = package;
        _limits = limits;
        var root = FindWorkbook(out var workbook);
        Workbook = root;
        Kind = KindOf(workbook.ContentType);
        var bySheetId = ReadWorkbook(workbook);
        Uri? chain = null;
        foreach (var relationship in workbook.GetRelationships())
        {
            if (relationship.TargetMode != TargetMode.Internal)
            {
                continue;
            }

            switch (relationship.RelationshipType)
            {
                case Names.SharedStringsType:
                    SharedStrings = Existing(root, relationship);
                    break;
                case Names.StylesType:
                    Styles = Existing(root, relationship);
                    break;
                case Names.ThemeType:
                    Theme = Optional(root, relationship);
                    break;
                case Names.CalcChainType:
                    chain = FindChain(root, relationship);
                    break;
            }
        }

        // A save removes the chain, so a target such as "#x", which resolves to the workbook itself, must not count as one.
        AppProperties = _package.GetRelationshipsByType(Names.AppPropertiesType).FirstOrDefault(r => r.TargetMode == TargetMode.Internal) is { } properties
            ? Optional(Root, properties) : null;
        CalcChain = chain is not null && !IsOtherPart(chain) ? chain : null;
        ActiveTab = bySheetId < _sheets.Count ? bySheetId : 0;
        FixedParts = new FixedParts(this);
    }

    /// <summary>What no edit moves. Read when it is first asked for.</summary>
    public FixedParts FixedParts { get; }

    public Uri Workbook { get; }

    /// <summary>By the content type of the workbook part.</summary>
    public PackageKind Kind { get; }

    public IReadOnlyList<SheetPart> Sheets => _sheets;

    /// <summary>The index in <see cref="Sheets"/> of the sheet that is shown.</summary>
    public int ActiveTab { get; }

    public Uri? SharedStrings { get; }

    public Uri? Styles { get; }

    public Uri? CalcChain { get; }

    /// <summary>The theme part, null when there is none to be found: a workbook can do without it.</summary>
    public Uri? Theme { get; }

    /// <summary>The part with the properties that name the sheets, null when there is none to be found.</summary>
    public Uri? AppProperties { get; }

    /// <summary>The package itself, as the source of relationships.</summary>
    public static Uri Root { get; } = new("/", UriKind.Relative);

    /// <summary>Scans and opens a package held in memory, which must not change while this is open.</summary>
    public static PackageIndex Open(ReadOnlyMemory<byte> file, XlsxLimits limits) => Open(new FileImage(file), limits);

    /// <summary>Scans and opens a package of which a part may still be read. The image belongs to the index then, and is disposed when the package is refused.</summary>
    public static PackageIndex Open(FileImage image, XlsxLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        Package? package = null;
        try
        {
            PackageScan.Check(image.Partial, limits, image.Need);
            try
            {
                package = Package.Open(image.OpenStream(), FileMode.Open, FileAccess.Read);
                return new PackageIndex(package, image, limits);
            }
            catch (Exception ex) when (IsPackageFailure(ex))
            {
                throw (Exception?)FileReadException.In(ex) ?? new XlsxFormatException();
            }
        }
        catch
        {
            Close(package);
            image.Dispose();
            throw;
        }
    }

    /// <summary>The content of a part, to be disposed by the caller.</summary>
    public Stream OpenPart(Uri part) => Open(part, readsAhead: false, CancellationToken.None);

    /// <summary>A limited reader over a part, see <see cref="LimitedReader"/>.</summary>
    public XmlReader CreateReader(Uri part, NameTable names) => LimitedReader.CreateReader(OpenPart(part), part.OriginalString, names, _limits);

    /// <summary>As <see cref="CreateReader"/>, for a part that is read ahead (<see cref="PartStream"/>), which does not disturb the others, until <paramref name="stop"/> is cancelled.</summary>
    public XmlReader CreateReaderAhead(Uri part, NameTable names, CancellationToken stop) =>
        LimitedReader.CreateReader(Open(part, readsAhead: true, stop), part.OriginalString, names, _limits);

    /// <summary>
    /// The relationships of a part by id. Read here and not by the package layer, which refuses all of them when one address is no URI it knows; such addresses are
    /// common in hyperlinks.
    /// </summary>
    public IReadOnlyDictionary<string, PartRelationship> Relationships(Uri part)
    {
        var own = PackUriHelper.GetRelationshipPartUri(part);
        if (!HasPart(own))
        {
            return new Dictionary<string, PartRelationship>();
        }

        using var reader = CreateReader(own, new NameTable());
        return RelationshipsIn(reader, own.OriginalString);
    }

    /// <summary>Whether there is a part of a name.</summary>
    public bool HasPart(Uri part)
    {
        lock (_gate)
        {
            return _package.PartExists(part);
        }
    }

    /// <summary>What a part of relationships says, by id.</summary>
    public static IReadOnlyDictionary<string, PartRelationship> RelationshipsIn(XmlReader reader, string partName)
    {
        var relationships = new Dictionary<string, PartRelationship>(StringComparer.Ordinal);
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Relationship" && reader.NamespaceURI == Names.PackageRelationships)
            {
                if (!relationships.TryAdd(reader.GetAttribute("Id") ?? string.Empty, RelationshipOf(reader)))
                {
                    throw XlsxFormatException.ForPart(partName);
                }
            }
        }

        return relationships;
    }

    /// <summary>The relationship element the reader stands on.</summary>
    public static PartRelationship RelationshipOf(XmlReader reader) =>
        new(reader.GetAttribute("Type") ?? string.Empty, reader.GetAttribute("Target") ?? string.Empty, reader.GetAttribute("TargetMode") == "External");

    /// <summary>A reader over the relationships of a part, which must have some, for a copy: it gives the comments too.</summary>
    public XmlReader CreateRelationshipReader(Uri part)
    {
        var own = PackUriHelper.GetRelationshipPartUri(part);
        return LimitedReader.CreateReader(OpenPart(own), own.OriginalString, new NameTable(), _limits, keepsComments: true);
    }

    /// <summary>Every part with its content type.</summary>
    public IReadOnlyList<(Uri Part, string ContentType)> Parts()
    {
        lock (_gate)
        {
            return [.. _package.GetParts().Select(part => (part.Uri, part.ContentType))];
        }
    }

    /// <summary>Whether a relationship of the workbook part names <paramref name="chain"/> as the calculation chain.</summary>
    public bool IsChain(PartRelationship relationship, Uri chain)
    {
        if (relationship.IsExternal || relationship.Type != Names.CalcChainType)
        {
            return false;
        }

        return PartNamed(Workbook, relationship) is { } part && PackUriHelper.ComparePartUri(part, chain) == 0;
    }

    /// <summary>The part an internal relationship of <paramref name="source"/> leads to, which must exist.</summary>
    public Uri TargetOf(Uri source, PartRelationship relationship) =>
        PartNamed(source, relationship) is { } target && HasPart(target) ? target : throw XlsxFormatException.ForPart(source.OriginalString);

    /// <summary>The name of the part an internal relationship of <paramref name="source"/> leads to, whether there is one or not; null when it is none a part can have.</summary>
    public static Uri? PartNamed(Uri source, PartRelationship relationship)
    {
        try
        {
            var target = PackUriHelper.ResolvePartUri(source, new Uri(relationship.Target, UriKind.RelativeOrAbsolute));

            // Refuses a name that no part can have.
            _ = PackUriHelper.CreatePartUri(target);
            return target;
        }
        catch (Exception ex) when (IsPackageFailure(ex))
        {
            return null;
        }
    }

    public void Dispose()
    {
        try
        {
            _package.Close();
        }
        finally
        {
            _image.Dispose();
        }
    }

    private static PackageKind KindOf(string contentType)
    {
        return Is(Names.WorkbookContentType) ? PackageKind.Workbook
            : Is(Names.MacroWorkbookContentType) ? PackageKind.MacroWorkbook
            : Is(Names.TemplateContentType) ? PackageKind.Template
            : Is(Names.MacroTemplateContentType) ? PackageKind.MacroTemplate
            : Is(Names.AddInContentType) ? PackageKind.AddIn
            : PackageKind.Other;

        bool Is(string type) => contentType.Equals(type, StringComparison.OrdinalIgnoreCase);
    }

    // What the package layer and the XML parts of its own raise for a file that is not as it should be.
    private static bool IsPackageFailure(Exception ex) => ex is InvalidDataException or IOException or XmlException or ArgumentException or FormatException
        or InvalidOperationException or NotSupportedException or OverflowException;

    private PartStream Open(Uri part, bool readsAhead, CancellationToken stop)
    {
        try
        {
            lock (_gate)
            {
                return new PartStream(_package.GetPart(part).GetStream(FileMode.Open, FileAccess.Read), _gate, readsAhead, stop);
            }
        }
        catch (Exception ex) when (IsPackageFailure(ex))
        {
            throw (Exception?)FileReadException.In(ex) ?? XlsxFormatException.ForPart(part.OriginalString);
        }
    }

    private static void Close(Package? package)
    {
        try
        {
            package?.Close();
        }
        catch (Exception ex) when (IsPackageFailure(ex))
        {
            // The failure that brought us here is the one to report.
        }
    }

    private bool IsOtherPart(Uri part) =>
        _sheets.Select(s => s.Part).Append(Workbook).Append(SharedStrings).Append(Styles)
            .Any(other => string.Equals(other?.OriginalString, part.OriginalString, StringComparison.OrdinalIgnoreCase));

    // A chain that is gone, or cannot be found, is no loss: Excel builds it again.
    private Uri? FindChain(Uri source, PackageRelationship relationship)
    {
        try
        {
            var chain = PackUriHelper.ResolvePartUri(source, relationship.TargetUri);

            // A save removes the chain, so it must be one and no other part that such a relationship names.
            return _package.PartExists(chain) && string.Equals(_package.GetPart(chain).ContentType, Names.CalcChainContentType, StringComparison.OrdinalIgnoreCase) ? chain : null;
        }
        catch (Exception ex) when (IsPackageFailure(ex))
        {
            return null;
        }
    }

    private Uri? Optional(Uri source, PackageRelationship relationship)
    {
        try
        {
            var part = PackUriHelper.ResolvePartUri(source, relationship.TargetUri);
            return _package.PartExists(part) ? part : null;
        }
        catch (Exception ex) when (IsPackageFailure(ex))
        {
            return null;
        }
    }

    private Uri Existing(Uri source, PackageRelationship relationship)
    {
        var part = PackUriHelper.ResolvePartUri(source, relationship.TargetUri);
        return _package.PartExists(part) ? part : throw XlsxFormatException.ForPart(part.OriginalString);
    }

    private Uri FindWorkbook(out PackagePart workbook)
    {
        var relationship = _package.GetRelationshipsByType(Names.OfficeDocumentType).FirstOrDefault(r => r.TargetMode == TargetMode.Internal);
        if (relationship is null)
        {
            throw _package.GetRelationshipsByType(Names.StrictOfficeDocumentType).Any()
                ? Strict()
                : new XlsxFormatException("The package holds no workbook.");
        }

        var uri = Existing(Root, relationship);
        workbook = _package.GetPart(uri);
        return uri;
    }

    private static XlsxFormatException Strict() => new("The workbook is in the Strict Open XML format, which is not supported.");

    // Fills the sheets and returns the active tab as the file names it.
    private int ReadWorkbook(PackagePart workbook)
    {
        var activeTab = -1;
        // Part names differ by more than case.
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var reader = CreateReader(Workbook, new NameTable());
        reader.MoveToContent();
        if (reader.NamespaceURI == Names.StrictMain)
        {
            throw Strict();
        }

        if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "workbook" || reader.NamespaceURI != Names.Main)
        {
            throw XlsxFormatException.ForPart(Workbook.OriginalString);
        }

        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != Names.Main)
            {
                continue;
            }

            if (reader.LocalName == "workbookView" && activeTab < 0)
            {
                activeTab = int.TryParse(reader.GetAttribute("activeTab"), NumberStyles.None, CultureInfo.InvariantCulture, out var tab) ? tab : 0;
            }
            else if (reader.LocalName == "sheet")
            {
                if (_sheets.Count == _limits.MaxEntries)
                {
                    throw new XlsxLimitException(XlsxLimitKind.Entries, Workbook.OriginalString);
                }

                var sheet = ReadSheet(reader, workbook);
                if (!targets.Add(sheet.Part.OriginalString))
                {
                    throw XlsxFormatException.ForPart(Workbook.OriginalString);
                }

                _sheets.Add(sheet);
            }
        }

        return _sheets.Count == 0 ? throw XlsxFormatException.ForPart(Workbook.OriginalString) : Math.Max(activeTab, 0);
    }

    private SheetPart ReadSheet(XmlReader reader, PackagePart workbook)
    {
        var attributes = new ElementAttributes(reader, Workbook.OriginalString);
        var (name, id) = (attributes.Take("name"), attributes.Take("id", Names.Relationships));
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(id) || !workbook.RelationshipExists(id))
        {
            throw XlsxFormatException.ForPart(Workbook.OriginalString);
        }

        var relationship = workbook.GetRelationship(id);
        if (relationship.TargetMode != TargetMode.Internal)
        {
            throw XlsxFormatException.ForPart(Workbook.OriginalString);
        }

        var visibility = attributes.Take("state") switch
        {
            "hidden" => SheetVisibility.Hidden,
            "veryHidden" => SheetVisibility.VeryHidden,
            _ => SheetVisibility.Visible,
        };
        return new SheetPart(EscapedText.Unescape(name), Existing(Workbook, relationship), visibility, relationship.RelationshipType)
        {
            Number = attributes.Take("sheetId"),
            RelationshipId = id,
            OtherAttributes = attributes.Rest(),
        };
    }
}
