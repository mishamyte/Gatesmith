namespace Gatesmith.App.Tests;

/// <summary>A platform whose folder opening the test decides; it records the folders asked for.</summary>
public sealed class FakePlatform(Func<string, Task<bool>>? open = null) : IPlatform
{
    public List<string> Opened { get; } = [];

    public bool CanOpenFolders { get; set; } = true;

    /// <summary>Gets or sets the path the save picker answers with; null cancels.</summary>
    public string? SaveTo { get; set; }

    /// <summary>Gets or sets a value indicating whether the platform cannot save where the user chose.</summary>
    public bool NotLocal { get; set; }

    /// <summary>Gets or sets a document with no local path the save picker answers with, as on Android.</summary>
    public Stream? Document { get; set; }

    /// <summary>Gets or sets what opening <see cref="Document"/> throws, as a document no one can write.</summary>
    public IOException? DocumentFails { get; set; }

    /// <summary>Gets or sets a value indicating whether a discarded document stays (it cannot be deleted).</summary>
    public bool DiscardFails { get; set; }

    /// <summary>
    /// Gets whether a failed export discarded <see cref="Document"/>, and with it whether it had opened it; null when
    /// it was not discarded.
    /// </summary>
    public bool? DiscardedOpened { get; private set; }

    /// <summary>Gets the names the save picker suggested.</summary>
    public List<string> Suggested { get; } = [];

    /// <summary>Gets or sets the file the firmware picker answers with; null cancels.</summary>
    public PickedFile? Firmware { get; set; }

    /// <summary>Gets or sets what the firmware picker throws, as a file that cannot be read.</summary>
    public Exception? FirmwareFails { get; set; }

    public Task<SaveChoice?> PickZipToSaveAsync(string name)
    {
        Suggested.Add(name);
        return Task.FromResult(
            NotLocal ? SaveChoice.Nowhere
            : Document is { } d ? new SaveChoice.Document(
                name,
                () => DocumentFails is { } e ? Task.FromException<Stream>(e) : Task.FromResult(d),
                opened =>
                {
                    DiscardedOpened = opened;
                    return Task.FromResult(!DiscardFails);
                })
            : SaveTo is { } path ? SaveChoice.AtPath(path)
            : null);
    }

    public Task<PickedFile?> PickFirmwareAsync(int maxBytes) =>
        FirmwareFails is { } e ? Task.FromException<PickedFile?>(e)
        : Firmware is { } f && f.Bytes.Length > maxBytes
            ? Task.FromException<PickedFile?>(new InvalidDataException($"{f.Name} is larger than {maxBytes} bytes"))
        : Task.FromResult(Firmware);

    public Task<bool> OpenFolderAsync(string folder)
    {
        Opened.Add(folder);
        return open?.Invoke(folder) ?? Task.FromResult(true);
    }
}
