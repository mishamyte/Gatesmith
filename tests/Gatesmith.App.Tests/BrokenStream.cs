namespace Gatesmith.App.Tests;

/// <summary>
/// A document that opens but cannot be written, as one whose storage fills up or goes away. Closing leaves it open, so
/// a test can open it again, as a platform opens a document anew.
/// </summary>
public sealed class BrokenStream : MemoryStream
{
    public override void Write(byte[] buffer, int offset, int count) => throw new IOException("storage full");

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        Task.FromException(new IOException("storage full"));

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(new IOException("storage full"));

    protected override void Dispose(bool disposing)
    {
    }
}
