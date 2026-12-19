namespace Gatesmith.App;

/// <summary>
/// What the shell asks of the platform it runs on: <see cref="TopLevelPlatform"/> on every head (it tells Android apart
/// itself); tests use a fake.
/// </summary>
public interface IPlatform
{
    /// <summary>Gets a value indicating whether a folder can be shown: not on Android (the app's is private).</summary>
    bool CanOpenFolders { get; }

    /// <summary>
    /// Gets a value indicating whether a converter needs a driver the user installs: on Windows, Iron Logic's. Linux's
    /// kernel has one (the udev rule hands it the converters), and the Android app drives the converter itself.
    /// </summary>
    bool NeedsDriver { get; }

    /// <summary>Opens <paramref name="page"/> in the browser.</summary>
    /// <returns>False when the platform could not open it.</returns>
    Task<bool> OpenPageAsync(Uri page);

    /// <summary>Shows <paramref name="folder"/> in the platform's file manager, creating it first.</summary>
    /// <returns>False when the platform could not show it.</returns>
    Task<bool> OpenFolderAsync(string folder);

    /// <summary>
    /// Asks where to save a zip file, suggesting <paramref name="name"/>; the picker asks before a file is replaced.
    /// </summary>
    /// <returns>
    /// Null when the user cancelled; otherwise where they chose: a local path, a document written through its
    /// stream (<see cref="SaveChoice.Document"/>), or <see cref="SaveChoice.Nowhere"/> when the platform cannot save.
    /// </returns>
    Task<SaveChoice?> PickZipToSaveAsync(string name);

    /// <summary>Asks for a firmware file (.rom) and reads it.</summary>
    /// <returns>Null when the user cancelled.</returns>
    /// <exception cref="IOException">The file could not be read, or this platform opens no files.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
    /// <exception cref="InvalidDataException">The file is larger than <paramref name="maxBytes"/>.</exception>
    Task<PickedFile?> PickFirmwareAsync(int maxBytes);

    /// <summary>
    /// Tells that a firmware update runs and how far it is (<paramref name="notice"/>), or with null that it ended. On
    /// Android the screen stays on meanwhile, and a foreground service shows the notice from the start and, once the
    /// app leaves the screen, keeps it running and the phone awake, so neither sleep nor Android stops the update
    /// halfway. When the phone does not allow that, or what keeps the update going could not start or stopped, the
    /// platform calls <paramref name="unguarded"/>, at once (from inside this call) or later, on any thread: the app
    /// must then stay on screen until the update ends. Nothing to do on a desktop. Called on the UI thread as the
    /// update starts, as it goes (its progress, the language) and as it ends, the start and end from inside the
    /// update's run, so it must not throw.
    /// </summary>
    void ShowUpdate(UpdateNotice? notice, Action unguarded);
}
