namespace Gatesmith.App.Tests;

using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The reader service against a simulated reader: a connection is one session, a change is backed up, sent once and
/// read back, and every way it can stop says where, without sending twice.
/// </summary>
public sealed class ReaderServiceTests : IDisposable
{
    private readonly TempFolder temp = new();
    private readonly FakeReaderPorts ports = new(FakeReaderPorts.Z397);

    public void Dispose() => temp.Dispose();

    [Fact]
    public async Task A_connection_is_one_session_that_records_the_read()
    {
        var service = Service();

        await service.ConnectAsync(FakeReaderPorts.Z397);
        await service.DisconnectAsync();

        var session = Assert.Single(new SessionStore(temp.Path).List());
        Assert.Equal(string.Empty, session.Problem);
        Assert.Equal(0, session.ExitCode);
        Assert.Equal("app", session.Command);
        Assert.Single(session.Readers);
        Assert.True(File.Exists(Path.Combine(session.Folder, "traffic.jsonl")));
        Assert.True(ports.Reader.Closed);
    }

    [Fact]
    public async Task A_change_is_backed_up_sent_once_and_verified()
    {
        var service = await Connected();
        var before = service.Last!.Params!;

        var applied = await service.ApplyParamsAsync(Edit(service, ParamField.Protocol, 1));

        Assert.NotNull(applied);
        Assert.Null(applied.StoppedAt);
        Assert.Equal(WriteOutcome.Verified, applied.Outcome);
        Assert.Same(before, applied.Before);
        Assert.Single(ports.Reader.Commands, c => c == Command.WriteParams);
        Assert.Equal(1, service.Last!.Params!.Protocol);
        var session = Assert.Single(new SessionStore(temp.Path).List());
        Assert.Equal(1, session.Writes);
        Assert.Equal(WriteOutcome.Verified, session.Outcome);
        Assert.Single(Directory.GetFiles(session.Folder, "*.json"));
    }

    [Fact]
    public async Task A_reader_changed_since_it_was_read_stops_before_sending()
    {
        var service = await Connected();
        var edited = Edit(service, ParamField.Protocol, 1);
        ports.Reader.Store("01 02 00 00 A4");

        var applied = await service.ApplyParamsAsync(edited);

        Assert.Equal(ApplyStep.Check, applied!.StoppedAt);
        Assert.Null(applied.Outcome);
        Assert.Equal("Error_ReaderChanged", applied.Problem!.Key);
        Assert.DoesNotContain(Command.WriteParams, ports.Reader.Commands);
        Assert.Equal(2, service.Last!.Params!.Protocol);
    }

    [Fact]
    public async Task An_unconfirmed_write_is_reported_and_never_repeated()
    {
        var service = await Connected();
        ports.Reader.GarbleWrites = true;

        var applied = await service.ApplyParamsAsync(Edit(service, ParamField.Protocol, 1));

        Assert.Equal(ApplyStep.Send, applied!.StoppedAt);
        Assert.Equal(WriteOutcome.Unconfirmed, applied.Outcome);
        Assert.Equal("Error_WriteUnconfirmed", applied.Problem!.Key);
        Assert.Single(ports.Reader.Commands, c => c == Command.WriteParams);
        Assert.Equal(1, service.Last!.Params!.Protocol);
    }

    [Fact]
    public async Task Without_a_session_record_nothing_is_sent()
    {
        var root = temp.File("not-a-folder");
        await File.WriteAllTextAsync(root, string.Empty);
        var service = new ReaderService(new SessionStore(root), ports, "test");
        await service.ConnectAsync(FakeReaderPorts.Z397);

        var applied = await service.ApplyParamsAsync(Edit(service, ParamField.Protocol, 1));

        Assert.NotNull(service.Last);
        Assert.Equal(ApplyStep.Save, applied!.StoppedAt);
        Assert.Equal("Apply_NoRecord", applied.Problem!.Key);
        Assert.DoesNotContain(Command.WriteParams, ports.Reader.Commands);
    }

    [Fact]
    public async Task A_device_failure_becomes_a_problem_and_the_next_operation_clears_it()
    {
        var service = Service();
        ports.OpenFailure = new DeviceException(ErrorCode.PortBusy, "COM11 is in use by another program");

        await service.ConnectAsync(FakeReaderPorts.Z397);

        Assert.Equal(new("Error_PortBusy", "COM11 is in use by another program"), service.Problem);
        Assert.Null(service.Port);
        Assert.Equal(1, Assert.Single(new SessionStore(temp.Path).List()).ExitCode);

        ports.OpenFailure = null;
        await service.ConnectAsync(FakeReaderPorts.Z397);

        Assert.Null(service.Problem);
        Assert.NotNull(service.Last);
    }

    private static ParamBlock Edit(ReaderService service, ParamField field, int value) =>
        ParamEdits.Apply(service.Last!.Device, service.Last.Params!, [new ParamEdit(field, value)]);

    private ReaderService Service() => new(new SessionStore(temp.Path), ports, "test");

    private async Task<ReaderService> Connected()
    {
        var service = Service();
        await service.ConnectAsync(FakeReaderPorts.Z397);
        Assert.Null(service.Problem);
        return service;
    }
}
