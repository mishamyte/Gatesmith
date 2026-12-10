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
        AppBuilder.Configure<GatesmithApp>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    /// <summary>
    /// Writes crash-&lt;time&gt;.txt into Gatesmith's data folder, or into a Gatesmith folder in the temp folder when
    /// the data folder is what failed. The crash goes on either way.
    /// </summary>
    private static void WriteCrash(Exception crash)
    {
        var name = $"crash-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.txt";
        foreach (var folder in new[] { DataRoot(), Path.Combine(Path.GetTempPath(), "Gatesmith") })
        {
            try
            {
                if (folder is not null)
                {
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, name), crash.ToString());
                    return;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static string? DataRoot()
    {
        try
        {
            return SessionStore.DefaultRoot;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
