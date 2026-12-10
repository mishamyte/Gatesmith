namespace Gatesmith.App;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Gatesmith.App.Preferences;
using Gatesmith.App.ViewModels;
using Gatesmith.App.Views;
using Gatesmith.Device;

/// <summary>
/// The app: loads the preferences, applies them, and opens the main window (desktop) or view (Android). Without a
/// lifetime (the headless tests) it only provides the theme.
/// </summary>
public sealed class GatesmithApp : Application
{
    private TopLevel? topLevel;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime or ISingleViewApplicationLifetime)
        {
            var root = SessionStore.DefaultRoot;
            var store = new PreferencesStore(Path.Combine(root, "preferences.json"));
            var main = new MainViewModel(store, new SessionStore(root).Folder, OpenFolderAsync);

            switch (ApplicationLifetime)
            {
                case IClassicDesktopStyleApplicationLifetime desktop:
                    var window = new MainWindow { DataContext = main };
                    desktop.MainWindow = window;
                    topLevel = window;
                    break;
                case ISingleViewApplicationLifetime single:
                    var view = new MainView { DataContext = main };
                    single.MainView = view;
                    view.AttachedToVisualTree += (_, _) => topLevel = TopLevel.GetTopLevel(view);
                    break;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async Task<bool> OpenFolderAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        return topLevel is not null && await topLevel.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
    }
}
