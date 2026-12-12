namespace Gatesmith.App.Tests;

/// <summary>
/// A fact that needs Windows, such as one that locks a file (<see cref="FileLock"/>) or holds it with no sharing:
/// skipped elsewhere.
/// </summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "needs Windows, the one platform that enforces file locks and share modes";
        }
    }
}
