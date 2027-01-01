using System.Collections;
using System.Globalization;
using System.Xml;
using Raffica.Core.Saving;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>What the saves that took sheets out of the file leave for the next one. Nothing in it ever changes.</summary>
/// <param name="Original">The shared strings as they were when the file was opened; null while the file still has them like that.</param>
/// <param name="Removed">The sheets that were removed since then, also one that no file ever had.</param>
internal sealed record FormerTexts(KeptPart? Original, IReadOnlySet<SheetId> Removed)
{
    public static FormerTexts None { get; } = new(null, new HashSet<SheetId>());
}

/// <summary>
/// The shared strings of a file that a sheet was removed from. Their entries are never changed, as the sheets that are copied say them by their places; but those that no
/// cell has any more are emptied here, so that the texts of the removed sheet do not stay in the file. Every save makes this anew from the table of the opened file: an
/// undo brings cells back that say an entry, and so does a text that is typed again. Without a removed sheet the table is the one of the opened file, byte for byte.
/// All entries without a cell are emptied, not only those the sheet had last: nobody knows which texts it had before, in this file or through a cell that was moved there.
/// </summary>
internal sealed class SharedStringsWriter
{
    private const string Root = "sst";
    private const string Item = "si";
    private const int NodesBetweenQuestions = 4096;

    private readonly SaveSource _source;
    private readonly Uri? _part;
    private readonly HashSet<SheetId> _removed;
    private readonly BitArray _used = new(1024);
    private readonly bool _isAnyEmptied;
    private readonly CancellationToken _token;

    /// <param name="source">The file as it is.</param>
    /// <param name="workbook">The workbook to save.</param>
    /// <param name="list">The sheets of the new file.</param>
    /// <param name="written">Those that are written from the model. The parts of the others are read for the entries their cells say.</param>
    /// <param name="token">Asked between two pieces of the work.</param>
    /// <exception cref="SaveFailureException">The table or the part of a sheet cannot be read, so nobody knows what may be emptied.</exception>
    public SharedStringsWriter(SaveSource source, Workbook workbook, SheetListing list, IReadOnlyList<Worksheet> written, CancellationToken token)
    {
        (_source, _part, _token) = (source, source.Package.SharedStrings, token);
        _removed = [.. source.Texts.Removed, .. source.Sheets, .. workbook.Changes.OfType<RecordedRemoval>().Select(removal => removal.Sheet)];
        _removed.ExceptWith(workbook.Sheets.Select(sheet => sheet.Id));
        if (_part is null || _removed.Count == 0)
        {
            return;
        }

        try
        {
            var fromModel = written.ToHashSet();
            foreach (var sheet in workbook.Sheets)
            {
                if (fromModel.Contains(sheet))
                {
                    AddUsed(sheet.Cells, workbook.Strings);
                }
                else
                {
                    AddUsed(list.Of(sheet.Id).Part);
                }
            }

            // All of it, so that what cannot be read is found before anything is written.
            _isAnyEmptied = HasUnused();
        }
        catch (Exception ex) when (ex is XlsxFormatException or XlsxLimitException or InvalidDataException or XmlException)
        {
            // Without an inner exception, whose message could hold content.
            throw new SaveFailureException(SaveFailureReason.WriteFailed, "The texts of a removed sheet could not be told from those of the others.");
        }
    }

    /// <summary>Whether the table of the new file is another one than that of the file.</summary>
    public bool IsWritten => _part is not null && (_isAnyEmptied || _source.Texts.Original is not null);

    /// <summary>Writes the table.</summary>
    public void Write(Stream stream)
    {
        if (!_isAnyEmptied)
        {
            using var original = OpenOriginal();
            original.CopyTo(stream);
            return;
        }

        // Without the comments, which can say anything.
        using var reader = CreateReader(OpenOriginal());
        using var writer = XmlWriter.Create(stream, PartWriter.Settings);
        var index = 0;
        PackageXml.Copy(reader, writer, Replace, () => { });

        bool Replace(XmlReader child)
        {
            _token.ThrowIfCancellationRequested();
            if (!child.IsMain(Item) || IsUsed(index++))
            {
                return false;
            }

            writer.WriteStartElement(child.Prefix, Item, Names.Main);
            writer.WriteStartElement(child.Prefix, "t", Names.Main);
            writer.WriteEndElement();
            writer.WriteEndElement();
            return true;
        }
    }

    /// <summary>The bytes the table must have, null when it is written anew and <see cref="Matches"/> looks at it.</summary>
    public Stream? OpenExpected() => _isAnyEmptied ? null : OpenOriginal();

