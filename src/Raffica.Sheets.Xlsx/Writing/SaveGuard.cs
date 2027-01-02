using System.IO.Compression;
using System.Xml;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// Compares a written file with the one the save started from and with the workbook, before it takes the place of the target. Whatever the plan does not explain is an
/// <see cref="XlsxSaveException"/>: an entry that is not rewritten must have every byte it had, one that is must read back as the workbook, and each of the entries in
/// between may differ in the one thing it was rewritten for. What was wrong in the opened file already (a relationship into nothing, an entry without a content type)
/// does not stop a save. The list of sheets is looked at first: whatever else is compared, goes by it.
/// </summary>
internal sealed class SaveGuard : IDisposable
{
    private const string RelationshipsSuffix = ".rels";

    private readonly SavePlan _plan;
    private readonly SaveSource _before;

    // The written file as the reader sees it, null for a copy, which is not read back.
    private readonly PackageIndex? _afterPackage;
    private readonly EntryNames _beforeNames;
    private readonly EntryNames _afterNames;
    private readonly ZipArchive _beforeZip;
    private readonly ZipArchive _afterZip;
    private readonly CancellationToken _token;

    // The entries by what they hold.
    private readonly string _workbook;
    private readonly string _workbookRelationships;
    private readonly string? _styles;
    private readonly HashSet<string> _sheets;
    private readonly HashSet<string> _sheetRelationships;

    private SaveGuard(SavePlan plan, SaveSource before, ZipArchive after, PackageIndex? afterPackage, CancellationToken token)
    {
        (_plan, _before, _afterZip, _afterPackage, _token) = (plan, before, after, afterPackage, token);
        (_beforeZip, _afterNames) = (PackageWriter.OpenRead(before.Bytes), new EntryNames(after));
        _beforeNames = new EntryNames(_beforeZip);
        _workbook = _beforeNames.Of(before.Package.Workbook);
        _workbookRelationships = _beforeNames.RelationshipsOf(before.Package.Workbook).Name;
        _styles = before.Package.Styles is { } styles ? _beforeNames.Of(styles) : plan.FirstStyles;
        _sheets = plan.Sheets.Select(sheet => plan.EntryOf(sheet.Id)).ToHashSet(StringComparer.Ordinal);
        _sheetRelationships = plan.Sheets.Select(sheet => plan.RelationshipsOf(sheet.Id)).ToHashSet(StringComparer.Ordinal);
    }

    /// <param name="plan">What the save was to do.</param>
    /// <param name="before">The file it started from.</param>
    /// <param name="after">The written file.</param>
    /// <param name="workbook">The workbook as it is after the plan was made.</param>
    /// <param name="token">Asked between two pieces of the work.</param>
    /// <exception cref="XlsxSaveException">The written file is not what the save was to write.</exception>
    public static void Check(SavePlan plan, SaveSource before, SaveSource after, Workbook workbook, CancellationToken token)
    {
        using var guard = new SaveGuard(plan, before, PackageWriter.OpenRead(after.Bytes), after.Package, token);
        guard.CheckEntries();
        guard.CheckModel(workbook, after);
    }

    /// <summary>
    /// The check of a copy, which is made again and again beside the work of the user: all of <see cref="Check"/> but for what a reader makes of the written file. Of
    /// the parts that are written from the workbook it finds that they are whole and well-formed.
    /// </summary>
    /// <param name="plan">What was to be written.</param>
    /// <param name="before">The file it started from.</param>
    /// <param name="written">The written file; is read from its beginning and stays open.</param>
    /// <param name="token">Asked between two pieces of the work.</param>
    /// <exception cref="XlsxSaveException">The written file is not what was to be written.</exception>
    public static void CheckCopy(SavePlan plan, SaveSource before, Stream written, CancellationToken token)
    {
        written.Position = 0;
        SaveGuard? guard = null;
        try
        {
            Guarded(XlsxSaveProblem.PartsChanged, string.Empty, () => guard = new SaveGuard(plan, before, new ZipArchive(written, ZipArchiveMode.Read, leaveOpen: true), null, token));
            guard!.CheckEntries();
            foreach (var entry in guard._afterZip.Entries.Where(entry => plan.Replace.ContainsKey(entry.FullName) && guard.IsModelPart(entry.FullName)))
            {
                Guarded(XlsxSaveProblem.ModelNotReadable, entry.FullName, () => guard.ReadToEnd(entry));
            }
        }
        finally
        {
            guard?.Dispose();
        }
    }

