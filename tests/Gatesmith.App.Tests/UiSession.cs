namespace Gatesmith.App.Tests;

using Avalonia.Headless;

/// <summary>
/// One headless session (one UI thread) for the tests that touch the UI or the shared localizer. Each dispatch gets
/// a new app (StartNew's default isolation); the static localizer carries over.
/// </summary>
public sealed class UiSession : IDisposable
{
    public HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));

    public void Dispose() => Session.Dispose();
}
