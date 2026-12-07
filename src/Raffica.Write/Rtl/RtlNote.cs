using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Write.Model;

namespace Raffica.Write.Rtl;

/// <summary>
/// The line that says the document holds right-to-left text, which Write lays out left to right (the file keeps it unchanged): offered once per document session of a tab, whatever the answer was. <see cref="Scan"/> decides whether to say it;
/// <see cref="Build"/> makes the note for the frame's notification slot. The sentence is fixed wording and never holds document text.
/// </summary>
internal sealed class RtlNote
{
    // How deep blocks (and, separately, inlines) are followed: the same limit as the revision scanner; what lies deeper is not looked at (a hostile file must not cost the stack or the time).
    private const int MaxDepth = 64;

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XName s_bidi = W + "bidi";
    private static readonly XName s_rtl = W + "rtl";

    /// <summary>Whether the note was offered (and so will not be offered again in this session of the document).</summary>
    public bool WasOffered { get; private set; }

    /// <summary>Whether the user dismissed the note.</summary>
    public bool IsDismissed { get; private set; }

    /// <summary>The sentence of the note; null before it was offered.</summary>
    public string? Text { get; private set; }

    /// <summary>True while the note is on the screen: offered and not dismissed.</summary>
    public bool IsShown => Text is not null && !IsDismissed;

    /// <summary>True the first time it is called, false afterwards.</summary>
    public bool Offer()
    {
        if (WasOffered)
        {
            return false;
        }

        WasOffered = true;
        Text = WriteStrings.RtlNoteText;
        return true;
    }

    /// <summary>Ends the note for this document session; it never comes back for the tab.</summary>
    public void Dismiss() => IsDismissed = true;

    /// <summary>Makes the note: the sentence and a button that dismisses it (<paramref name="dismissed"/> runs after the click). Call it only while <see cref="IsShown"/>.</summary>
    public Control Build(Action dismissed)
    {
        ArgumentNullException.ThrowIfNull(dismissed);
        var text = Text ?? throw new InvalidOperationException("The note was not offered.");
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        label.Bind(TextBlock.ForegroundProperty, label.GetResourceObservable("Raffica.Brush.Text.Primary"));
        AutomationProperties.SetLiveSetting(label, AutomationLiveSetting.Polite);
        var button = new Button { Content = WriteStrings.RtlNoteDismiss, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, WriteStrings.RtlNoteDismiss);
        button.Click += (_, _) =>
        {
            Dismiss();
            dismissed();
        };
        var row = new DockPanel { LastChildFill = true, Margin = new Thickness(16, 6, 16, 6) };
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        row.Children.Add(label);
        var note = new Border { Child = row };
        note.Bind(Border.BackgroundProperty, note.GetResourceObservable("Raffica.Brush.Surface.Band"));
        return note;
    }

