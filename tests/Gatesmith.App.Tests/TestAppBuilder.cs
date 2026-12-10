namespace Gatesmith.App.Tests;

using Avalonia;
using Avalonia.Headless;

/// <summary>The app on the headless platform, drawn with Skia so frames can be captured.</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<GatesmithApp>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
