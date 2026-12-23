using System.IO.Compression;
using System.Xml;

namespace SheetsCorpus;

/// <summary>
/// Decides which feature tags a file has, from the elements of its parts alone and with nothing of our libraries. A part is known by its root element, whatever its
/// name. The rules that are not plain from the tag: <c>values</c> is a cell with a number, a logical value or an error; <c>array-formulas</c> an array formula that is
/// not a dynamic one, <c>dynamic-arrays</c> one with cell metadata in a file that describes dynamic arrays; <c>styles</c> more than one cell format;
/// <c>number-formats</c> a number format of the file's own; <c>macros</c> a VBA project.
/// </summary>
internal static class FeatureDetector
{
    /// <summary>The tags of a file; an <see cref="InvalidDataException"/> or <see cref="XmlException"/> when it is no package.</summary>
    public static IReadOnlySet<string> Detect(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (CorpusEntry.IsCsv(path))
        {
            found.Add("csv");
            return found;
        }

        var scan = new Scan(found);
        using var archive = ZipFile.OpenRead(path);
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase))
            {
                found.Add("macros");
            }
            else if (entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                using var stream = entry.Open();
                using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                scan.Read(reader);
            }
        }

        scan.Finish();
        return found;
    }

    private sealed class Scan(HashSet<string> found)
    {
        private string _root = string.Empty;
        private string _cellType = "n";
        private bool _cellHasMetadata;
        private bool _hasMetadataFormula;
        private bool _describesDynamicArrays;
        private int _formats;

        public void Read(XmlReader reader)
        {
            (_root, _formats) = (string.Empty, 0);
            var isInFormats = false;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "cellXfs")
                {
                    isInFormats = false;
                }

                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                if (_root.Length == 0)
                {
                    _root = reader.LocalName;
                    AddIf(_root == "chartSpace", "charts");
                    AddIf(_root == "pivotTableDefinition", "pivot-tables");
                    AddIf(_root == "table", "tables");
                }

                isInFormats |= reader.LocalName == "cellXfs" && !reader.IsEmptyElement;
                _formats += isInFormats && reader.LocalName == "xf" ? 1 : 0;
                Element(reader);
            }

            AddIf(_formats > 1, "styles");
        }

        /// <summary>What needs two parts to tell.</summary>
        public void Finish() => AddIf(_hasMetadataFormula, _describesDynamicArrays ? "dynamic-arrays" : "array-formulas");

        private void Element(XmlReader reader)
        {
            var name = reader.LocalName;
            switch (_root)
            {
                case "worksheet":
                    SheetElement(reader, name);
                    break;
                case "workbook":
                    AddIf(name == "definedName", "defined-names");
                    AddIf(name == "workbookPr" && reader.GetAttribute("date1904") is "1" or "true", "date1904");
                    break;
                case "sst":
                    AddIf(name == "r", "rich-text");
                    break;
                case "styleSheet":
                    AddIf(name == "numFmt", "number-formats");
                    break;
                case "metadata":
                    _describesDynamicArrays |= name == "dynamicArrayProperties";
                    break;
                case "calcChain":
                    AddIf(name == "c", "calc-chain");
                    break;
                case "comments":
                    AddIf(name == "comment", "comments");
                    break;
                case "wsDr":
                    AddIf(name == "pic", "pictures");
                    break;
            }
        }

        private void SheetElement(XmlReader reader, string name)
        {
            switch (name)
            {
                case "c":
                    (_cellType, _cellHasMetadata) = (reader.GetAttribute("t") ?? "n", reader.GetAttribute("cm") is not (null or "0"));
                    break;
                case "v":
                    AddIf(_cellType is "n" or "b" or "e", "values");
                    AddIf(_cellType == "s", "shared-strings");
                    break;
                case "is":
                    found.Add("inline-strings");
                    break;
                case "r":
                    found.Add("rich-text");
                    break;
                case "f":
                    found.Add("formulas");
                    var type = reader.GetAttribute("t");
                    AddIf(type == "shared", "shared-formulas");
                    AddIf(type == "array" && !_cellHasMetadata, "array-formulas");
                    _hasMetadataFormula |= type == "array" && _cellHasMetadata;
                    break;
                case "pane":
                    AddIf(reader.GetAttribute("state") is "frozen" or "frozenSplit", "frozen-panes");
                    break;
                case "col":
                    AddIf(reader.GetAttribute("width") is not null, "column-widths");
                    break;
                case "mergeCell":
                    found.Add("merged-cells");
                    break;
                case "cfRule":
                    found.Add("conditional-formats");
                    break;
                case "dataValidation":
                    found.Add("data-validation");
                    break;
                case "hyperlink":
                    found.Add("hyperlinks");
                    break;
            }
        }

        private void AddIf(bool holds, string tag)
        {
            if (holds)
            {
                found.Add(tag);
            }
        }
    }
}