    /// <summary>
    /// Whether the document holds right-to-left text: a character of a strong right-to-left range (U+0590 to U+08FF, U+FB1D to U+FDFF, U+FE70 to U+FEFC: Arabic presentation forms B ends at U+FEFC, because U+FEFF is the byte order mark, a zero width no-break space that Latin text can hold) in the text or the deleted text of a run, or a direct <c>w:bidi</c> on a paragraph or <c>w:rtl</c> on a run that is on, in the body, a table, a content
    /// control, a hyperlink, a field, a tracked change, a note, a header or a footer. It does not read comments, shapes and text boxes, <c>w:bidiVisual</c> of a table, a <c>w:bidi</c> of a section, a style's markers, or right-to-left letters outside the basic plane (code points above U+FFFF; surrogate pairs are never judged). One linear pass that stops at the first hit, reads every string in place (no copy, no allocation per character or paragraph) and follows nesting with an
    /// explicit stack down to <see cref="MaxDepth"/>. The answer is a bool: no text of the document leaves the pass. It reads the model, so the caller must hold it still (an edit lease or a segment of the layout runner).
    /// </summary>
    /// <exception cref="OperationCanceledException">The token was cancelled; checked at every paragraph.</exception>
    public static bool Scan(WordDocument document, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        var blocks = new Stack<(IList<Block> Blocks, int Depth)>();
        var inlines = new Stack<(IList<Inline> Inlines, int Depth)>();
        if (Holds(document.Body.Blocks, blocks, inlines, token))
        {
            return true;
        }

        if (HoldsNotes(document.Footnotes, blocks, inlines, token) || HoldsNotes(document.Endnotes, blocks, inlines, token))
        {
            return true;
        }

        foreach (var part in document.HeadersFooters.Values)
        {
            if (Holds(part.Content.Blocks, blocks, inlines, token))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HoldsNotes(NoteCollection? notes, Stack<(IList<Block> Blocks, int Depth)> blocks, Stack<(IList<Inline> Inlines, int Depth)> inlines, CancellationToken token)
    {
        if (notes is null)
        {
            return false;
        }

        foreach (var note in notes.Notes)
        {
            if (Holds(note.Content.Blocks, blocks, inlines, token))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Holds(IList<Block> start, Stack<(IList<Block> Blocks, int Depth)> work, Stack<(IList<Inline> Inlines, int Depth)> inlineWork, CancellationToken token)
    {
        work.Push((start, 0));
        while (work.Count > 0)
        {
            var (list, depth) = work.Pop();
            for (var i = 0; i < list.Count; i++)
            {
                switch (list[i])
                {
                    case Paragraph paragraph:
                        token.ThrowIfCancellationRequested();
                        if (Holds(paragraph, inlineWork))
                        {
                            return true;
                        }

                        break;
                    case Table table when depth < MaxDepth:
                        for (var r = 0; r < table.Rows.Count; r++)
                        {
                            if (table.Rows[r] is not TableRow row)
                            {
                                continue;
                            }

                            for (var c = 0; c < row.Items.Count; c++)
                            {
                                if (row.Items[c] is TableCell cell)
                                {
                                    work.Push((cell.Blocks, depth + 1));
                                }
                            }
                        }

                        break;
                    case ContentControlBlock control when depth < MaxDepth:
                        work.Push((control.Content, depth + 1));
                        break;
                    default:
                        break;
                }
            }
        }

        return false;
    }

    private static bool Holds(Paragraph paragraph, Stack<(IList<Inline> Inlines, int Depth)> work)
    {
        if (paragraph.Properties.GetFlag(s_bidi))
        {
            return true;
        }

        work.Push((paragraph.Inlines, 0));
        while (work.Count > 0)
        {
            var (list, depth) = work.Pop();
            for (var i = 0; i < list.Count; i++)
            {
                switch (list[i])
                {
                    case Run run:
                        if (HoldsRun(run))
                        {
                            work.Clear();
                            return true;
                        }

                        break;
                    case Hyperlink link when depth < MaxDepth:
                        work.Push((link.Inlines, depth + 1));
                        break;
                    case SimpleField field when depth < MaxDepth:
                        work.Push((field.Inlines, depth + 1));
                        break;
                    case TrackedChange change when depth < MaxDepth:
                        work.Push((change.Inlines, depth + 1));
                        break;
                    case ContentControlInline control when depth < MaxDepth:
                        work.Push((control.Inlines, depth + 1));
                        break;
                    default:
                        break;
                }
            }
        }

        return false;
    }

    private static bool HoldsRun(Run run)
    {
        if (run.Properties.GetFlag(s_rtl))
        {
            return true;
        }

        for (var i = 0; i < run.Content.Count; i++)
        {
            var text = run.Content[i] switch
            {
                TextContent plain => plain.Text,
                DeletedText deleted => deleted.Text,
                _ => null,
            };
            if (text is not null && HoldsRightToLeftCharacter(text))
            {
                return true;
            }
        }

        return false;
    }

    // A plain loop over the string in place: most letters are below U+0590 and leave after one comparison. (The vectorized IndexOfAnyInRange allocated about 290 bytes a call in the unoptimized build of the generic.)
    private static bool HoldsRightToLeftCharacter(string text)
    {
        foreach (var c in text)
        {
            if (c >= 0x0590 && (c <= 0x08FF || (c >= 0xFB1D && c <= 0xFDFF) || (c >= 0xFE70 && c <= 0xFEFC)))
            {
                return true;
            }
        }

        return false;
    }
}
