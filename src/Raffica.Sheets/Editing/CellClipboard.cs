using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Editing;

/// <summary>Cells that were copied and are on the clipboard, and the state that their workbook had then.</summary>
internal sealed record CellClip(Guid Id, WorkbookSession From, SheetId Sheet, CellRange Range, long State, bool IsCut);

/// <summary>What was written to the clipboard for a copy, to know it by.</summary>
/// <param name="Proof"><see cref="ProofOf"/> what was written, which can be large.</param>
/// <param name="File"><see cref="ClipContent.File"/>.</param>
internal sealed record CopiedClip(CellClip Clip, SheetsTab Tab, string Proof, object? File)
{
    /// <summary>A hash of the cells, or where there are none of the text: whatever has the same is the same. It takes its time, so it is not for the UI thread.</summary>
    public static string ProofOf(ClipContent content)
    {
        ArgumentNullException.ThrowIfNull(content);

        // A system can have line ends of its own.
        return content.Cells is { } cells
            ? "cells " + Convert.ToHexString(SHA256.HashData(cells))
            : "text " + Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes((content.Text ?? string.Empty).Replace("\r", string.Empty, StringComparison.Ordinal).AsSpan())));
    }

    /// <summary>Whether the clipboard has this very copy: the id, which is only a claim, and what was written with it.</summary>
    public bool IsIn(ClipContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return content.Id == Clip.Id && ProofOf(content) == Proof;
    }

    /// <summary>Whether the cells are in this workbook as they were copied.</summary>
    /// <param name="state">Its state now.</param>
    public bool Holds(WorkbookSession session, long state)
    {
        ArgumentNullException.ThrowIfNull(session);
        return ReferenceEquals(session, Clip.From) && state == Clip.State && ReferenceEquals(session.Csv, File);
    }
}

/// <summary>
/// Cut, copy and paste of a window. What is written and read goes one after the other in the order of the keys, and nobody waits for it: a paste that comes too early for the copy before it
/// is made behind it. Cells that were cut stay where they are until they are pasted. It belongs to the UI thread and is made for the first command.
/// </summary>
internal sealed class CellClipboard(ISheetsClipboard system)
{
    private CopiedClip? _written;
    private Taken? _taken;

    // Ends when everything that was asked of the clipboard before is done. It never fails.
    private Task _line = Task.CompletedTask;

    /// <summary>The outline is somewhere else or gone.</summary>
    public event Action? Changed;

    /// <summary>Something is to be said about a copy, whatever file is shown by now.</summary>
    public event Action<string>? Noted;

    /// <summary>What the outline is around, null for nothing or while it is being copied.</summary>
    public CellClip? Clip => _taken?.Clip;

    /// <summary>For tests: whether anything is on its way to or from the clipboard.</summary>
    internal bool IsBusy => !_line.IsCompleted;

    /// <summary>Whether a paste into this file moves the cells that were cut.</summary>
    public bool WouldMove(SheetsTab tab) => _taken is { IsCut: true } taken && ReferenceEquals(taken.Tab, tab) && ReferenceEquals(taken.Session, tab.Session);

    /// <summary>Copies the selected cells, or marks them as cut: they go when they are pasted.</summary>
    public void Take(SheetsTab tab, bool isCut)
    {
        ArgumentNullException.ThrowIfNull(tab);
        End();
        if (isCut)
        {
            tab.Session.ExpectEdit();
        }

        var taken = new Taken(tab, tab.Session, tab.ActiveSheet, tab.View.Cells.Position.Selection.Primary, isCut);
        _taken = taken;
        ShowOutline(taken);
        tab.Note(null);
        _line = CopyAsync(taken, _line);
        Changed?.Invoke();
    }

    /// <summary>Pastes what will be on the clipboard once everything is done that was asked for before, to the cells that are selected now.</summary>
    public void Paste(SheetsTab tab, PasteWhat what)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (tab.View.Cells.Scene is not { } scene)
        {
            return;
        }

