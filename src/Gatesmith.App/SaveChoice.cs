namespace Gatesmith.App;

/// <summary>Where the user chose to save a file: a local path, a document with only a stream, or nowhere.</summary>
public abstract record SaveChoice
{
    private SaveChoice()
    {
    }

    /// <summary>Gets a place Gatesmith cannot write to: the platform saves no files.</summary>
    public static SaveChoice Nowhere { get; } = new None();

    /// <summary>A file with a local path.</summary>
    public static SaveChoice AtPath(string path) => new Local(path);

    /// <summary>A file with a local path, which is also what the user is told.</summary>
    public sealed record Local(string Path) : SaveChoice;

    /// <summary>A place with no local path (an Android document, a cloud drive), written through its stream.</summary>
    /// <param name="Name">The file's name, for the user.</param>
    /// <param name="OpenWrite">
    /// Opens it for writing from its start, emptying it; throws <see cref="IOException"/> when it cannot.
    /// </param>
    /// <param name="Discard">
    /// After a failed export, told whether the export opened the document: removes it when it was opened (so emptied)
    /// or the picker made it, and keeps a file the user chose to replace that was never opened. False when one it
    /// should remove is left behind; never throws.
    /// </param>
    public sealed record Document(string Name, Func<Task<Stream>> OpenWrite, Func<bool, Task<bool>> Discard)
        : SaveChoice;

    private sealed record None : SaveChoice;
}
