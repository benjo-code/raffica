using System.Globalization;
using System.IO.Packaging;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// Gives new sheets the number that a file knows them by, as Excel does: one more than the highest that was ever given, so that no sheet gets that of a deleted one. It
/// follows from the id of the sheet, which is given in the same way, so a sheet that comes back has the number it had.
/// </summary>
/// <param name="Highest">The highest number in the file as it was opened.</param>
/// <param name="Last">The last id that was given then.</param>
internal sealed record SheetNumbers(int Highest, SheetId Last)
{
    /// <summary>Excel has no higher ones.</summary>
    private const int Most = 65534;

    public static SheetNumbers Of(PackageIndex package, SheetId last) => new(package.Sheets.Select(sheet => NumberOf(sheet.Number)).Append(0).Max(), last);

    /// <param name="sheet">A sheet that the file does not have.</param>
    /// <param name="used">The numbers of all others.</param>
    public string Of(SheetId sheet, IEnumerable<string?> used)
    {
        var number = (long)Highest + sheet.Value - Last.Value;
        if (number is < 1 or > Most)
        {
            var taken = used.Select(NumberOf).ToHashSet();
            number = Enumerable.Range(1, Most).First(each => !taken.Contains(each));
        }

        return number.ToString(CultureInfo.InvariantCulture);
    }

    private static int NumberOf(string? number) => int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;
}

/// <summary>
/// The file a save starts from: its bytes, its parts and the sheets they belong to. The parts that earlier saves took out with a sheet can be read here like those of the
/// file, for a sheet that comes back.
/// </summary>
/// <param name="Image">The bytes.</param>
/// <param name="Package">The parts.</param>
/// <param name="Limits">The limits it is read with.</param>
/// <param name="Sheets">The sheet of the workbook for each of <see cref="PackageIndex.Sheets"/>, in the order of the file.</param>
internal sealed record SaveSource(FileImage Image, PackageIndex Package, XlsxLimits Limits, IReadOnlyList<SheetId> Sheets)
{
    private readonly Dictionary<SheetId, int> _places = Sheets.Index().ToDictionary(each => each.Item, each => each.Index);

    /// <summary>The sheets that are not in the file any more, with their parts.</summary>
    public FormerParts Former { get; init; } = FormerParts.None;

    /// <summary>What is left of the texts that only removed sheets had.</summary>
    public FormerTexts Texts { get; init; } = FormerTexts.None;

    public SheetNumbers Numbers { get; init; } = SheetNumbers.Of(Package, new SheetId(Sheets.Max(sheet => sheet.Value)));

    /// <summary>The sheet that is active in the file.</summary>
    public SheetId ActiveSheet => Sheets[Package.ActiveTab];

    /// <summary>All of the file; waits until it was read.</summary>
    public ReadOnlyMemory<byte> Bytes => Image.All();

    /// <summary>The sheets of the file and those that are not in it any more.</summary>
    public IEnumerable<SheetId> KnownSheets => Sheets.Concat(Former.Sheets.Keys);

    /// <summary>What the file says of a sheet, null for one that it does not have.</summary>
    public SheetPart? Find(SheetId sheet) => _places.TryGetValue(sheet, out var place) ? Package.Sheets[place] : null;

    /// <summary>What the file says or said of a sheet, null for one that it never had.</summary>
    public SheetPart? Describe(SheetId sheet) => Find(sheet) ?? Former.Sheets.GetValueOrDefault(sheet);

    /// <summary>The names of all entries, those of the parts that are not in the file any more included: none of them is given to a new part.</summary>
    public EntryNames ReadNames()
    {
        var names = new EntryNames(Bytes);
        foreach (var part in Former.Parts)
        {
            names.Add(part.Entry);
        }

        return names;
    }

    /// <summary>Every part with its content type.</summary>
    public IEnumerable<(Uri Part, string ContentType)> Parts() =>
        Package.Parts().Concat(Former.Parts.Select(part => (new Uri("/" + part.Entry, UriKind.Relative), part.ContentType)));

    public bool Exists(Uri part) => Package.HasPart(part) || Former.Find(part.OriginalString) is not null;

    /// <summary>The content of a part, to be disposed by the caller.</summary>
    public Stream OpenPart(Uri part) => FormerOnly(part) is { } former ? former.Content.Open() : Package.OpenPart(part);

    public XmlReader CreateReader(Uri part, NameTable names) => LimitedReader.CreateReader(OpenPart(part), part.OriginalString, names, Limits);

    /// <summary>The relationships of a part by id.</summary>
    public IReadOnlyDictionary<string, PartRelationship> Relationships(Uri part)
    {
        var own = PackUriHelper.GetRelationshipPartUri(part);
        if (FormerOnly(own) is null)
        {
            return Package.Relationships(part);
        }

        using var reader = CreateReader(own, new NameTable());
        return PackageIndex.RelationshipsIn(reader, own.OriginalString);
    }

    /// <summary>A reader over the relationships of a part, which must have some, for a copy: it gives the comments too.</summary>
    public XmlReader CreateRelationshipReader(Uri part)
    {
        var own = PackUriHelper.GetRelationshipPartUri(part);
        return LimitedReader.CreateReader(OpenPart(own), own.OriginalString, new NameTable(), Limits, keepsComments: true);
    }

    /// <summary>The part an internal relationship of <paramref name="source"/> leads to, which must exist.</summary>
    public Uri TargetOf(Uri source, PartRelationship relationship) =>
        PackageIndex.PartNamed(source, relationship) is { } target && Exists(target) ? target : throw XlsxFormatException.ForPart(source.OriginalString);

    // What is in the file goes before what was.
    private FormerPart? FormerOnly(Uri part) => Former.Parts.Count == 0 || Package.HasPart(part) ? null : Former.Find(part.OriginalString);
}
