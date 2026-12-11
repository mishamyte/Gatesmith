namespace Gatesmith.App;

/// <summary>Where the user chose to save a file.</summary>
/// <param name="Path">Its local path, or null when the place has none (an Android document, a cloud drive).</param>
/// <param name="Name">What to call it for the user: the path, or the file's name.</param>
/// <param name="OpenWrite">
/// Opens a place with no local path for writing, from its start; null when the platform cannot write there either.
/// </param>
public sealed record SaveChoice(string? Path, string Name, Func<Task<Stream>>? OpenWrite = null)
{
    /// <summary>A place Gatesmith cannot write to: the platform saves no files.</summary>
    public static SaveChoice Nowhere { get; } = new(null, string.Empty);

    /// <summary>A file with a local path.</summary>
    public static SaveChoice AtPath(string path) => new(path, path);
}
