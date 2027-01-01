using System.Buffers.Binary;
using Avalonia.Input;
using Avalonia.Input.Platform;

namespace Raffica.Sheets.Editing;

/// <summary>What is on the clipboard of the system, as far as Sheets reads and writes it. All three null: nothing of it.</summary>
/// <param name="Text">What every other program reads: a tab between two cells and a line for each row.</param>
/// <param name="Cells">The bytes of a <see cref="Clipboard.CellFragment"/>. They can come from any program.</param>
/// <param name="Id">Which copy it is. Only a claim, as the bytes are.</param>
internal sealed record ClipContent(string? Text, byte[]? Cells, Guid? Id)
{
    /// <summary>For one that was copied here, and not on the clipboard: the state of the workbook at the copy.</summary>
    public long State { get; init; }

    /// <summary>Likewise: what was found out about the text file it comes from, null for a workbook. Another type of a column makes another workbook with the same <see cref="State"/>.</summary>
    public object? File { get; init; }

    /// <summary>Likewise: whether there is no text because a result is not current.</summary>
    public bool HasOldResults { get; init; }
}

/// <summary>The clipboard as the cells see it. Neither of the two throws, and both end.</summary>
internal interface ISheetsClipboard
{
    /// <summary>Puts this in the place of everything that is there. False when that failed.</summary>
    Task<bool> WriteAsync(ClipContent content);

    /// <summary>What is there now. Null when it could not be read.</summary>
    Task<ClipContent?> ReadAsync();
}

/// <summary>
/// The clipboard of the system: plain text, and beside it the cells and the id of the copy in two formats of Sheets. Both have their length in front, because a system can give back
/// more bytes than were put there.
/// </summary>
internal sealed class AvaloniaSheetsClipboard(Func<IClipboard?> clipboard) : ISheetsClipboard
{
    internal static readonly DataFormat<byte[]> Cells = DataFormat.CreateBytesPlatformFormat(NameOf("cells", OperatingSystem.IsMacOS()));
    internal static readonly DataFormat<byte[]> Source = DataFormat.CreateBytesPlatformFormat(NameOf("source", OperatingSystem.IsMacOS()));

    private const int GuidLength = 16;

    // The program that has the clipboard is asked, and it may be one that does not answer. The entries wait behind a paste.
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(10);

    /// <summary>The name of one of the two formats. macOS takes a type identifier only: the bytes under any other name reach no second program.</summary>
    internal static string NameOf(string part, bool macOs) => macOs ? $"io.github.benjo-code.raffica.sheets.{part}" : $"application/x-raffica-sheets-{part}";

    public async Task<bool> WriteAsync(ClipContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        try
        {
            if (clipboard() is not { } system)
            {
                return false;
            }

            var item = new DataTransferItem();
            if (content.Text is { } text)
            {
                item.SetText(text);
            }

            if (content.Cells is { } cells)
            {
                item.Set(Cells, Framed(cells));
            }

            if (content.Id is { } id)
            {
                item.Set(Source, Framed(id.ToByteArray()));
            }

            var transfer = new DataTransfer();
            transfer.Add(item);
            await system.SetDataAsync(transfer).WaitAsync(s_patience);
            await KeepAsync(system);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Busy, or not there. The exception is not kept, as it could name what was copied.
            return false;
        }
    }

    // Windows would ask for it when it is pasted, and get nothing once Sheets is closed. It is there all the same when this fails.
    private static async Task KeepAsync(IClipboard system)
    {
        try
        {
            await system.FlushAsync().WaitAsync(s_patience);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }
    }

    public async Task<ClipContent?> ReadAsync()
    {
        try
        {
            return clipboard() is { } system ? await ReadAsync(system).WaitAsync(s_patience) : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static async Task<ClipContent> ReadAsync(IClipboard system)
    {
        using var transfer = await system.TryGetDataAsync();
        if (transfer is null)
        {
            return new ClipContent(null, null, null);
        }

        var id = Unframed(await transfer.TryGetValueAsync(Source));
        return new ClipContent(await transfer.TryGetTextAsync(), Unframed(await transfer.TryGetValueAsync(Cells)), id is { Length: GuidLength } ? new Guid(id) : null);
    }

    internal static byte[] Framed(byte[] bytes)
    {
        var framed = new byte[sizeof(int) + bytes.Length];
        BinaryPrimitives.WriteInt32LittleEndian(framed, bytes.Length);
        bytes.CopyTo(framed, sizeof(int));
        return framed;
    }

    /// <summary>Null for what is none of ours or was cut off.</summary>
    internal static byte[]? Unframed(byte[]? framed) =>
        framed is { Length: >= sizeof(int) } && BinaryPrimitives.ReadInt32LittleEndian(framed) is >= 0 and var length && length <= framed.Length - sizeof(int)
            ? framed[sizeof(int)..(sizeof(int) + length)]
            : null;
}
