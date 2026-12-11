namespace Gatesmith.App.Readers;

using System.ComponentModel;

/// <summary>
/// Connects on its own (which only reads) when exactly one Z-397 is plugged in and nothing is connected, while
/// <c>enabled</c> says so: once per plug-in. A port connected before, by the user or by this, waits until it is
/// unplugged and plugged in again, so Disconnect, a failed connection or a lost link do not bring it back. An unplug
/// counts once a watch lists the ports without it; a watch skips while the reader is busy or the listing fails. A
/// connect that found its port in use by another program (<see cref="ReaderService.BusyPort"/>) is the exception,
/// whatever <c>enabled</c> says, as someone asked for it: each watch looks whether the port is free, without a
/// session, and connects once it is. Used on the UI thread only.
/// </summary>
public sealed class AutoConnect
{
    private readonly ReaderService reader;
    private readonly Func<bool> enabled;

    /// <summary>The ports connected, or tried, since they were last plugged in.</summary>
    private readonly HashSet<string> done = [];
    private bool watching;

    public AutoConnect(ReaderService reader, Func<bool> enabled)
    {
        this.reader = reader;
        this.enabled = enabled;
        reader.PropertyChanged += Tried;
    }

    /// <summary>
    /// Lists the ports (<see cref="ReaderService.WatchPortsAsync"/>) and connects to the only Z-397 when it is new.
    /// Runs one at a time; a call while one runs does nothing.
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
            if (reader.Port is null && reader.BusyPort is { } busy)
            {
                if (await reader.IsFreeAsync(busy) && reader.Port is null && reader.BusyPort == busy)
                {
                    await reader.ConnectAsync(busy);
                }
            }
            else if (enabled() && reader.Port is null && reader.Ports.Where(p => p.IsZ397).ToList() is [var only]
                && !done.Contains(only.Name))
            {
                await reader.ConnectAsync(only);
            }
        }
        finally
        {
            watching = false;
        }
    }

    /// <summary>Marks every connection tried, the user's or this one's, as it starts.</summary>
    private void Tried(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReaderService.Connecting) && reader.Connecting is { } p)
        {
            done.Add(p.Name);
        }
    }
}
