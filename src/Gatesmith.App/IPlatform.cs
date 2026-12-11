namespace Gatesmith.App;

/// <summary>What the shell asks of the platform it runs on. Each head provides it; tests use a fake.</summary>
public interface IPlatform
{
    /// <summary>Gets a value indicating whether a folder can be shown: not on Android (the app's is private).</summary>
    bool CanOpenFolders { get; }

    /// <summary>Shows <paramref name="folder"/> in the platform's file manager, creating it first.</summary>
    /// <returns>False when the platform could not show it.</returns>
    Task<bool> OpenFolderAsync(string folder);

    /// <summary>
    /// Asks where to save a zip file, suggesting <paramref name="name"/>; the picker asks before a file is replaced.
    /// </summary>
    /// <returns>
    /// Null when the user cancelled; otherwise where they chose, which may have no local path and is then written
    /// through <see cref="SaveChoice.OpenWrite"/>.
    /// </returns>
    Task<SaveChoice?> PickZipToSaveAsync(string name);

    /// <summary>Asks for a firmware file (.rom) and reads it.</summary>
    /// <returns>Null when the user cancelled.</returns>
    /// <exception cref="IOException">The file could not be read, or this platform opens no files.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
    /// <exception cref="InvalidDataException">The file is larger than <paramref name="maxBytes"/>.</exception>
    Task<PickedFile?> PickFirmwareAsync(int maxBytes);
}
