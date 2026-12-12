namespace Gatesmith.App.Tests;

/// <summary>
/// Makes a file read-only, so the next write to it fails, until disposed: at once, or once taken (<see cref="Later"/>).
/// </summary>
public sealed class ReadOnlyFile : IDisposable
{
    private readonly string path;

    public ReadOnlyFile(string path)
        : this(path, true)
    {
    }

    private ReadOnlyFile(string path, bool now)
    {
        this.path = path;
        if (now)
        {
            Take();
        }
    }

    /// <summary>A file made read-only only once <see cref="Take"/> is called, such as from inside a write.</summary>
    public static ReadOnlyFile Later(string path) => new(path, false);

    public void Take() => File.SetAttributes(path, FileAttributes.ReadOnly);

    public void Dispose() => File.SetAttributes(path, FileAttributes.Normal);
}
