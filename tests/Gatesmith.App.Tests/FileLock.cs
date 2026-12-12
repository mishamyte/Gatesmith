namespace Gatesmith.App.Tests;

/// <summary>
/// Locks a whole file from another handle once taken, so a program that writes it fails as on a full disk. Only Windows
/// enforces the lock, so a test that takes one is a <see cref="WindowsFactAttribute"/>. It suits a file written through
/// a handle that stays open (the traffic log), which a read-only flag does not stop (<see cref="ReadOnlyFile"/>).
/// </summary>
public sealed class FileLock(string path) : IDisposable
{
    private FileStream? held;

    /// <summary>Locks the file, once; later calls do nothing.</summary>
    /// <exception cref="PlatformNotSupportedException">Not on Windows.</exception>
    public void Take()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("only Windows enforces a file lock");
        }

        if (held is null)
        {
            held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            held.Lock(0, long.MaxValue);
        }
    }

    public void Dispose() => held?.Dispose();
}
