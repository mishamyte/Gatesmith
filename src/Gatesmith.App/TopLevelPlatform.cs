namespace Gatesmith.App;

using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Gatesmith.App.Localization;

/// <summary>
/// The platform behind the app's window or view, found when needed (an Android view can be re-attached).
/// </summary>
internal sealed class TopLevelPlatform(Func<TopLevel?> topLevel) : IPlatform
{
    public async Task<bool> OpenFolderAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        return topLevel() is { } top && await top.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
    }

    public async Task<SaveChoice?> PickZipToSaveAsync(string name)
    {
        if (topLevel() is not { StorageProvider.CanSave: true } top)
        {
            return new SaveChoice(null);
        }

        using var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = name,
            DefaultExtension = "zip",
            FileTypeChoices = [new FilePickerFileType("Zip") { Patterns = ["*.zip"] }],
            ShowOverwritePrompt = true,
        });
        return file is null ? null : new SaveChoice(file.TryGetLocalPath());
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
}
