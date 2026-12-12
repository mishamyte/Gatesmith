namespace Gatesmith.Android;

using Avalonia;
using Avalonia.Android;
using Avalonia.Logging;
using Gatesmith.App;
using Gatesmith.App.Diagnostics;
using Gatesmith.Device;
using Gatesmith.Transport.Android;
using global::Android.App;
using global::Android.Runtime;

/// <summary>
/// The Android head: the shared shell with readers on the USB host, installing firmware as the desktop does, with the
/// app kept running and the phone awake meanwhile (<see cref="MainActivity.ShowUpdate"/>). Its data (sessions,
/// backups, preferences) stays on the device, out of Android's cloud backup. A crash leaves crash-*.txt next to
/// <c>sessions</c>, as on desktop.
/// </summary>
[Application(Label = "Gatesmith", Icon = "@mipmap/icon", AllowBackup = false)]
public sealed class AndroidApp(IntPtr javaReference, JniHandleOwnership transfer)
    : AvaloniaAndroidApplication<GatesmithApp>(javaReference, transfer)
{
    protected override AppBuilder CreateAppBuilder() =>
        AppBuilder.Configure(() => new GatesmithApp(
                new AndroidReaderPorts(new UsbConverters(this)), new OldTypeFlasher(), MainActivity.ShowUpdate))
            .UseAndroid();

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        AppDomain.CurrentDomain.UnhandledException += CrashFile.OnUnhandled;
        AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => CrashFile.Write(e.Exception);
        Logger.Sink = new FileLogSink(CrashFile.AppLog);
        return base.CustomizeAppBuilder(builder);
    }
}
