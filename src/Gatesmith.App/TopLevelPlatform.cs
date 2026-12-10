namespace Gatesmith.App;

using Avalonia.Controls;
using Avalonia.Platform.Storage;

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
}
