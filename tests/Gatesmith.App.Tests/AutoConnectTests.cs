namespace Gatesmith.App.Tests;

using Gatesmith.App.Readers;
using Gatesmith.Device;

/// <summary>
/// Connecting on its own: to the only Z-397 or Z-2 USB reader plugged in, once per plug-in, never back after Disconnect
/// or a failure until it is plugged in again, except to a port another program held, once it is free.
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

        service.Port.ShouldBe(FakeReaderPorts.Z397);
        service.Last.ShouldNotBeNull();
        ports.Opened.ShouldBe(["COM11"]);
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

        afterDisconnect.ShouldBeNull();
        service.Port.ShouldBe(FakeReaderPorts.Z397);
        ports.Opened.ShouldBe(["COM11", "COM11"]);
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

        service.Port.ShouldBeNull();
        ports.Opened.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_failed_connection_is_not_tried_again_until_the_converter_is_plugged_in_again()
    {
        var (service, auto) = Watching();
        ports.OpenFailure = new DeviceException(ErrorCode.PortDenied, "the user said no");

        await auto.WatchAsync();
        var problem = service.Problem;
        await auto.WatchAsync();

        problem.ShouldNotBeNull();
        service.Problem.ShouldBeSameAs(problem);
        ports.Opened.ShouldHaveSingleItem();
        service.BusyPort.ShouldBeNull();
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

        whileBusy.ShouldBe((null, 1, problem));
        ports.Opened.ShouldBe(["COM11", "COM11", "COM11", "COM11", "COM11"]);
        service.Port.ShouldBe(FakeReaderPorts.Z397);
        service.Sessions.Count.ShouldBe(2);
        service.BusyPort.ShouldBeNull();
        service.Problem.ShouldBeNull();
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

        busy.ShouldBe(FakeReaderPorts.Z397);
        service.BusyPort.ShouldBeNull();
        service.Problem.ShouldBeNull();
        ports.Opened.ShouldHaveSingleItem();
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

        ports.Opened.ShouldBe(["COM11", "COM11", "COM11"]);
        (service.Problem?.Key).ShouldBe("Error_PortError");
        service.BusyPort.ShouldBeNull();
        service.Sessions.Count.ShouldBe(2);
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

        service.Port.ShouldBe(FakeReaderPorts.Z397);
        ports.Opened.ShouldBe(["COM7", "COM7", "COM11"]);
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

        busy.ShouldBe(FakeReaderPorts.Z397);
        service.Port.ShouldBeNull();
        ports.Opened.ShouldHaveSingleItem();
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

        lost.ShouldNotBeNull();
        afterLoss.ShouldBeNull();
        service.Port.ShouldBe(FakeReaderPorts.Z397);
        ports.Opened.ShouldBe(["COM11", "COM11"]);
    }

    /// <summary>
    /// A converter gone from the listing whose link did not say so is lost at the next watch, not at the next
    /// operation, and the one plugged in again (on Android under a new name) is connected.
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
        var ended = new SessionStore(temp.Path).List().ShouldHaveSingleItem();
        ports.Ports.Add(FakeReaderPorts.Z397);
        await auto.WatchAsync();

        (problem?.Key).ShouldBe("Error_LostIdle");
        afterUnplug.ShouldBeNull();
        ended.ExitCode.ShouldBe(1);
        service.Port.ShouldBe(FakeReaderPorts.Z397);
        ports.Opened.ShouldBe(["COM11", "COM11"]);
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

        service.Port.ShouldBe(replugged);
        ports.Opened.ShouldBe(["COM11", "USB 001/005"]);
        new SessionStore(temp.Path).List().Select(s => s.ExitCode).Order().ShouldBe([null, 1]);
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

        portDuring.ShouldBe(FakeReaderPorts.Z397);
        problemDuring.ShouldBeNull();
        afterRead.ShouldBe(FakeReaderPorts.Z397);
        service.Port.ShouldBeNull();
        (service.Problem?.Key).ShouldBe("Error_LostIdle");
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

        (failed?.Key).ShouldBe("Error_ListPorts");
        kept.ShouldBeSameAs(failed);
        service.Problem.ShouldBeNull();
        service.Ports.ShouldBe([FakeReaderPorts.Z397]);
        service.Port.ShouldBeNull();
        ports.Opened.ShouldHaveSingleItem();
    }

    /// <summary>A Z-2 USB reader connects as a Z-397 does: only when it is the only one.</summary>
    [Fact]
    public async Task The_only_Z2_USB_reader_is_connected_and_one_beside_a_Z397_waits_for_a_pick()
    {
        ports.Ports.Add(FakeReaderPorts.Z2Usb);
        var (service, auto) = Watching();

        await auto.WatchAsync();
        var both = service.Port;
        ports.Ports.RemoveAt(0);
        await auto.WatchAsync();

        both.ShouldBeNull();
        service.Port.ShouldBe(FakeReaderPorts.Z2Usb);
        ports.Opened.ShouldBe(["COM14"]);
    }

    /// <summary>A reader plugged in while another is connected only joins the port menu.</summary>
    [Fact]
    public async Task A_Z2_USB_reader_plugged_in_beside_a_connected_reader_connects_nothing()
    {
        var (service, auto) = Watching();
        await auto.WatchAsync();

        ports.Ports.Add(FakeReaderPorts.Z2Usb);
        await auto.WatchAsync();

        service.Port.ShouldBe(FakeReaderPorts.Z397);
        ports.Opened.ShouldBe(["COM11"]);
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

        service.Port.ShouldBeNull();
        ports.Opened.ShouldBeEmpty();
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

        changes.ShouldBe(0);
        service.Ports.ShouldBe([FakeReaderPorts.Z397]);
        service.Problem.ShouldBeNull();
    }

    private (ReaderService Service, AutoConnect Auto) Watching()
    {
        var service = new ReaderService(new SessionStore(temp.Path), ports, "test");
        return (service, new AutoConnect(service, () => enabled));
    }
}
