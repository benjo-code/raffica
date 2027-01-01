using System.Globalization;
using System.IO.Packaging;
using System.Text;
using System.Xml;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>The part of a sheet that is copied with nothing changed but whether the sheet is selected.</summary>
internal sealed record SelectedCopy(Uri Part, SheetHead Head, bool IsSelected);

/// <summary>
/// What a save does with the entries of the file: which ones it writes anew, and how, and which it leaves out. Making it brings what will be written into the form of
/// the file, in the model too: afterwards the model is what a reader finds in the new file. A workbook that cannot be saved is refused before anything is changed.
/// </summary>
internal sealed class SavePlan
{
    private const string TablePrologue = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";

    private readonly SaveSource _source;
    private readonly Workbook _workbook;
    private readonly EntryNames _names;
    private readonly CancellationToken _token;

    /// <param name="source">The file as it is.</param>
    /// <param name="workbook">The workbook to save.</param>
    /// <param name="tableParts">The table parts of a sheet.</param>
    /// <param name="knownStyles">The entries of the styles that need no look.</param>
    /// <param name="selection">Which sheets are selected in the file, for those whose view in the model may say something else. Corrected here.</param>
    /// <param name="moving">Knows the parts that go with the cells.</param>
    /// <param name="shifted">What earlier saves made of the parts that go with the cells.</param>
    /// <param name="options">What the caller wants.</param>
    /// <param name="keepCalcChain">See <see cref="XlsxFile.KeepCalcChain"/>.</param>
    /// <param name="token">Asked while a sheet is written.</param>
    public SavePlan(SaveSource source, Workbook workbook, Func<Worksheet, IReadOnlyList<TablePart>> tableParts, StyleCounts knownStyles, Dictionary<SheetId, bool> selection, MovingParts moving, ShiftedParts shifted, XlsxSaveOptions options, bool keepCalcChain, CancellationToken token)
    {
        (_source, _workbook, _token) = (source, workbook, token);
        _names = source.ReadNames();
        var package = source.Package;
        List = new SheetListing(source, workbook, _names);
        Moved = moving.Plan(source, _names, IsInNewFile, workbook, shifted, out shifted, token).ToDictionary(part => part.Name, StringComparer.Ordinal);
        Shifted = shifted;
        var sheets = workbook.Sheets.Where(s => s.IsLoaded && (s.IsDirty || s.ResultsChanged || options.RewriteAll || source.Find(s.Id) is null)).ToList();
        Sheets = sheets;
        var tables = sheets.ConvertAll(sheet => MatchTables(sheet, tableParts(sheet)));

        sheets.ForEach(CheckTableHeaders);
        Texts = new SharedStringsWriter(source, workbook, List, sheets, token);
        if (Texts.IsWritten)
        {
            SharedStrings = _names.Of(package.SharedStrings!);
            Replace[SharedStrings] = Texts.Write;
        }

        foreach (var sheet in List.New)
        {
            NewWorkbook.FillSheet(sheet, List.Of(sheet.Id).Part.OriginalString, source.Limits);
        }

        foreach (var (name, part) in List.Restored)
        {
            Replace[name] = stream =>
            {
                using var content = part.Content.Open();
                content.CopyTo(stream);
            };
        }

        foreach (var part in Moved.Values)
        {
            Replace[part.Name] = part.Write;
        }

        SelectSheets(sheets, selection);

        // Before the sheets are brought into form, which can give a cell a formula of its own that means the same. A formula the reader lost is gone from the file with
        // the sheet that is written, and Excel refuses a chain that names its cell. The chain says a sheet by its number.
        var chain = !keepCalcChain && (List.IsChanged || workbook.Sheets.Any(s => s.FormulasChanged) || sheets.Exists(s => s.HasLostFormulas)) ? package.CalcChain : null;

        // An error that is written as another one is calculated by whoever opens the file.
        FullCalcOnLoad = workbook.Calc.FullCalcOnLoad || MayHoldOldResults(workbook, options.CachedValues) || sheets.Exists(s => s.Cells.HasErrorsWithoutName());
        if (FullCalcOnLoad && !workbook.Calc.FullCalcOnLoad)
        {
            workbook.Calc = workbook.Calc with { FullCalcOnLoad = true };
        }

        for (var i = 0; i < sheets.Count; i++)
        {
            AddSheet(sheets[i], tables[i]);
        }

        if (package.Styles is { } styles && (workbook.Styles.IsDirty || options.RewriteAll))
        {
            Replace[_names.Of(styles)] = new StylesWriter(workbook.Styles, knownStyles, styles.OriginalString, source.Limits).Write;
        }
        else if (package.Styles is null && (workbook.Styles.IsDirty || (options.RewriteAll && workbook.Styles.CellFormats.Count > 0)))
        {
            FirstStyles = FreeStylesName();
            StylesWriter.Complete(workbook.Styles, FirstStyles, source.Limits);
            Replace[FirstStyles] = new StylesWriter(workbook.Styles, knownStyles, FirstStyles, source.Limits).Write;
        }

        if (workbook.IsDirty || options.RewriteAll || List.IsChanged)
        {
            Replace[_names.Of(package.Workbook)] = new WorkbookWriter(workbook, List.Sheets, package.Workbook.OriginalString, source.Limits).Write;
        }

        if (List.IsChanged && AppProperties.Of(source, List.Sheets, workbook) is { } properties)
        {
            Properties = (_names.Of(package.AppProperties!), properties);
            Replace[Properties.Value.Entry] = properties.Write;
        }

        Remove.UnionWith(List.Removed);
        if (chain is not null || FirstStyles is not null || List.AddedSheets.Count > 0 || Remove.Count > 0)
        {
            ReplaceLists(chain);
        }
    }

