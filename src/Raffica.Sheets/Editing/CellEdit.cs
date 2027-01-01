using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

/// <summary>
/// The entry that is open: one text for the box in the cell and the formula bar. It belongs to the UI thread.
/// </summary>
/// <param name="sheet">The place of the sheet of the cell.</param>
/// <param name="cell">The cell, the first one of a merge.</param>
/// <param name="original">The content of the cell as an edit shows it. Null when it is not known.</param>
/// <param name="text">What the entry begins with; the caret stands behind it.</param>
/// <param name="mode">Whether something is typed over the content or the content is edited.</param>
internal sealed class CellEdit(SheetId sheet, CellRef cell, string? original, string text, EntryMode mode)
{
    // Without a pointed reference; what is shown says that there is one.
    private EntryMode _mode = mode == EntryMode.Edit ? EntryMode.Edit : EntryMode.Enter;

    // Where the reference stands that was chosen in the cells last. Nothing was typed since, and the caret is behind it.
    private (int Start, int Length)? _pointed;

    private string _text = text;
    private int _caret = text.Length;

    /// <summary>The text, the caret or the mode is another one.</summary>
    public event Action? Changed;

    public SheetId Sheet { get; } = sheet;

    public CellRef Cell { get; } = cell;

    public string? Original { get; } = original;

    public string Text { get => _text; set => Set(value, _caret); }

    /// <summary>How many characters are in front of the caret.</summary>
    public int Caret { get => _caret; set => Set(_text, value); }

    public EntryMode Mode => _pointed is null ? _mode : EntryMode.Point;

    /// <summary>Whether a cell that is chosen goes into the text instead of ending the entry.</summary>
    public bool WantsReference => _pointed is not null || ReferencePointer.IsWanted(_text, _caret);

    /// <summary>What was typed, with the caret where it is now. It ends the pointing.</summary>
    public void Set(string text, int caret)
    {
        ArgumentNullException.ThrowIfNull(text);
        caret = Math.Clamp(caret, 0, text.Length);
        if (text != _text || caret != _caret)
        {
            (_text, _caret, _pointed) = (text, caret, null);
            Changed?.Invoke();
        }
    }

    /// <summary>Puts a reference where one is wanted, in the place of the one that was chosen before it.</summary>
    public void Point(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var (start, length) = _pointed ?? (_caret, 0);
        var caret = start;
        _text = ReferencePointer.Put(_text.Remove(start, length), ref caret, reference);
        (_caret, _pointed) = (caret, (start, reference.Length));
        Changed?.Invoke();
    }

    /// <summary>F4: the next form of the reference at the caret, of one that was just chosen the whole.</summary>
    public void Cycle()
    {
        if (_pointed is { } pointed)
        {
            Point(ReferencePointer.CycleAll(_text.Substring(pointed.Start, pointed.Length)));
            return;
        }

        var caret = _caret;
        var text = ReferencePointer.Cycle(_text, ref caret);
        Set(text, caret);
    }

    /// <summary>F2: from typing or choosing to editing, and from editing to typing.</summary>
    public void Switch()
    {
        _mode = Mode == EntryMode.Edit ? EntryMode.Enter : EntryMode.Edit;
        _pointed = null;
        Changed?.Invoke();
    }

    /// <summary>The text is edited from now on: the user clicked into it.</summary>
    public void EditText()
    {
        if (Mode != EntryMode.Edit)
        {
            (_mode, _pointed) = (EntryMode.Edit, null);
            Changed?.Invoke();
        }
    }
}
