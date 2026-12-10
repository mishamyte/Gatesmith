namespace Gatesmith.App;

using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Gatesmith.App.Preferences;
using Gatesmith.App.Readers;
using Gatesmith.App.ViewModels;
using Gatesmith.App.Views;
using Gatesmith.Device;

/// <summary>
/// The app. With a desktop or single-view (Android) lifetime it builds the shell from the preferences in
/// <see cref="SessionStore.DefaultRoot"/> and shows it in the main window or view. Without a lifetime (the headless
/// tests, the XAML previewer) it only provides its styles and resources.
/// </summary>
public sealed class GatesmithApp(IReaderPorts ports) : Application
{
    /// <summary>Initializes a new instance of the <see cref="GatesmithApp"/> class that cannot reach readers.</summary>
    public GatesmithApp()
        : this(new NoReaderPorts())
    {
    }

    /// <summary>Gets the name and version the session records and backups give for the app.</summary>
    internal static string Tool =>
        "gatesmith-app " + (typeof(GatesmithApp).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?");

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                var window = new MainWindow();
                var main = CreateMain(SessionStore.DefaultRoot, new TopLevelPlatform(() => window), ports);
                window.DataContext = main;
                desktop.MainWindow = window;
                desktop.Exit += (_, _) => main.Reader.EndOnExit();
                break;
            case ISingleViewApplicationLifetime single:
                var view = new MainView();
                view.DataContext =
                    CreateMain(SessionStore.DefaultRoot, new TopLevelPlatform(() => TopLevel.GetTopLevel(view)), ports);
                single.MainView = view;
                break;
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Loads the preferences kept under <paramref name="root"/>, applies their language and theme, and builds the
    /// shell's view model, whose sessions go under <paramref name="root"/> too. Firmware is installed through
    /// <paramref name="flasher"/>: none until flashing exists, so the shell only checks firmware files.
    /// </summary>
    internal static MainViewModel CreateMain(
        string root, IPlatform platform, IReaderPorts ports, IFlasher? flasher = null)
    {
        var store = new PreferencesStore(Path.Combine(root, PreferencesStore.FileName));
        var loaded = store.Load();
        Appearance.Apply(loaded.Preferences);
        var sessions = new SessionStore(root);
        return new MainViewModel(
            new PreferencesViewModel(store, loaded, sessions.Folder, platform),
            new ReaderService(sessions, ports, Tool, flasher),
            platform);
    }
}