    public void Dispose()
    {
        _beforeZip.Dispose();
        _afterZip.Dispose();
    }

    private static XlsxSaveException Changed(string entry) => new(XlsxSaveProblem.PartsChanged, entry);

    /// <summary>Does a check for which something unreadable is a failure. The exceptions of the readers are replaced, as they can hold content.</summary>
    private static void Guarded(XlsxSaveProblem problem, string entry, Action check)
    {
        try
        {
            check();
        }
        catch (Exception ex) when (ex is XlsxFormatException or XlsxLimitException or InvalidDataException or XmlException)
        {
            throw new XlsxSaveException(problem, entry);
        }
    }

    private void CheckEntries()
    {
        CheckOrder();
        Guarded(XlsxSaveProblem.ModelNotReadable, _workbook, CheckSheets);
        foreach (var entry in _afterZip.Entries)
        {
            _token.ThrowIfCancellationRequested();
            Guarded(XlsxSaveProblem.PartsChanged, entry.FullName, () => CheckEntry(entry));
        }

        Guarded(XlsxSaveProblem.PartsChanged, EntryNames.ContentTypes, CheckContentTypes);
        CheckTargets();
    }

    private void ReadToEnd(ZipArchiveEntry entry)
    {
        using var reader = LimitedReader.CreateReader(entry.Open(), entry.FullName, new NameTable(), _before.Limits);
        for (var nodes = 1; reader.Read(); nodes++)
        {
            if (nodes % 4096 == 0)
            {
                _token.ThrowIfCancellationRequested();
            }
        }
    }

