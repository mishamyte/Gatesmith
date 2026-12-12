namespace Gatesmith.App.Tests;

/// <summary>
/// Locks a whole file from another handle once taken, so a program that writes it fails as on a full disk. Only Windows
/// enforces the lock, so a test that makes one is a <see cref="WindowsFactAttribute"/>. It suits a file written through
/// a handle that stays open (the traffic log), which a read-only flag does not stop (<see cref="ReadOnlyFile"/>).
/// </summary>
public sealed class FileLock : IDisposable
{
    private readonly FileStream held;
    private bool taken;

    private FileLock(string path) =>
        held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>
    /// A lock taken once <see cref="Take"/> is called, such as from inside a write. The file opens now, in the test's
    /// own setup, so a failure shows there and not inside the code under test.
    /// </summary>
    /// <exception cref="PlatformNotSupportedException">Not on Windows.</exception>
    public static FileLock Later(string path) => OperatingSystem.IsWindows()
        ? new FileLock(path)
        : throw new PlatformNotSupportedException("only Windows enforces a file lock");

    /// <summary>Locks the file, once; later calls do nothing.</summary>
    public void Take()
    {
        // Always Windows here, as Later refused elsewhere: the check tells the platform analyzer that Lock runs on
        // Windows only.
        if (!taken && OperatingSystem.IsWindows())
        {
            held.Lock(0, long.MaxValue);
            taken = true;
        }
    }

    public void Dispose() => held.Dispose();
}
