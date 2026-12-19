namespace Gatesmith.App;

using Avalonia.Threading;
using Gatesmith.App.ViewModels;

/// <summary>
/// Looks at the ports for <see cref="AutoConnect"/> now and every 2 s (the timer on the UI thread, the listing off
/// it), asks the reader whether it still answers every 5 s (<c>ReaderService.CheckAsync</c>), and moves the Filters
/// page's wait for master mode on every second (<c>FiltersPageViewModel.WaitTickAsync</c>, which does nothing unless
/// it waits), until <see cref="Leave"/>: the Android head calls it when the app goes to the background, where looking
/// costs battery and nothing can be shown (a wait pauses meanwhile). <see cref="Return"/> looks at once and goes on,
/// so a converter plugged in or out meanwhile is seen. Once disposed it stays stopped. An error in a watch, a check or
/// a wait reaches the crash handler, as one in a command does.
/// </summary>
internal sealed class PortWatch : IDisposable
{
    private readonly MainViewModel main;
    private IDisposable? timer;
    private IDisposable? checks;
    private IDisposable? waits;
    private bool disposed;

    public PortWatch(MainViewModel main)
    {
        this.main = main;
        Return();
    }

    /// <summary>Stops looking, checking and moving a wait on until <see cref="Return"/>.</summary>
    public void Leave()
    {
        timer?.Dispose();
        checks?.Dispose();
        waits?.Dispose();
        (timer, checks, waits) = (null, null, null);
    }

    /// <summary>
    /// Looks now, then every 2 s, asks the reader every 5 s and moves a wait on every second; nothing more when it is
    /// looking already or disposed.
    /// </summary>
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
        checks = DispatcherTimer.Run(
            () =>
            {
                Check();
                return true;
            },
            TimeSpan.FromSeconds(5));
        waits = DispatcherTimer.Run(
            () =>
            {
                Wait();
                return true;
            },
            TimeSpan.FromSeconds(1));
    }

    public void Dispose()
    {
        disposed = true;
        Leave();
    }

    private async void Look() => await main.AutoConnect.WatchAsync();

    private async void Check() => await main.Reader.CheckAsync();

    private async void Wait() => await main.FiltersPage.WaitTickAsync();
}