    /// <summary>The written list has the sheets of the workbook in its order, each with the number, state and relationship it must have, and its part is there.</summary>
    private void CheckSheets()
    {
        if (!_plan.Replace.ContainsKey(_workbook))
        {
            if (_plan.List.IsChanged)
            {
                throw Changed(_workbook);
            }

            return;
        }

        var left = new Queue<SheetPart>(_plan.List.Sheets);
        using var reader = LimitedReader.CreateReader(_afterZip.GetEntry(_workbook)!.Open(), _workbook, new NameTable(), _before.Limits);
        while (reader.Read())
        {
            if (!reader.IsMain(SheetListWriter.Item) || reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (!left.TryDequeue(out var sheet)
                || EscapedText.Unescape(reader.GetAttribute("name") ?? string.Empty) != sheet.Name
                || reader.GetAttribute("sheetId") != sheet.Number
                || reader.GetAttribute("state") is var state && (state == "visible" ? null : state) != SheetListWriter.StateOf(sheet.Visibility)
                || reader.GetAttribute("id", Names.Relationships) != sheet.RelationshipId
                || _afterNames.Find(sheet.Part.OriginalString) is null)
            {
                throw new XlsxSaveException(XlsxSaveProblem.ModelNotReadable, _workbook);
            }
        }

        if (left.Count > 0)
        {
            throw new XlsxSaveException(XlsxSaveProblem.ModelNotReadable, _workbook);
        }
    }

    /// <summary>
    /// The entries of the file in their order without the removed ones, which can only be the calculation chain and what went with a removed sheet, and the added ones behind
    /// them.
    /// </summary>
    private void CheckOrder()
    {
        var chain = _before.Package.CalcChain is { } part ? _beforeNames.Of(part) : null;
        if (_plan.Remove.FirstOrDefault(name => name != chain && !_plan.List.Removed.Contains(name)) is { } removed)
        {
            throw Changed(removed);
        }

        var old = _beforeZip.Entries.Select(e => e.FullName).ToList();
        var known = old.ToHashSet(StringComparer.Ordinal);
        var expected = old.Where(name => !_plan.Remove.Contains(name)).Concat(_plan.Replace.Keys.Where(name => !known.Contains(name)).Order(StringComparer.Ordinal)).ToList();
        var found = _afterZip.Entries.Select(e => e.FullName).ToList();
        for (var i = 0; i < Math.Max(expected.Count, found.Count); i++)
        {
            if (i >= expected.Count || i >= found.Count || expected[i] != found[i])
            {
                throw Changed(i < expected.Count ? expected[i] : found[i]);
            }
        }
    }

    private void CheckEntry(ZipArchiveEntry entry)
    {
        var name = entry.FullName;
        if (!_plan.Replace.ContainsKey(name))
        {
            using var expected = _beforeZip.GetEntry(name)!.Open();
            CheckSame(expected, entry);
        }
        else if (EntryNames.AreSame(name, EntryNames.ContentTypes))
        {
            var gone = _plan.Remove.Concat(_plan.AddedTypes.Keys).Select(Uri.UnescapeDataString).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var types = _plan.AddedTypes.ToDictionary();
            CheckChildren(
                name,
                null,
                child => child.Name == "Override" && gone.Contains(Uri.UnescapeDataString(child.PartName).TrimStart('/')),
                child => child.Name == "Override" && types.Remove(child.PartName.TrimStart('/'), out var type) && child.ContentType == type);
            if (types.Count > 0)
            {
                throw Changed(name);
            }
        }
        else if (name == _workbookRelationships)
        {
            var added = _plan.AddedRelationships.ToDictionary(relationship => relationship.Id);
            CheckChildren(
                name,
                null,
                child => _plan.List.IsOfRemoved(child.Relationship) || (_plan.Remove.Count > 0 && _before.Package.CalcChain is { } chain && _plan.Remove.Contains(_beforeNames.Of(chain)) && _before.Package.IsChain(child.Relationship, chain)),
                child => child.Name == "Relationship" && added.Remove(child.Id, out var relationship)
                    && child.Relationship == new PartRelationship(relationship.Type, relationship.Target, relationship.IsExternal));
            if (added.Count > 0)
            {
                throw Changed(name);
            }
        }
        else if (_sheetRelationships.Contains(name))
        {
            CheckChildren(name, _before.Former.Find(name), _ => false, child => child is { Name: "Relationship", Relationship: { IsExternal: true, Type: Names.HyperlinkType } });
        }
        else if (name == _plan.SharedStrings)
        {
            CheckTexts(entry);
        }
        else if (_plan.Selected.TryGetValue(name, out var copy))
        {
            CheckSelected(entry, copy);
        }
        else if (_plan.Moved.TryGetValue(name, out var moved))
        {
            CheckMoved(entry, moved);
        }
        else if (_plan.Properties is { } properties && name == properties.Entry)
        {
            if (!properties.Lists.Matches(entry.Open(), name, _before.Limits))
            {
                throw Changed(name);
            }
        }
        else if (!IsModelPart(name))
        {
            if (!_plan.List.Restored.TryGetValue(name, out var former))
            {
                throw Changed(name);
            }

            using var expected = former.Content.Open();
            CheckSame(expected, entry);
        }
    }

    /// <summary>
    /// The shared strings after a sheet was removed: no entry has another place, one that the plan counts as used is what it was, and every other one is empty. Which are
    /// used is not found out again: here the plan is believed. In a save <see cref="CheckModel"/> then compares the texts of the cells that were written from the model.
    /// </summary>
    private void CheckTexts(ZipArchiveEntry entry)
    {
        using var expected = _plan.Texts.OpenExpected();
        if (expected is not null)
        {
            CheckSame(expected, entry);
        }
        else if (!_plan.Texts.Matches(entry.Open()))
        {
            throw Changed(entry.FullName);
        }
    }

    /// <summary>Whether <see cref="CheckModel"/> reads an entry; the part of a table is read with its sheet.</summary>
    private bool IsModelPart(string name) =>
        name == _workbook || name == _styles || _sheets.Contains(name) || _plan.Tables.Contains(name);

    private void CheckSame(Stream expected, ZipArchiveEntry entry)
    {
        using var actual = new Matching(entry.Open(), entry.FullName, _token);
        expected.CopyTo(actual);
        actual.Finish();
    }

    /// <summary>A sheet that was only selected or not: a reader finds just that in the view of the first window, and every other byte is the one of the file.</summary>
    private void CheckSelected(ZipArchiveEntry entry, SelectedCopy copy)
    {
        if (_afterPackage is not null)
        {
            var head = SheetHead.Read(_afterPackage.OpenPart(copy.Part), copy.Part.OriginalString, _before.Limits);
            if (head is null || head.IsSelected != copy.IsSelected || !head.OtherAttributes.SequenceEqual(copy.Head.OtherAttributes))
            {
                throw Changed(entry.FullName);
            }
        }

        using var part = _before.OpenPart(copy.Part);
        using var actual = new Matching(entry.Open(), entry.FullName, _token);
        copy.Head.Write(actual, part, copy.IsSelected, _token);
        actual.Finish();
    }

    /// <summary>A part with notes, pictures or a chart: what it was before any cell moved, with the places the plan has for it, or just that.</summary>
    private void CheckMoved(ZipArchiveEntry entry, MovedPart part)
    {
        using var original = part.Original.Open();
        if (part.Places is null)
        {
            CheckSame(original, entry);
            return;
        }

        using var written = entry.Open();
        if (!part.Places.Matches(original, written, part.Items))
        {
            throw Changed(entry.FullName);
        }
    }

    /// <summary>
    /// Compares the elements of a part that lists something: those of the file in their order without the ones that must be gone, and behind them only what may be added.
    /// The part is written anew, so its bytes say nothing.
    /// </summary>
    private void CheckChildren(string name, FormerPart? former, Func<Child, bool> isGone, Func<Child, bool> mayBeAdded)
    {
        using var after = Children(_afterZip.GetEntry(name)!.Open(), name, _before.Limits).GetEnumerator();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if ((_beforeZip.GetEntry(name)?.Open() ?? former?.Content.Open()) is { } old)
        {
            foreach (var child in Children(old, name, _before.Limits))
            {
                _token.ThrowIfCancellationRequested();
                if (isGone(child))
                {
                    continue;
                }

                ids.Add(child.Id + child.PartName);
                if (!after.MoveNext() || after.Current.Xml != child.Xml)
                {
                    throw Changed(name);
                }
            }
        }
        else if (!after.MoveNext() || after.Current.Name != "Relationships")
        {
            throw Changed(name);
        }

        while (after.MoveNext())
        {
            if (!mayBeAdded(after.Current) || !ids.Add(after.Current.Id + after.Current.PartName))
            {
                throw Changed(name);
            }
        }
    }

    /// <summary>The root of a part, without its children, and then each child.</summary>
    private static IEnumerable<Child> Children(Stream content, string name, XlsxLimits limits)
    {
        using var reader = LimitedReader.CreateReader(content, name, new NameTable(), limits);
        while (reader.Read())
        {
            // ReadOuterXml goes to the node behind the element, which can be the next one.
            while (reader is { NodeType: XmlNodeType.Element, Depth: 1 })
            {
                var (relationship, partName, id) = (PackageIndex.RelationshipOf(reader), reader.GetAttribute("PartName"), reader.GetAttribute("Id"));
                yield return new Child(reader.LocalName, relationship, partName ?? string.Empty, id ?? string.Empty, reader.GetAttribute("ContentType"), reader.ReadOuterXml());
            }

            if (reader is { NodeType: XmlNodeType.Element, Depth: 0 })
            {
                var attributes = Enumerable.Range(0, reader.AttributeCount).Select(i => reader.GetAttribute(i));
                yield return new Child(reader.LocalName, default, string.Empty, string.Empty, null, reader.NamespaceURI + " " + string.Join(' ', attributes));
            }
        }
    }

    /// <summary>Every entry has the content type it had, and an added one the one it must have. The first styles are those that the workbook leads to.</summary>
    private void CheckContentTypes()
    {
        if (_plan.FirstStyles is { } styles && _afterPackage is not null && (_afterPackage.Styles is not { } part || _afterNames.Of(part) != styles))
        {
            throw Changed(_workbookRelationships);
        }

        var (before, after) = (new ContentTypeMap(_beforeZip, _before.Limits), new ContentTypeMap(_afterZip, _before.Limits));
        foreach (var entry in _afterZip.Entries)
        {
            var expected = _beforeZip.GetEntry(entry.FullName) is not null ? before.TypeOf(entry.FullName)
                : _plan.List.Restored.TryGetValue(entry.FullName, out var former) ? former.ContentType
                : _plan.AddedTypes.GetValueOrDefault(entry.FullName, Names.RelationshipsContentType);
            if (!string.Equals(expected, after.TypeOf(entry.FullName), StringComparison.OrdinalIgnoreCase))
            {
                throw Changed(entry.FullName);
            }
        }
    }

    /// <summary>No relationship leads to a part that is gone, and none is left of such a part.</summary>
    private void CheckTargets()
    {
        if (_plan.Remove.Count == 0 && _plan.List.Restored.Count == 0)
        {
            // Nothing is gone or comes back. What is new leads out of the package, to the first styles (CheckContentTypes) or to the sheets (CheckSheets).
            return;
        }

        var gone = _plan.Remove.Select(Uri.UnescapeDataString).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _afterZip.Entries.Where(e => e.FullName.EndsWith(RelationshipsSuffix, StringComparison.OrdinalIgnoreCase)))
        {
            _token.ThrowIfCancellationRequested();
            var folder = entry.FullName.LastIndexOf("_rels/", StringComparison.OrdinalIgnoreCase);
            if (folder < 0 || !Uri.TryCreate("http://package/" + entry.FullName[..folder] + entry.FullName[(folder + 6)..^RelationshipsSuffix.Length], UriKind.Absolute, out var source))
            {
                continue;
            }

            if (gone.Contains(Uri.UnescapeDataString(source.AbsolutePath[1..])))
            {
                throw Changed(entry.FullName);
            }

            try
            {
                foreach (var child in Children(entry.Open(), entry.FullName, _before.Limits).Where(c => c.Name == "Relationship" && !c.Relationship.IsExternal))
                {
                    if (Uri.TryCreate(source, child.Relationship.Target, out var target) && _afterNames.Find(target.AbsolutePath) is null
                        && (_beforeNames.Find(target.AbsolutePath) is not null || _before.Former.Find(target.AbsolutePath) is not null))
                    {
                        throw Changed(entry.FullName);
                    }
                }
            }
            catch (Exception ex) when (ex is XlsxFormatException or XlsxLimitException && !_plan.Replace.ContainsKey(entry.FullName))
            {
                // It could not be read before either: it has the bytes it had.
            }
        }
    }

