namespace Gatesmith.App.Tests;

/// <summary>A platform whose folder opening the test decides; it records the folders asked for.</summary>
public sealed class FakePlatform(Func<string, Task<bool>>? open = null) : IPlatform
{
    public List<string> Opened { get; } = [];

    public Task<bool> OpenFolderAsync(string folder)
    {
        Opened.Add(folder);
        return open?.Invoke(folder) ?? Task.FromResult(true);
    }
}
