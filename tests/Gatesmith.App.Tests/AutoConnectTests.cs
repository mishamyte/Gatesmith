namespace Gatesmith.App.Tests;

using Gatesmith.App.Readers;
using Gatesmith.Device;

/// <summary>
/// Connecting on its own: to the only Z-397 plugged in, once per plug-in, never back after Disconnect or a failure
/// until the converter is plugged in again, except to a port another program held, once it is free.
/// </summary>
public sealed class AutoConnectTests : IDisposable
{
    private readonly TempFolder temp = new();
    private readonly FakeReaderPorts ports = new(FakeReaderPorts.Z397);
    private bool enabled = true;

    public void Dispose() => temp.Dispose();

    [Fact]
    public async Task The_only_Z397_is_connected_and_read_once()
    {
        var (service, auto) = Watching();

        await auto.WatchAsync();
        await auto.WatchAsync();

        Assert.Equal(FakeReaderPorts.Z397, service.Port);
        Assert.NotNull(service.Last);
        Assert.Equal(["COM11"], ports.Opened);
    }

    [Fact]
    public async Task After_Disconnect_it_waits_until_the_converter_is_plugged_in_again()
    {
        var (service, auto) = Watching();
        await auto.WatchAsync();
        await service.DisconnectAsync();

        await auto.WatchAsync();
        var afterDisconnect = service.Port;
        ports.Ports.Clear();
        await auto.WatchAsync();
        ports.Ports.Add(FakeReaderPorts.Z397);
        await auto.WatchAsync();

        Assert.Null(afterDisconnect);
        Assert.Equal(FakeReaderPorts.Z397, service.Port);
        Assert.Equal(["COM11", "COM11"], ports.Opened);
    }

    [Fact]
    public async Task A_port_the_user_connected_is_not_connected_again_after_Disconnect()
    {
        var (service, auto) = Watching();
        enabled = false;
        await service.ConnectAsync(FakeReaderPorts.Z397);
        await service.DisconnectAsync();
        enabled = true;

        await auto.WatchAsync();

        Assert.Null(service.Port);
        Assert.Single(ports.Opened);
    }

    [Fact]
    public async Task A_failed_connection_is_not_tried_again_until_the_converter_is_plugged_in_again()
    {
        var (service, auto) = Watching();
        ports.OpenFailure = new DeviceException(ErrorCode.PortDenied, "the user said no");

        await auto.WatchAsync();
        var problem = service.Problem;
        await auto.WatchAsync();

        Assert.NotNull(problem);
        Assert.Same(problem, service.Problem);
        Assert.Single(ports.Opened);
        Assert.Null(service.BusyPort);
    }

    /// <summary>
    /// A port another program holds is looked at on each watch, opened and closed without a session, and connected
    /// once it is free: closing the other program is enough. Automatic connection off does not stop it.
    /// </summary>
    [Fact]
    public async Task A_port_in_use_connects_once_free_without_a_session_for_each_look()
    {
        enabled = false;
        var (service, auto) = Watching();
        ports.OpenFailure = new DeviceException(ErrorCode.PortBusy, "COM11 is in use");
        await service.ConnectAsync(FakeReaderPorts.Z397);
        var problem = service.Problem;

        await auto.WatchAsync();
        await auto.WatchAsync();
        var whileBusy = (service.Port, service.Sessions.Count, service.Problem);
        ports.OpenFailure = null;
        await auto.WatchAsync();

        Assert.Equal((null, 1, problem), whileBusy);
        Assert.Equal(["COM11", "COM11", "COM11", "COM11", "COM11"], ports.Opened);
        Assert.Equal(FakeReaderPorts.Z397, service.Port);
        Assert.Equal(2, service.Sessions.Count);
        Assert.Null(service.BusyPort);
        Assert.Null(service.Problem);
    }

    [Fact]
    public async Task A_port_in_use_that_is_unplugged_is_no_longer_waited_for()
    {
        var (service, auto) = Watching();
        ports.OpenFailure = new DeviceException(ErrorCode.PortBusy, "COM11 is in use");
        await auto.WatchAsync();
        var busy = service.BusyPort;

        ports.Ports.Clear();
        await auto.WatchAsync();

        Assert.Equal(FakeReaderPorts.Z397, busy);
        Assert.Null(service.BusyPort);
        Assert.Null(service.Problem);
        Assert.Single(ports.Opened);
    }