    /// <summary>Reads what was written from the workbook and compares it. One sheet at a time, and a few of its rows at a time: a sheet can have millions of them.</summary>
    private void CheckModel(Workbook workbook, SaveSource after)
    {
        var writesWorkbook = _plan.Replace.ContainsKey(_workbook);
        var writesStyles = _styles is not null && _plan.Replace.ContainsKey(_styles);
        if (_plan.Sheets.Count == 0 && !writesStyles && !writesWorkbook)
        {
            return;
        }

        XlsxFile? written = null;
        try
        {
            Guarded(XlsxSaveProblem.ModelNotReadable, _workbook, () => written = XlsxFile.Open(after.Bytes, after.Limits));
            var actual = written!.Workbook;
            if (writesWorkbook && WorkbookComparer.WorkbookDiffers(workbook, actual))
            {
                throw new XlsxSaveException(XlsxSaveProblem.ModelNotReadable, _workbook);
            }

            if (writesStyles && WorkbookComparer.StylesDiffer(workbook.Styles, actual.Styles))
            {
                throw new XlsxSaveException(XlsxSaveProblem.ModelNotReadable, _styles!);
            }

            foreach (var sheet in _plan.Sheets)
            {
                var name = _plan.EntryOf(sheet.Id);

                // The new file has the sheets in the order of the workbook, see CheckSheets; the ids of the two have nothing to do with each other.
                var read = actual.Sheets[sheet.Index];
                Guarded(XlsxSaveProblem.ModelNotReadable, name, () =>
                {
                    var differs = WorkbookComparer.SheetDiffers(workbook, actual, sheet.Index, stopRow =>
                    {
                        _token.ThrowIfCancellationRequested();
                        written.ReadRows(read, stopRow);
                    });
                    if (differs)
                    {
                        throw new XlsxSaveException(XlsxSaveProblem.ModelNotReadable, name);
                    }
                });
                written.Forget(read.Id);
            }
        }
        finally
        {
            written?.Dispose();
        }
    }

    /// <summary>An element of a part that lists relationships or content types, with those of its attributes that say what it is.</summary>
    private readonly record struct Child(string Name, PartRelationship Relationship, string PartName, string Id, string? ContentType, string Xml);

    /// <summary>Takes what should be there and compares it with what is, byte for byte.</summary>
    private sealed class Matching(Stream actual, string name, CancellationToken token) : Stream
    {
        private byte[] _buffer = [];

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(ReadOnlySpan<byte> expected)
        {
            token.ThrowIfCancellationRequested();
            if (_buffer.Length < expected.Length)
            {
                _buffer = new byte[expected.Length];
            }

            var found = _buffer.AsSpan(0, expected.Length);
            if (actual.ReadAtLeast(found, found.Length, throwOnEndOfStream: false) != found.Length || !found.SequenceEqual(expected))
            {
                throw Changed(name);
            }
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        /// <summary>There must be nothing behind what was compared.</summary>
        public void Finish()
        {
            if (actual.ReadByte() >= 0)
            {
                throw Changed(name);
            }
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                actual.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