    /// <summary>The sheets of the new file, with what the changes of them do to its parts.</summary>
    public SheetListing List { get; }

    /// <summary>The properties that name the sheets, with their entry; null when they are not written.</summary>
    public (string Entry, AppProperties Lists)? Properties { get; }

    /// <summary>The relationships that the workbook part gets.</summary>
    public IReadOnlyList<NewRelationship> AddedRelationships { get; private set; } = [];

    /// <summary>The types of the parts that are added, by the names of their entries, for those whose names do not say it.</summary>
    public Dictionary<string, string> AddedTypes { get; } = new(StringComparer.Ordinal);

    /// <summary>What writes an entry, by its name.</summary>
    public Dictionary<string, Action<Stream>> Replace { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Remove { get; } = new(StringComparer.Ordinal);

    public bool FullCalcOnLoad { get; }

    /// <summary>The entry of the styles, for a file that had none.</summary>
    public string? FirstStyles { get; }

    /// <summary>The shared strings of the new file.</summary>
    public SharedStringsWriter Texts { get; }

    /// <summary>Their entry, null when it is copied as it is.</summary>
    public string? SharedStrings { get; }

    /// <summary>The sheets whose parts are written from the model.</summary>
    public IReadOnlyList<Worksheet> Sheets { get; }

    /// <summary>The entries of the tables that are written anew.</summary>
    public HashSet<string> Tables { get; } = new(StringComparer.Ordinal);

    /// <summary>The parts of sheets in which only the selection changes, by the names of their entries.</summary>
    public Dictionary<string, SelectedCopy> Selected { get; } = new(StringComparer.Ordinal);

    /// <summary>The notes, pictures and charts that go with cells, by the names of their entries.</summary>
    public Dictionary<string, MovedPart> Moved { get; }

    /// <summary>What the next save has to know of them when this one is done.</summary>
    public ShiftedParts Shifted { get; }

    /// <summary>Whether each sheet is selected in the new file, for the sheets this save was about; the others are as they were.</summary>
    public Dictionary<SheetId, bool> Selection { get; } = [];

    // A result counts as a change of its own: a calculation that stopped, or that could not give every formula one, has written some and left others.
    private static bool MayHoldOldResults(Workbook workbook, CachedValues values) => values switch
    {
        CachedValues.Current => false,
        CachedValues.NotCurrent => workbook.ChangedCells || workbook.IsDirty || workbook.Sheets.Any(s => s.IsDirty || s.ResultsChanged),
        _ => workbook.ChangedCells || workbook.ChangedInputs || workbook.Sheets.Any(s => s.ResultsChanged),
    };

    /// <summary>
    /// Excel refuses a table whose header cell is not a text equal to the name of its column, except for the case (Excel 16, probed 2026-12-23: a number is refused
    /// too, whatever the name). A line break, <c>_x000a_</c> in the part, is one in the model.
    /// </summary>
    private void CheckTableHeaders(Worksheet sheet)
    {
        foreach (var table in sheet.Tables.Where(t => t.HasHeader))
        {
            var (first, last) = table.Range;
            for (var i = 0; i < table.Columns.Count && first.Col + i <= last.Col; i++)
            {
                var cell = first with { Col = first.Col + i };
                if (sheet.Cells.Get(cell.Row, cell.Col) is not { Kind: CellKind.Text } header || !string.Equals(header.Text, table.Columns[i], StringComparison.OrdinalIgnoreCase))
                {
                    throw new XlsxSaveException(XlsxSaveProblem.TableHeader, sheet.Id, cell);
                }
            }
        }
    }

    /// <summary>The entry of a sheet in the new file.</summary>
    public string EntryOf(SheetId sheet) => _names.Of(List.Of(sheet).Part);

    /// <summary>The entry for the relationships of a sheet in the new file.</summary>
    public string RelationshipsOf(SheetId sheet) => _names.RelationshipsOf(List.Of(sheet).Part).Name;

    // For the entry of a part that the file has or had.
    private bool IsInNewFile(string entry) => List.Restored.ContainsKey(entry) || (!List.Removed.Contains(entry) && _source.Former.Find(entry) is null);

    /// <summary>
    /// With another active sheet that one becomes the only selected one, in the views of the model and, by a copy that differs in this alone, in the parts that are not
    /// written anew. Without one nothing changes but for the sheets that the file does not have, and a view an earlier save to another place had changed goes back to what the
    /// file says.
    /// </summary>
    private void SelectSheets(List<Worksheet> written, Dictionary<SheetId, bool> selection)
    {
        var isAnother = _workbook.ActiveSheet != _source.ActiveSheet;
        if (!isAnother)
        {
            foreach (var (id, isSelected) in selection)
            {
                if (_source.Find(id) is not null && _workbook.TrySheet(id, out var sheet))
                {
                    Select(sheet, isSelected);
                }
            }
        }

        var all = written.ToHashSet();
        foreach (var sheet in _workbook.Sheets)
        {
            var (id, isInFile, isWritten) = (sheet.Id, _source.Find(sheet.Id) is not null, all.Contains(sheet));
            if (isInFile && !isAnother)
            {
                continue;
            }

            var part = List.Of(id).Part;
            var isActive = id == _workbook.ActiveSheet;
            var head = _source.Exists(part) ? SheetHead.Read(_source.OpenPart(part), part.OriginalString, _source.Limits) : null;
            if (head is not null)
            {
                if (isInFile)
                {
                    selection[id] = head.IsSelected;
                }

                Selection[id] = isActive;
                if (!isWritten && head.IsSelected != isActive)
                {
                    Selected[_names.Of(part)] = new SelectedCopy(part, head, isActive);
                    Replace[_names.Of(part)] = stream =>
                    {
                        using var content = _source.OpenPart(part);
                        head.Write(stream, content, isActive, _token);
                    };
                }
            }

            if (head is not null || isWritten)
            {
                Select(sheet, isActive);
            }
        }

        void Select(Worksheet sheet, bool isSelected)
        {
            if (sheet.IsLoaded)
            {
                sheet.FillView(SelectedSheet.Apply(sheet.View, isSelected, List.Of(sheet.Id).Part.OriginalString, _source.Limits));
            }
        }
    }

    // Two tables of a damaged file may have the same id: each part is taken once.
    private static List<TablePart> MatchTables(Worksheet sheet, IReadOnlyList<TablePart> parts)
    {
        var free = parts.ToList();
        var found = new List<TablePart>();
        foreach (var table in sheet.Tables)
        {
            var part = free.Find(p => p.Id == table.Id) ?? throw new NotSupportedException("A table cannot be added to a file yet.");
            free.Remove(part);
            found.Add(part);
        }

        return found;
    }

    private void AddSheet(Worksheet sheet, List<TablePart> tables)
    {
        var part = List.Of(sheet.Id).Part;
        var tidy = sheet.Tables.Select((table, i) => TablePatch.Apply(table, tables[i].Part.OriginalString, _source.Limits)).ToList();
        for (var i = 0; i < tidy.Count; i++)
        {
            var (xml, uri) = (tidy[i].Xml, tables[i].Part);
            using var reader = _source.CreateReader(uri, new NameTable());
            if (TableReader.Read(reader, uri.OriginalString, _source.Limits, new ReadTotals(_source.Limits)).Xml != xml)
            {
                Tables.Add(_names.Of(uri));
                Replace[_names.Of(uri)] = stream => stream.Write(Encoding.UTF8.GetBytes(TablePrologue + xml));
            }
        }

        sheet.Tables.Refill(tidy);
        var links = LinkIds(part, sheet, out var added);
        var writer = new SheetWriter(_workbook, sheet, links, tables.ConvertAll(t => t.RelationshipId), part.OriginalString, _source.Limits);
        Replace[_names.Of(part)] = stream => writer.Write(stream, _token);
        if (added.Count > 0)
        {
            ReplaceRelationships(part, _ => false, added);
        }
    }

    /// <summary>The relationship of every hyperlink with an address: one the file has for the address, each of them first used once, or else a new one.</summary>
    private List<string?> LinkIds(Uri part, Worksheet sheet, out List<NewRelationship> added)
    {
        added = [];
        if (sheet.Hyperlinks.Count == 0)
        {
            return [];
        }

        var known = _source.Relationships(part);
        var used = known.Keys.Concat(sheet.Hyperlinks.SelectMany(h => h.OtherAttributes).Select(a => a.Value)).ToHashSet(StringComparer.Ordinal);
        var byTarget = known.Where(r => r.Value.IsExternal && r.Value.Type == Names.HyperlinkType)
            .GroupBy(r => r.Value.Target, r => r.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => new Queue<string>(g), StringComparer.Ordinal);
        var ids = new List<string?>();
        var number = 1;
        foreach (var link in sheet.Hyperlinks)
        {
            if (link.Target is not { } target)
            {
                ids.Add(null);
                continue;
            }

            if (!byTarget.TryGetValue(target, out var queue))
            {
                while (!used.Add("rId" + number))
                {
                    number++;
                }

                queue = new Queue<string>(["rId" + number]);
                byTarget[target] = queue;
                added.Add(new NewRelationship(queue.Peek(), Names.HyperlinkType, target));
            }

            ids.Add(queue.Count > 1 ? queue.Dequeue() : queue.Peek());
        }

        return ids;
    }

    /// <summary>A name for the styles beside the workbook part. A file may have an entry of the usual name that nothing leads to.</summary>
    private string FreeStylesName()
    {
        var workbook = _names.Of(_source.Package.Workbook);
        var folder = workbook[..(workbook.LastIndexOf('/') + 1)];
        var name = folder + "styles.xml";
        for (var number = 1; _names.Find(name) is not null; number++)
        {
            name = string.Create(CultureInfo.InvariantCulture, $"{folder}styles{number}.xml");
        }

        return name;
    }

    /// <summary>Takes the calculation chain and the removed sheets out of what the package lists, and puts the first styles and the added sheets in.</summary>
    private void ReplaceLists(Uri? chain)
    {
        var workbook = _source.Package.Workbook;
        var added = List.AddedSheets
            .Select(sheet => new NewRelationship(sheet.RelationshipId, sheet.RelationshipType, PackUriHelper.GetRelativeUri(workbook, sheet.Part).OriginalString, IsExternal: false)).ToList();
        if (chain is not null)
        {
            Remove.Add(_names.Of(chain));
        }

        if (FirstStyles is not null)
        {
            var known = SheetListing.UsedRelationshipIds(_source);
            known.UnionWith(added.Select(relationship => relationship.Id));
            var number = 1;
            while (known.Contains(Id()))
            {
                number++;
            }

            added.Add(new NewRelationship(Id(), Names.StylesType, FirstStyles[(FirstStyles.LastIndexOf('/') + 1)..], IsExternal: false));
            string Id() => string.Create(CultureInfo.InvariantCulture, $"rId{number}");
        }

        AddedRelationships = added;
        ReplaceRelationships(workbook, relationship => (chain is not null && _source.Package.IsChain(relationship, chain)) || List.IsOfRemoved(relationship), added);
        if (_names.Find(EntryNames.ContentTypes) is { } types)
        {
            using (var zip = PackageWriter.OpenRead(_source.Bytes))
            {
                AddTypes(new ContentTypeMap(zip, _source.Limits));
            }

            // What an old list says of a part that was not there is no longer true of the new one.
            string[] removed = [.. Remove, .. AddedTypes.Keys];
            Replace[types] = stream =>
            {
                using var zip = PackageWriter.OpenRead(_source.Bytes);
                using var reader = LimitedReader.CreateReader(zip.GetEntry(types)!.Open(), types, new NameTable(), _source.Limits, keepsComments: true);
                PackageXml.WriteContentTypes(stream, reader, removed, AddedTypes);
            };
        }
    }

    private void AddTypes(ContentTypeMap known)
    {
        foreach (var sheet in List.New)
        {
            AddedTypes.Add(EntryOf(sheet.Id), Names.WorksheetContentType);
        }

        if (FirstStyles is not null)
        {
            AddedTypes.Add(FirstStyles, Names.StylesContentType);
        }

        foreach (var (name, part) in List.Restored)
        {
            if (!string.Equals(known.DefaultOf(name), part.ContentType, StringComparison.OrdinalIgnoreCase))
            {
                AddedTypes.Add(name, part.ContentType);
            }
        }
    }

    private void ReplaceRelationships(Uri part, Func<PartRelationship, bool> isRemoved, IReadOnlyList<NewRelationship> added)
    {
        var (name, exists) = _names.RelationshipsOf(part);
        Replace[name] = stream =>
        {
            using var reader = exists ? _source.CreateRelationshipReader(part) : null;
            PackageXml.WriteRelationships(stream, reader, isRemoved, added);
        };
    }
}