    /// <summary>A port freed that then fails another way says so once, and is not looked at again.</summary>
    [Fact]
    public async Task A_freed_port_that_fails_another_way_is_tried_once()
    {
        enabled = false;
        var (service, auto) = Watching();
        ports.Held.Add("COM11");
        await service.ConnectAsync(FakeReaderPorts.Z397);

        ports.Held.Clear();
        ports.OpenFailure = new DeviceException(ErrorCode.PortError, "COM11 is broken");
        await auto.WatchAsync();
        await auto.WatchAsync();

        Assert.Equal(["COM11", "COM11", "COM11"], ports.Opened);
        Assert.Equal("Error_PortError", service.Problem?.Key);
        Assert.Null(service.BusyPort);
        Assert.Equal(2, service.Sessions.Count);
    }

    /// <summary>A port another program keeps does not stop a Z-397 plugged in meanwhile from connecting.</summary>
    [Fact]
    public async Task A_port_still_in_use_does_not_keep_a_new_Z397_from_connecting()
    {
        ports.Ports.Clear();
        ports.Ports.Add(FakeReaderPorts.Other);
        var (service, auto) = Watching();
        ports.Held.Add("COM7");
        await service.ConnectAsync(FakeReaderPorts.Other);

        ports.Ports.Add(FakeReaderPorts.Z397);
        await auto.WatchAsync();

        Assert.Equal(FakeReaderPorts.Z397, service.Port);
        Assert.Equal(["COM7", "COM7", "COM11"], ports.Opened);
    }

    /// <summary>
    /// A port automatic connection found in use is waited for only while automatic connection is on: turned off, it
    /// leaves the port to the other program.
    /// </summary>
    [Fact]
    public async Task An_automatic_connect_to_a_port_in_use_is_not_retried_once_automatic_connection_is_off()
    {
        var (service, auto) = Watching();
        ports.Held.Add("COM11");
        await auto.WatchAsync();
        var busy = service.BusyPort;

        enabled = false;
        ports.Held.Clear();
        await auto.WatchAsync();

        Assert.Equal(FakeReaderPorts.Z397, busy);
        Assert.Null(service.Port);
        Assert.Single(ports.Opened);
    }

    [Fact]
    public async Task A_lost_link_is_not_connected_again_until_the_converter_is_plugged_in_again()
    {
        var (service, auto) = Watching();
        await auto.WatchAsync();
        ports.Reader!.Unplugged = true;
        await service.ReadAsync();
        var lost = service.Problem;
        ports.Reader.Unplugged = false;

        await auto.WatchAsync();
        var afterLoss = service.Port;
        ports.Ports.Clear();
        await auto.WatchAsync();
        ports.Ports.Add(FakeReaderPorts.Z397);
        await auto.WatchAsync();

        Assert.NotNull(lost);
        Assert.Null(afterLoss);
        Assert.Equal(FakeReaderPorts.Z397, service.Port);
        Assert.Equal(["COM11", "COM11"], ports.Opened);
    }

    /// <summary>
    /// A converter unplugged while nothing runs is lost at the next watch, not at the next operation, and the one
    /// plugged in again (on Android under a new name) is connected.
    /// </summary>
    [Fact]
    public async Task A_converter_unplugged_while_idle_closes_and_is_connected_again_when_plugged_in()
    {
        var (service, auto) = Watching();
        await auto.WatchAsync();

        ports.Ports.Clear();
        await auto.WatchAsync();
        var problem = service.Problem;
        var afterUnplug = service.Port;
        var ended = Assert.Single(new SessionStore(temp.Path).List());
        ports.Ports.Add(FakeReaderPorts.Z397);
        await auto.WatchAsync();

        Assert.Equal("Error_LinkLost", problem?.Key);
        Assert.Null(afterUnplug);
        Assert.Equal(1, ended.ExitCode);
        Assert.Equal(FakeReaderPorts.Z397, service.Port);
        Assert.Equal(["COM11", "COM11"], ports.Opened);
    }

