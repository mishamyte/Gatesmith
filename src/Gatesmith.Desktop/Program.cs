namespace Gatesmith.Desktop;

using Avalonia;
using Gatesmith.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    /// <summary>Also used by the XAML previewer.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<GatesmithApp>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
