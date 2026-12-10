namespace Gatesmith.Desktop;

using System.Globalization;
using Avalonia;
using Gatesmith.App;
using Gatesmith.Device;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // A crash would otherwise leave no trace: there is no console, and Avalonia logs only to a debugger.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception crash)
            {
                WriteCrash(crash);
            }
        };

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Also used by the XAML previewer.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure(() => new GatesmithApp(new SerialReaderPorts()))
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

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
