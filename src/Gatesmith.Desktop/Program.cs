namespace Gatesmith.Desktop;

using Avalonia;
using Avalonia.Logging;
using Gatesmith.App;
using Gatesmith.App.Diagnostics;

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
                CrashFile.Write(crash);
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
        Logger.Sink = new FileLogSink(CrashFile.AppLog);
        return AppBuilder.Configure(() => new GatesmithApp(new SerialReaderPorts()))
            .UsePlatformDetect()
            .WithInterFont();
    }
}
