namespace Gatesmith.Desktop;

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
        AppDomain.CurrentDomain.UnhandledException += CrashFile.OnUnhandled;

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// Also used by the XAML previewer. Avalonia's warnings and errors go to <c>app.log</c> in the sessions folder,
    /// which Preferences opens.
    /// </summary>
    public static AppBuilder BuildAvaloniaApp()
    {
        Logger.Sink = new FileLogSink(CrashFile.AppLog);
        return AppBuilder.Configure(() => new GatesmithApp(new SerialReaderPorts(), new OldTypeFlasher()))
            .UsePlatformDetect()
            .WithInterFont();
    }
}
