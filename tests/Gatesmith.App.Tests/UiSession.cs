namespace Gatesmith.App.Tests;

using Avalonia.Headless;

/// <summary>One headless app for the tests that touch the UI thread, the app or the shared localizer.</summary>
public sealed class UiSession : IDisposable
{
    public HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));

    public void Dispose() => Session.Dispose();
}