    /// <summary>
    /// A converter unplugged and plugged in again between two watches comes back under a new name on Android: the old
    /// connection closes and the new one opens in the same watch.
    /// </summary>
    [Fact]
    public async Task A_converter_plugged_in_again_under_a_new_name_is_connected_in_one_watch()
    {
        var (service, auto) = Watching();
        await auto.WatchAsync();
        var replugged = FakeReaderPorts.Z397 with { Name = "USB 001/005" };

        ports.Ports[0] = replugged;
        await auto.WatchAsync();

        Assert.Equal(replugged, service.Port);
        Assert.Equal(["COM11", "USB 001/005"], ports.Opened);
        Assert.Equal<int?>([null, 1], new SessionStore(temp.Path).List().Select(s => s.ExitCode).Order());
    }

    /// <summary>
    /// A watch that misses the port while an operation runs leaves it alone (it fails on its own if the link is
    /// gone); the next watch closes the connection.
    /// </summary>
    [Fact]
    public async Task A_watch_that_misses_the_port_leaves_a_running_read_alone()
    {
        var (service, auto) = Watching();
        await auto.WatchAsync();
        var gate = new TaskCompletionSource();
        ports.Reader.Gate = gate.Task;
        var reading = service.ReadAsync();

        ports.Ports.Clear();
        await auto.WatchAsync();
        var (portDuring, problemDuring) = (service.Port, service.Problem);
        gate.SetResult();
        await reading;
        var afterRead = service.Port;
        await auto.WatchAsync();

        Assert.Equal(FakeReaderPorts.Z397, portDuring);
        Assert.Null(problemDuring);
        Assert.Equal(FakeReaderPorts.Z397, afterRead);
        Assert.Null(service.Port);
        Assert.Equal("Error_LinkLost", service.Problem?.Key);
    }

    /// <summary>A failed listing empties the list: it is not an unplug, which would undo Disconnect.</summary>
    [Fact]
    public async Task A_failed_listing_is_not_an_unplug()
    {
        var (service, auto) = Watching();
        await auto.WatchAsync();
        await service.DisconnectAsync();
        ports.ListFailure = new DeviceException(ErrorCode.PortError, "the registry is busy");
        service.ListPorts();
        var failed = service.Problem;

        await auto.WatchAsync();
        var kept = service.Problem;
        ports.ListFailure = null;
        await auto.WatchAsync();

        Assert.Equal("Error_ListPorts", failed?.Key);
        Assert.Same(failed, kept);
        Assert.Null(service.Problem);
        Assert.Equal([FakeReaderPorts.Z397], service.Ports);
        Assert.Null(service.Port);
        Assert.Single(ports.Opened);
    }

    [Fact]
    public async Task Two_Z397_converters_or_the_preference_off_connect_nothing()
    {
        var (service, auto) = Watching();
        ports.Ports.Add(FakeReaderPorts.Z397 with { Name = "COM12" });

        await auto.WatchAsync();
        ports.Ports.RemoveAt(1);
        enabled = false;
        await auto.WatchAsync();

        Assert.Null(service.Port);
        Assert.Empty(ports.Opened);
    }

    [Fact]
    public async Task A_watch_changes_the_ports_only_when_they_changed_and_keeps_them_when_listing_fails()
    {
        var (service, auto) = Watching();
        enabled = false;
        await auto.WatchAsync();
        var changes = 0;
        service.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(ReaderService.Ports) ? 1 : 0;

        await auto.WatchAsync();
        ports.ListFailure = new DeviceException(ErrorCode.PortBusy, "the registry is busy");
        await auto.WatchAsync();

        Assert.Equal(0, changes);
        Assert.Equal([FakeReaderPorts.Z397], service.Ports);
        Assert.Null(service.Problem);
    }

    private (ReaderService Service, AutoConnect Auto) Watching()
    {
        var service = new ReaderService(new SessionStore(temp.Path), ports, "test");
        return (service, new AutoConnect(service, () => enabled));
    }
}
