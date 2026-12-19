namespace Gatesmith.App.Tests;

/// <summary>A platform whose folder opening the test decides; it records the folders asked for.</summary>
public sealed class FakePlatform(Func<string, Task<bool>>? open = null) : IPlatform
{
    public List<string> Opened { get; } = [];

    public bool CanOpenFolders { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether a converter needs a driver, as on Windows.</summary>
    public bool NeedsDriver { get; set; } = true;

    /// <summary>Gets the web pages the app asked the browser for.</summary>
    public List<Uri> Pages { get; } = [];

    /// <summary>Gets or sets a value indicating whether the browser does not open.</summary>
    public bool PagesFail { get; set; }

    /// <summary>Gets or sets the path the save picker answers with; null cancels.</summary>
    public string? SaveTo { get; set; }

    /// <summary>Gets or sets a value indicating whether the platform cannot save where the user chose.</summary>
    public bool NotLocal { get; set; }

    /// <summary>
    /// Gets or sets how a document with no local path, which the save picker answers with as on Android, opens: anew
    /// each time, as a platform's does.
    /// </summary>
    public Func<Stream>? Document { get; set; }

    /// <summary>Gets or sets what opening <see cref="Document"/> throws, as a document no one can write.</summary>
    public IOException? DocumentFails { get; set; }

    /// <summary>Gets or sets a value indicating whether a discarded document stays (it cannot be deleted).</summary>
    public bool DiscardFails { get; set; }

    /// <summary>Gets how many times <see cref="Document"/> was opened.</summary>
    public int Opens { get; private set; }

    /// <summary>Gets a value indicating whether a failed export discarded <see cref="Document"/>.</summary>
    public bool Discarded { get; private set; }

    /// <summary>Gets the names the save picker suggested.</summary>
    public List<string> Suggested { get; } = [];

    /// <summary>Gets or sets the file the firmware picker answers with; null cancels.</summary>
    public PickedFile? Firmware { get; set; }

    /// <summary>Gets or sets what the firmware picker throws, as a file that cannot be read.</summary>
    public Exception? FirmwareFails { get; set; }

    /// <summary>Gets what the app told of a running update, in order; null when it ended.</summary>
    public List<UpdateNotice?> Updates { get; } = [];

    /// <summary>Gets what the app gave to call when the phone does not let the update go on off screen.</summary>
    public Action? Unguarded { get; private set; }

    /// <summary>
    /// Gets or sets a value indicating whether the phone refuses an update as it starts, from inside the call that
    /// tells of it, as Android's head does when its service cannot start.
    /// </summary>
    public bool RefusesAtStart { get; set; }

    /// <summary>Gets whether an update was shown running (a notice) or ended (null), each time that changed.</summary>
    public List<bool> Awake
    {
        get
        {
            var on = Updates.Select(u => u is not null).ToList();
            return [.. on.Where((o, i) => i == 0 || o != on[i - 1])];
        }
    }

    public void ShowUpdate(UpdateNotice? notice, Action unguarded)
    {
        var starting = notice is not null && Updates.LastOrDefault() is null;
        Updates.Add(notice);
        Unguarded = unguarded;
        if (RefusesAtStart && starting)
        {
            unguarded();
        }
    }

    public Task<SaveChoice?> PickZipToSaveAsync(string name)
    {
        Suggested.Add(name);
        return Task.FromResult(
            NotLocal ? SaveChoice.Nowhere
            : Document is { } open ? new SaveChoice.Document(
                name,
                () =>
                {
                    if (DocumentFails is { } e)
                    {
                        return Task.FromException<Stream>(e);
                    }

                    Opens++;
                    return Task.FromResult(open());
                },
                () =>
                {
                    Discarded = true;
                    return Task.FromResult(!DiscardFails);
                })
            : SaveTo is { } path ? new SaveChoice.Local(path)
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

    public Task<bool> OpenPageAsync(Uri page)
    {
        Pages.Add(page);
        return Task.FromResult(!PagesFail);
    }
}
