using System.Buffers;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// The lists in the properties of the file that name its sheets and ranges (docProps/app.xml), which Excel writes anew with every save. Here they are written when the
/// sheets are others, and everything else in that part stays. Without lists of the usual form there is nothing to write.
/// </summary>
internal sealed class AppProperties
{
    private static readonly XNamespace s_main = Names.AppProperties;
    private static readonly XNamespace s_variants = Names.VariantTypes;

    // The headings are words of the language of the Excel that wrote the file, and so are the names it gives to print areas.
    private static readonly Words s_english = new("Worksheets", "Charts", "Named Ranges", "Print_Area", "Print_Titles");
    private static readonly Words s_german = new("Arbeitsblätter", "Diagramme", "Benannte Bereiche", "Druckbereich", "Drucktitel");

    // What stands in no name of a sheet that is written without quotation marks.
    private static readonly SearchValues<char> s_operators = SearchValues.Create(" '\"!,;:[]{}()+-*/^&=<>%#@");

    private readonly XDocument _document;
    private readonly IReadOnlyList<Group> _groups;

    private AppProperties(XDocument document, IReadOnlyList<Group> groups) => (_document, _groups) = (document, groups);

    /// <summary>The lists for the sheets of a workbook, null when the file has none that can be read.</summary>
    /// <param name="source">The file as it is.</param>
    /// <param name="sheets">The sheets of the new one.</param>
    /// <param name="workbook">The workbook, for its names.</param>
    public static AppProperties? Of(SaveSource source, IReadOnlyList<SheetPart> sheets, Workbook workbook)
    {
        if (source.Package.AppProperties is not { } part)
        {
            return null;
        }

        XDocument document;
        try
        {
            using var content = source.Package.OpenPart(part);
            document = Load(content, part.OriginalString, source.Limits);
        }
        catch (Exception ex) when (ex is XlsxFormatException or XlsxLimitException or XmlException or InvalidDataException)
        {
            return null;
        }

        return ReadGroups(document) is { } old && Arrange(old, source.Package.Sheets, sheets, workbook) is { } groups ? new AppProperties(document, groups) : null;
    }

    public void Write(Stream target)
    {
        var document = new XDocument(_document);
        var (headings, titles) = Vectors(document)!.Value;
        headings.ReplaceWith(Vector("variant", _groups.SelectMany(group => new[]
        {
            new XElement(s_variants + "variant", new XElement(s_variants + "lpstr", group.Heading)),
            new XElement(s_variants + "variant", new XElement(s_variants + "i4", group.Titles.Count.ToString(CultureInfo.InvariantCulture))),
        })));
        titles.ReplaceWith(Vector("lpstr", _groups.SelectMany(group => group.Titles).Select(title => new XElement(s_variants + "lpstr", EscapedText.Escape(title)))));
        using var writer = XmlWriter.Create(target, PartWriter.Settings);
        document.Save(writer);
    }

    /// <summary>Whether a written part has these lists, and everything else as it was.</summary>
    public bool Matches(Stream written, string partName, XlsxLimits limits)
    {
        var (before, after) = (new XDocument(_document), Load(written, partName, limits));
        if (ReadGroups(after) is not { } groups || !groups.SelectMany(group => group.Titles.Prepend(group.Heading)).SequenceEqual(_groups.SelectMany(group => group.Titles.Prepend(group.Heading))))
        {
            return false;
        }

        foreach (var (headings, titles) in new[] { Vectors(before)!.Value, Vectors(after)!.Value })
        {
            headings.Remove();
            titles.Remove();
        }

        return XNode.DeepEquals(before.Root, after.Root);
    }

