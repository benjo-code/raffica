using Raffica.Sheets.Editing;

namespace Raffica.SheetsApp.Tests.Editing;

/// <summary>A clipboard of the test alone. It gives back only what a real one can: the text, the bytes and the id.</summary>
internal sealed class FakeClipboard : ISheetsClipboard
{
    public ClipContent Content { get; set; } = new(null, null, null);

    /// <summary>Nothing can be read and nothing written.</summary>
    public bool IsBroken { get; set; }

    /// <summary>What a read or write waits for.</summary>
    public Task Gate { get; set; } = Task.CompletedTask;

    public int Writes { get; private set; }

    public int Reads { get; private set; }

    public async Task<bool> WriteAsync(ClipContent content)
    {
        Writes++;
        await Gate;
        if (!IsBroken)
        {
            Content = new ClipContent(content.Text, content.Cells?.ToArray(), content.Id);
        }

        return !IsBroken;
    }

    public async Task<ClipContent?> ReadAsync()
    {
        Reads++;
        await Gate;
        return IsBroken ? null : Content;
    }
}
