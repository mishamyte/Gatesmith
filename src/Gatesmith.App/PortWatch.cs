namespace Gatesmith.App;

using Avalonia.Threading;
using Gatesmith.App.ViewModels;

/// <summary>
/// Looks at the ports for <see cref="AutoConnect"/> now and every 2 s (the timer on the UI thread, the listing off
/// it), until <see cref="Leave"/>: the Android head calls it when the app goes to the background, where looking costs
/// battery and nothing can be shown. <see cref="Return"/> looks at once and goes on, so a converter plugged in or out
/// meanwhile is seen. Once disposed it stays stopped. An error in a watch reaches the crash handler, as one in a
/// command does.
/// </summary>
internal sealed class PortWatch : IDisposable
{
    private readonly MainViewModel main;
    private IDisposable? timer;
    private bool disposed;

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

    /// <summary>Looks now, then every 2 s; nothing more when it is looking already or disposed.</summary>
    public void Return()
    {
        if (timer is not null || disposed)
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

    public void Dispose()
    {
        disposed = true;
        Leave();
    }

    private async void Look() => await main.AutoConnect.WatchAsync();
}