    /// <summary>Whether a written table has every entry of the opened file at its place: as it was there when a cell says it, and else empty. What else is in it is the same too.</summary>
    public bool Matches(Stream written)
    {
        var pool = new StringPool();
        using var before = CreateReader(OpenOriginal());
        using var after = CreateReader(written);
        using var itemsBefore = new StringItemReader(pool, PartName);
        using var itemsAfter = new StringItemReader(pool, PartName);
        using var others = new XmlCapture(PartName);
        before.MoveToRoot(Root, PartName);
        after.MoveToRoot(Root, PartName);
        if (!Attributes(before).SequenceEqual(Attributes(after)))
        {
            return false;
        }

        // An empty table has no child either way.
        before.Enter();
        after.Enter();
        var index = 0;
        while (before.NextChild(0))
        {
            _token.ThrowIfCancellationRequested();
            if (!after.NextChild(0) || before.IsMain(Item) != after.IsMain(Item))
            {
                return false;
            }

            bool isSame;
            if (!before.IsMain(Item))
            {
                isSame = others.Take(before) == others.Take(after);
            }
            else if (IsUsed(index++))
            {
                isSame = itemsBefore.ReadShared(before, 0) == itemsAfter.ReadShared(after, 0);
            }
            else
            {
                before.Skip();
                isSame = itemsAfter.ReadShared(after, 0) == new PooledText(string.Empty, null, 0);
            }

            if (!isSame)
            {
                return false;
            }
        }

        return !after.NextChild(0);
    }

    /// <summary>What the next save has to know when this one is done. Reads the table, if it is the first one that is not kept as it was.</summary>
    /// <exception cref="InvalidDataException">It cannot be read.</exception>
    public FormerTexts Keep() => new(_isAnyEmptied ? _source.Texts.Original ?? KeptPart.Of(OpenOriginal()) : null, _removed);

    private string PartName => _part!.OriginalString;

    private Stream OpenOriginal() => _source.Texts.Original?.Open() ?? _source.OpenPart(_part!);

    private XmlReader CreateReader(Stream table) => LimitedReader.CreateReader(table, PartName, new NameTable(), _source.Limits);

    /// <summary>Those of the element the reader stands on, declarations included. The reader stays.</summary>
    private static List<RawAttr> Attributes(XmlReader reader)
    {
        var attributes = new List<RawAttr>();
        for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
        {
            attributes.Add(ElementAttributes.Raw(reader));
        }

        reader.MoveToElement();
        return attributes;
    }

    private bool IsUsed(int index) => index < _used.Length && _used[index];

    private void AddUsed(long index)
    {
        // What a file says is no reason to take memory: no table has more entries than this.
        if (index < 0 || index >= _source.Limits.MaxSharedStrings)
        {
            return;
        }

        if (index >= _used.Length)
        {
            _used.Length = (int)Math.Min(_source.Limits.MaxSharedStrings, Math.Max(index + 1, 2L * _used.Length));
        }

        _used[(int)index] = true;
    }

    private void AddUsed(CellStore cells, StringPool strings)
    {
        for (var col = 0; col < cells.ColumnCount; col++)
        {
            foreach (var block in cells.ColumnAt(col)?.Blocks ?? [])
            {
                _token.ThrowIfCancellationRequested();
                if (block?.Codes is not { } codes)
                {
                    continue;
                }

                for (var i = 0; i < codes.Length; i++)
                {
                    if (block.Kinds[i] == (byte)CellKind.Text)
                    {
                        AddUsed(strings.SharedIndexOf(codes[i]));
                    }
                }
            }
        }
    }

    /// <summary>Adds the entries that the cells in the part of a sheet say. One that is not understood says none, and no reader finds a text in it.</summary>
    private void AddUsed(Uri sheet)
    {
        using var reader = _source.CreateReader(sheet, new NameTable());
        var text = new TextBuffer(sheet.OriginalString);
        var cell = -1;
        for (var nodes = 1; !reader.EOF; nodes++)
        {
            if (nodes % NodesBetweenQuestions == 0)
            {
                _token.ThrowIfCancellationRequested();
            }

            if (reader.NodeType == XmlNodeType.Element)
            {
                if (reader.Depth <= cell)
                {
                    cell = -1;
                }

                if (cell < 0 && reader.IsMain("c") && reader.GetAttribute("t") == "s")
                {
                    cell = reader.Depth;
                }
                else if (reader.Depth == cell + 1 && cell >= 0 && reader.IsMain("v"))
                {
                    // Goes behind the element.
                    var value = TextBuffer.WithoutOuterSpace(text.ReadElement(reader, CellLimits.RawText, XlsxLimitKind.CellText));
                    if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
                    {
                        AddUsed(index);
                    }

                    continue;
                }
            }

            reader.Read();
        }
    }

    private bool HasUnused()
    {
        using var reader = CreateReader(OpenOriginal());
        reader.MoveToRoot(Root, PartName);
        reader.Enter();
        var (index, hasUnused) = (0, false);
        while (reader.NextChild(0))
        {
            _token.ThrowIfCancellationRequested();
            if (reader.IsMain(Item))
            {
                hasUnused |= !IsUsed(index++);
            }

            reader.Skip();
        }

        return hasUnused;
    }
}
