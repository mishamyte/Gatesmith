namespace Gatesmith.App;

using Avalonia.Threading;
using Gatesmith.App.ViewModels;

/// <summary>
/// Looks at the ports for <see cref="AutoConnect"/> now and every 2 s, on the UI thread, while the app is in front.
/// <see cref="Leave"/> stops it (a phone's app left for another: every look wakes the phone, and nothing can be shown);
/// <see cref="Return"/> looks at once and goes on, so a converter plugged in or out meanwhile is seen. An error in a
/// watch reaches the crash handler, as one in a command does.
/// </summary>
internal sealed class PortWatch : IDisposable
{
    private readonly MainViewModel main;
    private IDisposable? timer;

    public PortWatch(MainViewModel main)
    {
        this.main = main;
        Return();
    }

    /// <summary>Stops looking until <see cref="Return"/>.</summary>
    public void Leave()
    {
        timer?.Dispose();
        timer = null;
    }

    /// <summary>Looks now, then every 2 s; nothing more when it is looking already.</summary>
    public void Return()
    {
        if (timer is not null)
        {
            return;
        }

        Dispatcher.UIThread.Post(Look);
        timer = DispatcherTimer.Run(
            () =>
            {
                Look();
                return true;
            },
            TimeSpan.FromSeconds(2));
    }

    public void Dispose() => Leave();

    private async void Look() => await main.AutoConnect.WatchAsync();
}
