using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Raffica.Sheets.Editing;

namespace Raffica.Sheets.Grid;

/// <summary>
/// A text box that shows an entry: the one over the cell and the one of the formula bar. Both show the same text and caret, whichever of them the user types in. The keys of an
/// entry come before those of the text.
/// </summary>
internal sealed class EntryTextBox : TextBox
{
    private CellEdit? _edit;
    private bool _isSyncing;

    public EntryTextBox()
    {
        // Enter never reaches the text, but a break that was typed or pasted has to stay one.
        (AcceptsReturn, NewLine, ClearSelectionOnLostFocus) = (true, "\n", false);
    }

    /// <summary>A key asks to end or cancel the entry or to move in the cells. Without an entry only Enter and Esc ask, to go back to the cells.</summary>
    public event Action<EntryAction>? Asked;

    /// <summary>The text was changed while no entry is open, by assistive technology.</summary>
    public event Action<string>? TextEntered;

    /// <summary>Whether Cmd stands for Ctrl.</summary>
    public bool MacOsKeys { get; set; } = OperatingSystem.IsMacOS();

    protected override Type StyleKeyOverride => typeof(TextBox);

    /// <summary>The entry that is shown, null for none. The text stays when it ends.</summary>
    public CellEdit? Edit
    {
        get => _edit;
        set
        {
            if (ReferenceEquals(_edit, value))
            {
                return;
            }

            if (_edit is not null)
            {
                _edit.Changed -= Sync;
            }

            _edit = value;
            if (value is not null)
            {
                value.Changed += Sync;
                Sync();
            }

            // Nothing of one entry can be brought back in the next.
            IsUndoEnabled = false;
            IsUndoEnabled = value is not null;
        }
    }

    /// <summary>Shows a text that nobody entered.</summary>
    public void Show(string text)
    {
        _isSyncing = true;
        Text = text;
        _isSyncing = false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        var action = EntryKeys.For(e.Key, e.KeyModifiers, e.KeySymbol, _edit?.Mode ?? EntryMode.Edit, MacOsKeys);
        if (_edit is not { } edit)
        {
            if (e.Key is Key.Enter or Key.Escape && action.Step != EntryStep.None)
            {
                e.Handled = true;
                Asked?.Invoke(new EntryAction(EntryStep.Cancel));
                return;
            }

            base.OnKeyDown(e);
            return;
        }

        switch (action.Step)
        {
            case EntryStep.None:
                base.OnKeyDown(e);
                return;
            case EntryStep.Break:
                SelectedText = "\n";
                break;
            case EntryStep.Cycle:
                edit.Cycle();
                break;
            case EntryStep.Switch:
                edit.Switch();
                break;
            default:
                Asked?.Invoke(action);
                break;
        }

        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        _edit?.EditText();
        base.OnPointerPressed(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (_isSyncing || (change.Property != TextProperty && change.Property != CaretIndexProperty))
        {
            return;
        }

        if (_edit is { } edit)
        {
            edit.Set(Text ?? string.Empty, CaretIndex);
        }
        else if (change.Property == TextProperty)
        {
            TextEntered?.Invoke(Text ?? string.Empty);
        }
    }

    private void Sync()
    {
        if (_isSyncing || _edit is not { } edit || ((Text ?? string.Empty) == edit.Text && CaretIndex == edit.Caret))
        {
            return;
        }

        _isSyncing = true;
        try
        {
            Text = edit.Text;
            CaretIndex = edit.Caret;
            (SelectionStart, SelectionEnd) = (edit.Caret, edit.Caret);
        }
        finally
        {
            _isSyncing = false;
        }
    }
}
