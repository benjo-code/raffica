using System.Globalization;
using Raffica.Sheets.Editing.Clipboard;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Editing;

/// <summary>
/// One paste. It takes the first that holds: the cells of the same workbook, if that is as it was at the copy; the cells that the clipboard has; its text. Where it goes and what was cut
/// is settled when the user asks for it, whatever he does until it is made.
/// </summary>
/// <param name="session">The workbook that it goes to.</param>
/// <param name="mayMove">Whether the outline is around cells of this workbook that were cut.</param>
internal sealed class CellPaste(WorkbookSession session, SheetId sheet, CellRange to, PasteWhat what, CultureInfo culture, bool mayMove)
{
    private enum Way
    {
        None,
        Move,
        Copy,
        Cells,
        Text,
    }

    // What the clipboard has, once it was read.
    private CopiedClip? _own;
    private CellFragment? _fragment;
    private string? _text;
    private bool _hadCells;

    // Set by the worker, in front of the end of the edit.
    private Way _way;

    /// <summary>The copy that was moved, which is none any more. Null when nothing was.</summary>
    public CopiedClip? Moved => _way == Way.Move ? _own : null;

    /// <summary>Looks at what the clipboard has. The bytes can come from any program, and so can the id: only a copy that is there as it was written is ours.</summary>
    /// <param name="written">What this window has written last, null for nothing.</param>
    /// <returns>Why there is nothing to paste, or null.</returns>
    public string? Take(ClipContent content, CopiedClip? written)
    {
        ArgumentNullException.ThrowIfNull(content);
        _own = written?.IsIn(content) == true ? written : null;
        _hadCells = content.Id is not null || content.Cells is not null;
        if (CellFragment.TryRead(content.Cells, out var fragment))
        {
            _fragment = _own is null ? fragment.AsForeign() : fragment;
        }

        _text = string.IsNullOrEmpty(content.Text) ? null : content.Text;
        return _own is null && _fragment is null && _text is null ? SheetsStrings.NoteNothingToPaste : null;
    }

    /// <summary>The edit, by the worker.</summary>
    public EditOutcome Make(WorkbookEditor editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (_own is { } own && own.Holds(session, editor.State))
        {
            var clip = own.Clip;
            _way = mayMove && clip.IsCut ? Way.Move : Way.Copy;
            return _way == Way.Move ? editor.Move(clip.Sheet, clip.Range, sheet, to.First) : editor.Copy(clip.Sheet, clip.Range, sheet, to, what);
        }

        if (_fragment is not null)
        {
            _way = Way.Cells;
            return editor.Paste(sheet, to, _fragment, what);
        }

        if (_text is not null && what is PasteWhat.All or PasteWhat.Values)
        {
            _way = Way.Text;
            return editor.PasteText(sheet, to.First, _text!, culture);
        }

        return new EditOutcome(EditRefusal.Nothing, []);
    }

    /// <summary>What the user has to know about it, null for nothing.</summary>
    public string? Tell(EditOutcome outcome)
    {
        if (_way == Way.None)
        {
            return _text is null ? SheetsStrings.NoteNothingToPaste : SheetsStrings.NotePasteOnlyText;
        }

        if (!outcome.IsDone && outcome.Refusal != EditRefusal.Nothing)
        {
            return null;
        }

        var notes = new List<string>();
        if (_way == Way.Text && _hadCells)
        {
            notes.Add(SheetsStrings.NotePastedAsText);
        }

        if (_way != Way.Move && _own is { Clip.IsCut: true })
        {
            notes.Add(SheetsStrings.NoteCopiedNotMoved);
        }

        if (outcome.LeftOut != LeftOut.None)
        {
            notes.Add(SheetsStrings.Fill(SheetsStrings.NoteLeftOut, string.Join(", ", WordsOf(outcome.LeftOut))));
        }

        if (outcome.KeptAsText)
        {
            notes.Add(SheetsStrings.NotePastedKeptAsText);
        }

        return notes.Count == 0 ? null : string.Join(' ', notes);
    }

    internal static IEnumerable<string> WordsOf(LeftOut parts) => new (LeftOut Part, string Word)[]
    {
        (LeftOut.ColorRules, SheetsStrings.LeftOutColorRules),
        (LeftOut.Links, SheetsStrings.LeftOutLinks),
        (LeftOut.ProtectedRanges, SheetsStrings.LeftOutProtectedRanges),
        (LeftOut.TextFormats, SheetsStrings.LeftOutTextFormats),
    }.Where(each => parts.HasFlag(each.Part)).Select(each => each.Word);
}
