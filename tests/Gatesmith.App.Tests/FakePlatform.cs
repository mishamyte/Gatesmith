namespace Gatesmith.App.Tests;

/// <summary>A platform whose folder opening the test decides; it records the folders asked for.</summary>
public sealed class FakePlatform(Func<string, Task<bool>>? open = null) : IPlatform
{
    public List<string> Opened { get; } = [];

    /// <summary>Gets or sets the path the save picker answers with; null cancels.</summary>
    public string? SaveTo { get; set; }

    /// <summary>Gets or sets a value indicating whether the place chosen has no local path.</summary>
    public bool NotLocal { get; set; }

    /// <summary>Gets the names the save picker suggested.</summary>
    public List<string> Suggested { get; } = [];

    public Task<SaveChoice?> PickZipToSaveAsync(string name)
    {
        Suggested.Add(name);
        return Task.FromResult(NotLocal ? new SaveChoice(null) : SaveTo is { } path ? new SaveChoice(path) : null);
    }

    public Task<bool> OpenFolderAsync(string folder)
    {
        Opened.Add(folder);
        return open?.Invoke(folder) ?? Task.FromResult(true);
    }
}
