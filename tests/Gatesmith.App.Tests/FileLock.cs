namespace Gatesmith.App.Tests;

/// <summary>
/// Locks a whole file from another handle once taken, so a program that writes it fails as on a full disk. Only
/// Windows enforces the lock (<see cref="Works"/>).
/// </summary>
public sealed class FileLock(string path) : IDisposable
{
    private FileStream? held;

    /// <summary>Gets a value indicating whether a lock stops another handle's writes here.</summary>
    public static bool Works => OperatingSystem.IsWindows();

    /// <summary>Locks the file, once; later calls do nothing.</summary>
    public void Take()
    {
        if (held is null && OperatingSystem.IsWindows())
        {
            held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            held.Lock(0, long.MaxValue);
        }
    }

    public void Dispose() => held?.Dispose();
}