        var (sheet, isMove) = (tab.ActiveSheet, what == PasteWhat.All && WouldMove(tab));
        var paste = new CellPaste(tab.Session, sheet, tab.View.Cells.Position.Selection.Primary, what, scene.Styles.Culture, isMove);
        var awaited = _taken is { Clip: null } taken ? taken : null;
        awaited?.IsAwaited = true;
        var reading = ReadAsync(paste, awaited, _line);
        _line = reading;
        tab.Entries.Make(new CellCommand(sheet, paste.Make)
        {
            Ready = reading,
            Needs = isMove ? EditNeeds.AllSheets : EditNeeds.Sheet,
            Shifts = isMove,
            SelectsChanged = true,
            Tells = outcome =>
            {
                if (outcome.IsDone && paste.Moved is { } moved && ReferenceEquals(moved, _written))
                {
                    // They are somewhere else now. Pasted once more they are a copy.
                    _written = moved with { Clip = moved.Clip with { IsCut = false } };
                }

                return paste.Tell(outcome);
            },
        });
    }

    /// <summary>Takes back the outline, and a cut with it. What was copied stays on the clipboard. False when there is no outline.</summary>
    public bool End()
    {
        if (_taken is not { } taken)
        {
            return false;
        }

        if (taken.Clip is { IsCut: true } clip && _written?.Clip == clip)
        {
            _written = _written with { Clip = clip with { IsCut = false } };
        }

        Drop(taken);
        if (taken.Clip is null && !taken.IsAwaited)
        {
            taken.Stop.Cancel();
        }

        return true;
    }

    /// <summary>A file has changed or shows another sheet: the outline goes with the first edit, and stays on its sheet.</summary>
    public void Follow(SheetsTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (ReferenceEquals(_written?.Tab, tab) && !ReferenceEquals(_written.Clip.From, tab.Session))
        {
            _written = null;
        }

        if (_taken is not { } taken || !ReferenceEquals(taken.Tab, tab))
        {
            return;
        }

        if (!ReferenceEquals(taken.Session, tab.Session)
            || (taken.Clip is { } clip && (tab.Session.Status.State != clip.State || !ReferenceEquals(tab.Session.Csv, taken.File))))
        {
            Drop(taken);
        }
        else
        {
            ShowOutline(taken);
        }
    }

    /// <summary>A file is closed. What was copied from it is on the clipboard, but nothing here keeps its workbook.</summary>
    public void Forget(SheetsTab tab)
    {
        if (ReferenceEquals(_written?.Tab, tab))
        {
            _written = null;
        }

        if (_taken is { } taken && ReferenceEquals(taken.Tab, tab))
        {
            Drop(taken);
        }
    }

    private void Drop(Taken taken)
    {
        if (ReferenceEquals(_taken, taken))
        {
            _taken = null;
            taken.Tab.View.Cells.Copied = null;
            Changed?.Invoke();
        }
    }

    private static void ShowOutline(Taken taken) => taken.Tab.View.Cells.Copied = taken.Tab.ActiveSheet == taken.Sheet ? taken.Range : null;

    private async Task CopyAsync(Taken taken, Task before)
    {
        // Behind the entries of its file first, then behind what was asked of the clipboard before.
        var content = await taken.Tab.Entries.CopyAsync(taken.Sheet, taken.Range, taken.Stop.Token);
        await before;
        if (content is not { Id: { } id } || !await system.WriteAsync(content))
        {
            Drop(taken);
            if (!taken.Stop.IsCancellationRequested)
            {
                Noted?.Invoke(SheetsStrings.NoteNotCopied);
            }

            return;
        }

        var proof = await Task.Run(() => CopiedClip.ProofOf(content));
        taken.File = content.File;
        taken.Clip = new CellClip(id, taken.Session, taken.Sheet, taken.Range, content.State, taken.IsCut);
        _written = new CopiedClip(taken.Clip, taken.Tab, proof, content.File);
        if (taken.Tab.IsClosed)
        {
            Forget(taken.Tab);
        }
        else
        {
            Follow(taken.Tab);
        }

        if (NoteOf(content) is { } note)
        {
            Noted?.Invoke(note);
        }
    }

    // What other programs, or this one later, will not get.
    private static string? NoteOf(ClipContent content) => (content.Cells, content.Text) switch
    {
        (null, null) => SheetsStrings.NoteCopiedHereOnly,
        (null, _) => SheetsStrings.NoteCopiedTextOnly,
        (_, null) => content.HasOldResults ? SheetsStrings.NoteCopiedNoText : SheetsStrings.NoteCopiedLongText,
        _ => null,
    };

    /// <returns>Why nothing is pasted, or null.</returns>
    private async Task<string?> ReadAsync(CellPaste paste, Taken? awaited, Task before)
    {
        await before;
        if (awaited is { Clip: null })
        {
            // What is there is not what the user copied last.
            return SheetsStrings.NoteCopyMissing;
        }

        if (await system.ReadAsync() is not { } content)
        {
            return SheetsStrings.NoteClipboardNotRead;
        }

        var written = _written;
        try
        {
            return await Task.Run(() => paste.Take(content, written));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return SheetsStrings.NoteClipboardNotRead;
        }
    }

    /// <summary>Cells that are being copied, or were.</summary>
    private sealed class Taken(SheetsTab tab, WorkbookSession session, SheetId sheet, CellRange range, bool isCut)
    {
        public SheetsTab Tab { get; } = tab;

        public WorkbookSession Session { get; } = session;

        public SheetId Sheet { get; } = sheet;

        public CellRange Range { get; } = range;

        public bool IsCut { get; } = isCut;

        /// <summary>Cancelled when nobody wants the copy any more.</summary>
        public CancellationTokenSource Stop { get; } = new();

        /// <summary>Null until it is on the clipboard.</summary>
        public CellClip? Clip { get; set; }

        /// <summary><see cref="ClipContent.File"/>.</summary>
        public object? File { get; set; }

        /// <summary>Whether a paste waits for it.</summary>
        public bool IsAwaited { get; set; }
    }
}
