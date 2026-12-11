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
    public MemoryStream? Document { get; set; }

    /// <summary>Gets or sets what opening <see cref="Document"/> throws, as a document no one can write.</summary>
    public IOException? DocumentFails { get; set; }

    /// <summary>Gets a value indicating whether a failed export discarded <see cref="Document"/>.</summary>
    public bool Discarded { get; private set; }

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
            : Document is { } d ? new SaveChoice(
                null,
                name,
                () => DocumentFails is { } e ? Task.FromException<Stream>(e) : Task.FromResult<Stream>(d),
                () =>
                {
                    Discarded = true;
                    return Task.CompletedTask;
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
