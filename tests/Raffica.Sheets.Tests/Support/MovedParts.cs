using System.Text;
using System.Xml;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;
using Raffica.Sheets.Xlsx.Writing;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Support;

/// <summary>
/// What a save would make of the parts that belong to cells or read them, without one: the workbook stays as it is, and every change since the file was opened is followed
/// from the start, as for a copy, which begins with nothing read.
/// </summary>
internal sealed class MovedParts
{
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);

    /// <param name="content">The file.</param>
    /// <param name="workbook">Its workbook, which was not saved since.</param>
    public MovedParts(byte[] content, Workbook workbook)
    {
        var image = new FileImage(content);
        using var package = PackageIndex.Open(image, XlsxLimits.Default);
        var source = new SaveSource(image, package, XlsxLimits.Default, [.. package.Sheets.Select((_, i) => Nth(i))]);
        foreach (var part in new MovingParts().Plan(source, new EntryNames(source.Bytes), _ => true, workbook, ShiftedParts.None, out _, TestContext.Current.CancellationToken))
        {
            using var written = new MemoryStream();
            part.Write(written);
            _texts.Add(part.Name, Encoding.UTF8.GetString(written.ToArray()));

            // The guard of a save reads it back.
            written.Position = 0;
            using var original = part.Original.Open();
            Assert.True(part.Places!.Matches(original, written, part.Items), part.Name);
        }
    }

    public IEnumerable<string> Names => _texts.Keys;

    public string this[string part] => _texts[part];

    public XmlDocument Load(string part)
    {
        var document = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
        document.LoadXml(_texts[part]);
        return document;
    }

    /// <summary>The texts of the elements with a name.</summary>
    public string[] Texts(string part, params string[] names) =>
        [.. Load(part).GetElementsByTagName("*").OfType<XmlElement>().Where(each => names.Contains(each.LocalName)).Select(each => each.InnerText)];
}
