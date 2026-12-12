namespace Gatesmith.App.Tests;

using Gatesmith.Device;

/// <summary>A folder of its own under the system temp folder, removed afterwards if it can be.</summary>
public sealed class TempFolder : IDisposable
{
    public TempFolder() => Directory.CreateDirectory(Path);

    public string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gatesmith-app-tests", Guid.NewGuid().ToString("N"));

    public string File(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>The steps file of the one session recorded under this folder.</summary>
    public string StepsFile() => SessionFile(SessionFiles.Steps);

    /// <summary>The traffic log of the one session recorded under this folder.</summary>
    public string TrafficFile() => SessionFile(SessionFiles.Traffic);

    /// <summary>A failed cleanup must not replace the test's own result.</summary>
    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private string SessionFile(string name) =>
        Directory.GetFiles(Path, name, SearchOption.AllDirectories).Single();
}
