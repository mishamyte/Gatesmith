namespace Gatesmith.App;

using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Gatesmith.App.Localization;

/// <summary>
/// The platform behind the app's window or view, found when needed (an Android view can be re-attached). The head
/// shows a running firmware update through <paramref name="showUpdate"/> (Android's does); without one, nothing does.
/// The call goes to the head as it is: the head keeps <see cref="IPlatform.ShowUpdate"/>'s contract, as only it knows
/// which of its failures leave the update unguarded. <see cref="ShowUpdate"/> catches nothing.
/// </summary>
internal sealed class TopLevelPlatform(
    Func<TopLevel?> topLevel, Action<UpdateNotice?, Action>? showUpdate = null) : IPlatform
{
    public bool CanOpenFolders => !OperatingSystem.IsAndroid();

    public bool NeedsDriver => OperatingSystem.IsWindows();

    public void ShowUpdate(UpdateNotice? notice, Action unguarded) => showUpdate?.Invoke(notice, unguarded);

    public async Task<bool> OpenPageAsync(Uri page)
    {
        try
        {
            return topLevel() is { } top && await top.Launcher.LaunchUriAsync(page);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            // No browser to start (no program for https links): the page says where to go instead.
            return false;
        }
    }

    public async Task<bool> OpenFolderAsync(string folder)
    {
        if (!CanOpenFolders)
        {
            return false;
        }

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
            // Android's picker adds the default extension to the name whatever it ends with.
            SuggestedFileName = OperatingSystem.IsAndroid() ? Path.GetFileNameWithoutExtension(name) : name,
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
            return new SaveChoice.Local(path);
        }

        // An Android document, written through its stream. Disposing the item only drops its activity, so the item
        // goes with the choice. The picker may hand back a file the user chose to replace: a failed export must not
        // delete it unless it was opened, which empties it.
        var opened = false;
        return new SaveChoice.Document(
            file.Name,
            async () =>
            {
                var stream = await OpenWriteAsync(file);
                opened = true;
                return stream;
            },
            async () => (!opened && await HoldsBytesAsync(file)) || await DeleteAsync(file));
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

    /// <summary>
    /// Opens a document for writing. The ways a provider refuses (Java's exceptions on Android, Avalonia's "no
    /// stream") are IOExceptions; anything else is a bug and goes on to the crash handler.
    /// </summary>
    private static async Task<Stream> OpenWriteAsync(IStorageFile file)
    {
        try
        {
            return await file.OpenWriteAsync();
        }
        catch (Exception e) when (IsRefusal(e))
        {
            throw new IOException($"cannot write {file.Name}: {e.Message}", e);
        }
    }

    /// <summary>Whether an unopened document holds something; true when the provider cannot say (it is kept).</summary>
    private static async Task<bool> HoldsBytesAsync(IStorageFile file)
    {
        try
        {
            return (await file.GetBasicPropertiesAsync()).Size is not 0;
        }
        catch (Exception e) when (IsRefusal(e) || e is IOException)
        {
            return true;
        }
    }

    /// <summary>Deletes a document an export did not fill; false if it stays.</summary>
    private static async Task<bool> DeleteAsync(IStorageFile file)
    {
        try
        {
            await file.DeleteAsync();
            return true;
        }
        catch (Exception e) when (IsRefusal(e) || e is IOException)
        {
            return false;
        }
    }

    /// <summary>A storage provider's refusal: Java's exceptions on Android, or Avalonia's own.</summary>
    private static bool IsRefusal(Exception e) =>
        e is InvalidOperationException or UnauthorizedAccessException or NotSupportedException
        || e.GetType().FullName?.StartsWith("Java.", StringComparison.Ordinal) == true;
}
