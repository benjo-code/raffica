namespace Raffica.Sheets.Tests.Support;

/// <summary>Collects what is written and passes something else on when it is closed.</summary>
internal sealed class Rewriting(Stream target, Func<byte[], byte[]> change) : MemoryStream
{
    private bool _isClosed;

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_isClosed)
        {
            _isClosed = true;
            target.Write(change(ToArray()));
            target.Dispose();
        }

        base.Dispose(disposing);
    }
}
