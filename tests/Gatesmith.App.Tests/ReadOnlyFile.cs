namespace Gatesmith.App.Tests;

/// <summary>Makes a file read-only, so the next write to it fails, until disposed.</summary>
public sealed class ReadOnlyFile : IDisposable
{
    private readonly string path;

    public ReadOnlyFile(string path)
    {
        this.path = path;
        File.SetAttributes(path, FileAttributes.ReadOnly);
    }

    public void Dispose() => File.SetAttributes(path, FileAttributes.Normal);
}
