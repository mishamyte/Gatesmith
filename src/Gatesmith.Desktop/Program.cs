namespace Gatesmith.Desktop;

using System.Globalization;
using Avalonia;
using Avalonia.Logging;
using Gatesmith.App;
using Gatesmith.App.Diagnostics;
using Gatesmith.Device;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // A crash would otherwise leave no trace: there is no console, and app.log keeps only Avalonia's warnings.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception crash)
            {
                WriteCrash(crash);
            }
        };

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// Also used by the XAML previewer. Avalonia's warnings and errors go to <c>app.log</c> in the sessions folder,
    /// which the diagnostic log for support includes.
    /// </summary>
    public static AppBuilder BuildAvaloniaApp()
    {
        Logger.Sink = new FileLogSink(Path.Combine(new SessionStore(SessionStore.DefaultRoot).Folder, "app.log"));
        return AppBuilder.Configure(() => new GatesmithApp(new SerialReaderPorts()))
            .UsePlatformDetect()
            .WithInterFont();
    }

    /// <summary>
    /// Writes crash-&lt;time&gt;.txt into Gatesmith's data folder, or into a Gatesmith folder in the temp folder when
    /// the data folder is what failed. The crash goes on either way.
    /// </summary>
    private static void WriteCrash(Exception crash)
    {
        var name = $"crash-{DateTime.Now.ToString(SessionFiles.Stamp, CultureInfo.InvariantCulture)}.txt";
        var folders = new Func<string>[]
        {
            () => SessionStore.DefaultRoot,
            () => Path.Combine(Path.GetTempPath(), "Gatesmith"),
        };
        foreach (var folder in folders)
        {
            try
            {
                var path = folder();
                Directory.CreateDirectory(path);
                File.WriteAllText(Path.Combine(path, name), crash.ToString());
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
