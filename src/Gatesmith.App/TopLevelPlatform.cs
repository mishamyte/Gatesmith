namespace Gatesmith.App;

using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Gatesmith.App.Localization;

/// <summary>
/// The platform behind the app's window or view, found when needed (an Android view can be re-attached).
/// </summary>
internal sealed class TopLevelPlatform(Func<TopLevel?> topLevel) : IPlatform
{
    public bool CanOpenFolders => !OperatingSystem.IsAndroid();

    public async Task<bool> OpenFolderAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        return topLevel() is { } top && await top.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
    }

    public async Task<SaveChoice?> PickZipToSaveAsync(string name)
    {
        if (topLevel() is not { StorageProvider.CanSave: true } top)
        {
            return SaveChoice.Nowhere;
        }

        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = name,
            DefaultExtension = "zip",
            FileTypeChoices = [new FilePickerFileType("Zip") { Patterns = ["*.zip"] }],
            ShowOverwritePrompt = true,
        });
        if (file is null)
        {
            return null;
        }

        if (file.TryGetLocalPath() is { } path)
        {
            file.Dispose();
            return SaveChoice.AtPath(path);
        }

        // An Android document, written through its stream. Disposing the item only drops its activity, so the item
        // goes with the choice.
        return new SaveChoice(null, file.Name, () => OpenWriteAsync(file), () => DiscardAsync(file));
    }

    public async Task<PickedFile?> PickFirmwareAsync(int maxBytes)
    {
        if (topLevel() is not { StorageProvider.CanOpen: true } top)
        {
            throw new IOException("this platform cannot open files");
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(Localizer.Instance["Firmware_FileType"]) { Patterns = ["*.rom"] },
                FilePickerFileTypes.All,
            ],
        });
        if (files.Count == 0)
        {
            return null;
        }

        using var file = files[0];
        await using var input = await file.OpenReadAsync();
        using var read = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = await input.ReadAsync(buffer)) > 0)
        {
            read.Write(buffer, 0, n);
            if (read.Length > maxBytes)
            {
                throw new InvalidDataException($"{file.Name} is larger than {maxBytes} bytes");
            }
        }

        return new PickedFile(file.Name, read.ToArray());
    }

    /// <summary>Opens a document for writing; any platform error (Java's, on Android) is an IOException.</summary>
    private static async Task<Stream> OpenWriteAsync(IStorageFile file)
    {
        try
        {
            return await file.OpenWriteAsync();
        }
        catch (Exception e) when (e is not (IOException or OperationCanceledException))
        {
            throw new IOException($"cannot write {file.Name}: {e.Message}", e);
        }
    }

    /// <summary>Deletes a document an export could not fill, best effort: the export's error is what counts.</summary>
    private static async Task DiscardAsync(IStorageFile file)
    {
        try
        {
            await file.DeleteAsync();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Left behind: the user was told the export failed.
        }
    }
}
