namespace Gatesmith.App;

/// <summary>What the shell asks of the platform it runs on. Each head provides it; tests use a fake.</summary>
public interface IPlatform
{
    /// <summary>Shows <paramref name="folder"/> in the platform's file manager, creating it first.</summary>
    /// <returns>False when the platform could not show it.</returns>
    Task<bool> OpenFolderAsync(string folder);

    /// <summary>
    /// Asks where to save a zip file, suggesting <paramref name="name"/>; the picker asks before a file is replaced.
    /// </summary>
    /// <returns>Null when the user cancelled; otherwise where they chose, which may have no local path.</returns>
    Task<SaveChoice?> PickZipToSaveAsync(string name);
}
