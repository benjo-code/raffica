namespace Raffica.Hosting;

/// <summary>The signal of a closing window: cancelled once and then disposed (the token of a cancelled source stays usable), so the window itself needs no dispose.</summary>
internal sealed class CloseSignal
{
    private Action? _cancel;

    public CloseSignal()
    {
        var source = new CancellationTokenSource();
        Token = source.Token;
        _cancel = () =>
        {
            try
            {
                source.Cancel();
            }
            finally
            {
                source.Dispose();
            }
        };
    }

    public CancellationToken Token { get; }

    public void Cancel() => Interlocked.Exchange(ref _cancel, null)?.Invoke();
}