    private static XDocument Load(Stream content, string partName, XlsxLimits limits)
    {
        using var reader = LimitedReader.CreateReader(content, partName, new NameTable(), limits, keepsComments: true);
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static XElement Vector(string type, IEnumerable<XElement> items)
    {
        var all = items.ToList();
        return new XElement(s_variants + "vector", new XAttribute("size", all.Count), new XAttribute("baseType", type), all);
    }

    private static (XElement Headings, XElement Titles)? Vectors(XDocument document) =>
        document.Root?.Element(s_main + "HeadingPairs")?.Element(s_variants + "vector") is { } headings
            && document.Root.Element(s_main + "TitlesOfParts")?.Element(s_variants + "vector") is { } titles ? (headings, titles) : null;

    private static List<Group>? ReadGroups(XDocument document)
    {
        if (Vectors(document) is not var (headings, titles))
        {
            return null;
        }

        var (pairs, all) = (headings.Elements().ToList(), titles.Elements().Select(title => EscapedText.Unescape(title.Value)).ToList());
        var groups = new List<Group>();
        var next = 0;
        for (var i = 0; i + 1 < pairs.Count; i += 2)
        {
            if (!int.TryParse(pairs[i + 1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count > all.Count - next)
            {
                return null;
            }

            groups.Add(new Group(pairs[i].Value, all.GetRange(next, count)));
            next += count;
        }

        return pairs.Count % 2 == 0 && next == all.Count ? groups : null;
    }

    /// <summary>
    /// The groups of the new file: the sheets of each kind under the heading that kind had, and the names. A kind that had none gets the word of the language of the others; when
    /// that is not known the kind is left out.
    /// </summary>
    private static List<Group>? Arrange(List<Group> old, IReadOnlyList<SheetPart> before, IReadOnlyList<SheetPart> after, Workbook workbook)
    {
        // Both lists come from the file, and each can be long: nothing here looks through one for each item of the other.
        var kinds = new Dictionary<IReadOnlyList<string>, Queue<string>>(SameNames.Instance);
        foreach (var (type, names) in NamesByType(before))
        {
            if (!kinds.TryGetValue(names, out var types))
            {
                kinds.Add(names, types = new Queue<string>());
            }

            types.Enqueue(type);
        }

        var headings = new List<(string Type, string Heading)>();
        string? ofNames = null;
        foreach (var group in old.Where(group => group.Titles.Count > 0))
        {
            if (kinds.TryGetValue(group.Titles, out var types) && types.TryDequeue(out var type))
            {
                headings.Add((type, group.Heading));
            }
            else
            {
                ofNames = group.Heading;
            }
        }

        var words = Array.Find([s_english, s_german], each => old.Exists(group => group.Heading == each.Sheets || group.Heading == each.Charts || group.Heading == each.Ranges));
        var listed = NamesByType(after);
        foreach (var type in listed.Keys.Except(headings.Select(each => each.Type), StringComparer.Ordinal).ToList())
        {
            if ((type == Names.WorksheetType ? words?.Sheets : type == Names.ChartsheetType ? words?.Charts : null) is { } heading)
            {
                headings.Insert(type == Names.WorksheetType ? 0 : headings.Count, (type, heading));
            }
        }

        var groups = headings.ConvertAll(each => new Group(each.Heading, listed.GetValueOrDefault(each.Type, [])));
        if ((ofNames ?? words?.Ranges) is { } last)
        {
            groups.Add(new Group(last, [.. workbook.Names.Select(name => TitleOf(name, workbook, words ?? s_english)).OfType<string>()]));
        }

        groups.RemoveAll(group => group.Titles.Count == 0);

        // Lists that name none of the sheets say less than the old ones.
        return groups.Count > 0 && headings.Count > 0 ? groups : null;
    }

    /// <summary>The names of the sheets of each kind, in their order.</summary>
    private static Dictionary<string, List<string>> NamesByType(IReadOnlyList<SheetPart> sheets) =>
        sheets.GroupBy(sheet => sheet.RelationshipType, sheet => sheet.Name, StringComparer.Ordinal).ToDictionary(kind => kind.Key, kind => kind.ToList(), StringComparer.Ordinal);

    /// <summary>A name as Excel lists it, null for one that it leaves out: one that is hidden, has lost its cells, or is no single range of a sheet, if it is none for printing.</summary>
    private static string? TitleOf(DefinedName name, Workbook workbook, Words words)
    {
        if (name.Hidden || name.Formula.Contains("#REF!", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var title = name.Name;
        if (title.StartsWith("_xlnm.", StringComparison.OrdinalIgnoreCase))
        {
            title = title["_xlnm.".Length..].ToUpperInvariant() switch
            {
                "PRINT_AREA" => words.PrintArea,
                "PRINT_TITLES" => words.PrintTitles,
                _ => null,
            };
        }
        else if (!IsRangeOfSheet(name.Formula))
        {
            title = null;
        }

        return title is not null && name.Sheet is { } sheet && workbook.TrySheet(sheet, out var own) ? Quoted(own.Name) + "!" + title : title;
    }

    // One sheet, in quotation marks or plain, and one range of it: no list of ranges, no span of sheets and no other file.
    private static bool IsRangeOfSheet(string formula)
    {
        var mark = formula.LastIndexOf('!');
        if (mark <= 0 || !RangeText.TryParse(formula.AsSpan(mark + 1), out _))
        {
            return false;
        }

        var sheet = formula.AsSpan(0, mark);
        if (sheet.Length > 2 && sheet[0] == '\'' && sheet[^1] == '\'')
        {
            // A quotation mark in the name is written twice, so a single one ends it.
            var name = sheet[1..^1].ToString().Replace("''", string.Empty, StringComparison.Ordinal);
            return name.AsSpan().IndexOfAny("'[]:") < 0;
        }

        return sheet.IndexOfAny(s_operators) < 0;
    }

    private static string Quoted(string sheet)
    {
        var isPlain = (char.IsLetter(sheet[0]) || sheet[0] == '_') && sheet.All(c => char.IsLetterOrDigit(c) || c is '_' or '.') && !CellRef.TryParse(sheet, out _) && !IsRowOrColumn(sheet);
        return isPlain ? sheet : new StringBuilder("'").Append(sheet.Replace("'", "''", StringComparison.Ordinal)).Append('\'').ToString();
    }

    // "R", "C2", "R1C1" and the like, which are references in the other notation.
    private static bool IsRowOrColumn(string sheet)
    {
        var rest = sheet.AsSpan();
        foreach (var letter in "RC")
        {
            if (rest.Length > 0 && char.ToUpperInvariant(rest[0]) == letter)
            {
                rest = rest[1..].TrimStart("0123456789");
            }
        }

        return rest.Length == 0;
    }

    /// <param name="Heading">As the file has it.</param>
    /// <param name="Titles">The names themselves; the file has them with the escapes of <see cref="EscapedText"/>, as it has the names of the sheets.</param>
    private sealed record Group(string Heading, IReadOnlyList<string> Titles);

    private sealed record Words(string Sheets, string Charts, string Ranges, string PrintArea, string PrintTitles);

    private sealed class SameNames : IEqualityComparer<IReadOnlyList<string>>
    {
        public static readonly SameNames Instance = new();

        public bool Equals(IReadOnlyList<string>? x, IReadOnlyList<string>? y) => x is not null && y is not null && x.SequenceEqual(y, StringComparer.Ordinal);

        public int GetHashCode(IReadOnlyList<string> obj)
        {
            var hash = new HashCode();
            foreach (var name in obj)
            {
                hash.Add(name, StringComparer.Ordinal);
            }

            return hash.ToHashCode();
        }
    }
}
