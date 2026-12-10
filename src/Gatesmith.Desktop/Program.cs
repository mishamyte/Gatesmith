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

    /// <summary>Writes crash-&lt;time&gt;.txt into Gatesmith's data folder, if it can; the crash goes on either way.</summary>
    private static void WriteCrash(Exception crash)
    {
        try
        {
            var root = SessionStore.DefaultRoot;
            Directory.CreateDirectory(root);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            File.WriteAllText(Path.Combine(root, $"crash-{stamp}.txt"), crash.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
        }
    }
}
