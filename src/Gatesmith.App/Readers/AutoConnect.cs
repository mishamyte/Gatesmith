namespace Gatesmith.App.Readers;

using System.ComponentModel;

/// <summary>
/// Connects on its own (which only reads) when exactly one Z-397 or Z-2 USB reader is plugged in
/// (<see cref="ReaderPort.IsIronLogic"/>) and nothing is connected, while <c>enabled</c> says so: once per plug-in. A
/// port connected before, by the user or by this, waits until it is unplugged and plugged in again, so Disconnect, a
/// failed connection or a lost link do not bring it back. An unplug counts once a watch lists the ports without it; a
/// watch skips while the reader is busy or the listing fails. The exception is a connect that found its port in use by
/// another program (<see cref="ReaderService.BusyPort"/>): each watch looks whether the port is free, without a
/// session, and connects once it is. That goes for the user's connect whatever <c>enabled</c> says, and for this one's
/// while <c>enabled</c> says so. Used on the UI thread only.
/// </summary>
public sealed class AutoConnect
{
    private readonly ReaderService reader;
    private readonly Func<bool> enabled;

    /// <summary>The ports connected, or tried, since they were last plugged in.</summary>
    private readonly HashSet<string> done = [];
    private bool watching;

    /// <summary>Whom a connect starting now is for: the user, unless this class starts it for a plug-in.</summary>
    private bool forUser = true;

    /// <summary>Whom the last connect was for: a port it found busy is connected again for them.</summary>
    private bool lastForUser = true;

    public AutoConnect(ReaderService reader, Func<bool> enabled)
    {
        this.reader = reader;
        this.enabled = enabled;
        reader.PropertyChanged += Tried;
    }

    /// <summary>
    /// Lists the ports (<see cref="ReaderService.WatchPortsAsync"/>), then connects to
    /// <see cref="ReaderService.BusyPort"/> once it is free, or else to the only Z-397 or Z-2 USB reader when it is
    /// new. Runs one at a time; a call while one runs does nothing.
    /// </summary>
    public async Task WatchAsync()
    {
        if (watching || reader.IsBusy)
        {
            return;
        }

        watching = true;
        try
        {
            if (!await reader.WatchPortsAsync())
            {
                return;
            }

            done.IntersectWith(reader.Ports.Select(p => p.Name));
            if (reader.Port is not null)
            {
                return;
            }

            // The other program let the port go: the connect goes through, for whom it was. A port still busy does
            // not keep a new Z-397 from connecting.
            if (reader.BusyPort is { } busy && (lastForUser || enabled()) && await reader.IsFreeAsync(busy))
            {
                if (reader.Port is null && reader.BusyPort == busy)
                {
                    await ConnectAsync(busy, lastForUser);
                }
            }
            else if (enabled() && reader.Port is null && reader.Ports.Where(p => p.IsIronLogic).ToList() is [var only]
                && !done.Contains(only.Name))
            {
                await ConnectAsync(only, user: false);
            }
        }
        finally
        {
            watching = false;
        }
    }

    private async Task ConnectAsync(ReaderPort port, bool user)
    {
        forUser = user;
        try
        {
            await reader.ConnectAsync(port);
        }
        finally
        {
            forUser = true;
        }
    }

    /// <summary>Marks every connection tried, the user's or this one's, as it starts, and whom it is for.</summary>
    private void Tried(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReaderService.Connecting) && reader.Connecting is { } p)
        {
            done.Add(p.Name);
            lastForUser = forUser;
        }
    }
}
