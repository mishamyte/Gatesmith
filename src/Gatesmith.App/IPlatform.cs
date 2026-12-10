namespace Gatesmith.App;

/// <summary>What the shell asks of the platform it runs on. Each head provides it; tests use a fake.</summary>
public interface IPlatform
{
    /// <summary>Shows <paramref name="folder"/> in the platform's file manager, creating it first.</summary>
    /// <returns>False when the platform could not show it.</returns>
    Task<bool> OpenFolderAsync(string folder);

    /// <summary>Asks where to save a zip file, suggesting <paramref name="name"/>.</summary>
    /// <returns>The path chosen, or null when the user cancelled or the platform has no local path for it. A file may
    /// exist there: the user agreed to replace it.</returns>
    Task<string?> PickZipToSaveAsync(string name);
}
