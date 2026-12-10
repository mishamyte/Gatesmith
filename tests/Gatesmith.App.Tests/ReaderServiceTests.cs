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

    /// <summary>How the simulated reader answers the write.</summary>
    public enum Refusal
    {
        /// <summary>It refuses and keeps what it held.</summary>
        Refused,

        /// <summary>It refuses but stores the change.</summary>
        RefusedButStored,

        /// <summary>It refuses, and then refuses the read-back.</summary>
        RefusedUnread,

        /// <summary>It accepts but stores other values: protocol 2 instead of 1, and interface 1.</summary>
        StoredOtherwise,
    }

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
    public async Task A_change_is_backed_up_first_sent_once_and_verified()
    {
        var service = await Connected();
        var before = service.Last!.Params!;

        var applied = await Apply(service, ParamField.Protocol, 1);

        Assert.NotNull(applied);
        Assert.Null(applied.StoppedAt);
        Assert.Equal(WriteOutcome.Verified, applied.Outcome);
        Assert.Equal(before, applied.Before);
        Assert.Single(ports.Reader.Commands, c => c == Command.WriteParams);
        Assert.Equal(1, service.Last!.Params!.Protocol);
        Assert.False(service.IsStale);
        var store = new SessionStore(temp.Path);
        var session = Assert.Single(store.List());
        Assert.Equal(1, session.Writes);
        Assert.Equal(WriteOutcome.Verified, session.Outcome);
        var file = Assert.Single(Directory.GetFiles(session.Folder, "*.json"));
        var backup = Backup.OfJson(await File.ReadAllTextAsync(file));
        Assert.Equal(before.Raw, backup.Params);
        Assert.Equal(service.Last.Device.Raw, backup.Version);
        var kinds = store.Load(session.Id).Steps.Select(s => s.Kind).ToList();
        Assert.True(kinds.IndexOf(StepKind.BackupSaved) < kinds.IndexOf(StepKind.Sent));
    }

    /// <summary>How the reader answers 1C, and what it stores, decide where the change stopped.</summary>
    [Theory]
    [InlineData(Refusal.Refused, WriteOutcome.Refused, ApplyStep.Send)]
    [InlineData(Refusal.RefusedButStored, WriteOutcome.RefusedButChanged, ApplyStep.Send)]
    [InlineData(Refusal.RefusedUnread, WriteOutcome.RefusedUnchecked, ApplyStep.Send)]
    [InlineData(Refusal.StoredOtherwise, WriteOutcome.NotVerified, ApplyStep.Confirm)]
    public async Task Each_answer_to_the_write_is_an_outcome_and_the_write_goes_once(
        Refusal how, WriteOutcome outcome, ApplyStep stoppedAt)
    {
        var service = await Connected();
        var reader = ports.Reader;
        switch (how)
        {
            case Refusal.Refused:
                (reader.WriteStatus, reader.StoresWrites) = (0x02, false);
                break;
            case Refusal.RefusedButStored:
                reader.WriteStatus = 0x02;
                break;
            case Refusal.RefusedUnread:
                (reader.WriteStatus, reader.StoresWrites) = (0x02, false);
                reader.AfterWrite = r => r.ReadStatus = 0x02;
                break;
            default:
                reader.StoresInstead = "01 0A 00 00 9C";
                break;
        }

        var applied = await Apply(service, ParamField.Protocol, 1);

        Assert.Equal(outcome, applied!.Outcome);
        Assert.Equal(stoppedAt, applied.StoppedAt);
        Assert.NotNull(applied.Write);
        Assert.Single(reader.Commands, c => c == Command.WriteParams);
        Assert.Equal(outcome, Assert.Single(new SessionStore(temp.Path).List()).Outcome);
        if (how == Refusal.StoredOtherwise)
        {
            // Interface goes out in the same byte as the protocol, so a different value there is a mismatch too.
            Assert.Equal([ParamField.Protocol, ParamField.Interface], applied.Write.Mismatches.Select(c => c.Field));
        }
    }

    [Fact]
    public async Task A_reader_changed_since_it_was_read_stops_before_sending()
    {
        var service = await Connected();
        ports.Reader.Store("01 02 00 00 A4");

        var applied = await Apply(service, ParamField.Protocol, 1);

        Assert.Equal(ApplyStep.Check, applied!.StoppedAt);
        Assert.Null(applied.Outcome);
        Assert.Equal("Error_ReaderChanged", applied.Problem!.Key);
        Assert.DoesNotContain(Command.WriteParams, ports.Reader.Commands);
        Assert.Equal(2, service.Last!.Params!.Protocol);
        var session = Assert.Single(new SessionStore(temp.Path).List());
        Assert.Equal(0, session.Writes);
    }

    [Fact]
    public async Task A_change_reviewed_against_an_older_read_is_refused_without_talking_to_the_reader()
    {
        var service = await Connected();
        var (device, before) = (service.Last!.Device, service.Last.Params!);
        ports.Reader.Store("01 02 00 00 A4");
        await service.ReadAsync();
        var sent = ports.Reader.Written.Count;

        var applied = await service.ApplyParamsAsync(device, before, [new ParamEdit(ParamField.Protocol, 1)]);

        Assert.Equal(ApplyStep.Check, applied!.StoppedAt);
        Assert.Equal("Error_ReaderChanged", applied.Problem!.Key);
        Assert.Equal(sent, ports.Reader.Written.Count);
    }

    [Fact]
    public async Task An_unconfirmed_write_is_reported_and_never_repeated()
    {
        var service = await Connected();
        ports.Reader.GarbleWrites = true;

        var applied = await Apply(service, ParamField.Protocol, 1);

        Assert.Equal(ApplyStep.Send, applied!.StoppedAt);
        Assert.Equal(WriteOutcome.Unconfirmed, applied.Outcome);
        Assert.Equal("Error_WriteUnconfirmed", applied.Problem!.Key);
        Assert.Single(ports.Reader.Commands, c => c == Command.WriteParams);
        Assert.Equal(1, service.Last!.Params!.Protocol);
    }

    [Fact]
    public async Task A_reader_unplugged_during_the_write_ends_the_session_and_the_write_stays_unconfirmed()
    {
        var service = await Connected();
        ports.Reader.AfterWrite = r => r.Unplugged = true;

        var applied = await Apply(service, ParamField.Protocol, 1);

        Assert.Equal(WriteOutcome.Unconfirmed, applied!.Outcome);
        Assert.Single(ports.Reader.Commands, c => c == Command.WriteParams);
        Assert.Equal("Error_LinkLost", service.Problem!.Key);
        Assert.Null(service.Port);
        Assert.True(ports.Reader.Closed);
        var session = Assert.Single(new SessionStore(temp.Path).List());
        Assert.Equal(1, session.ExitCode);
        Assert.Equal(WriteOutcome.Unconfirmed, session.Outcome);
    }

    [Fact]
    public async Task A_failed_read_after_a_change_marks_the_last_read_stale_until_a_read_works()
    {
        var service = await Connected();
        ports.Reader.AfterWrite = r => r.GarbleReads = true;

        var applied = await Apply(service, ParamField.Protocol, 1);

        Assert.Equal(WriteOutcome.NotVerified, applied!.Outcome);
        Assert.Null(applied.Write!.After);
        Assert.True(service.IsStale);
        Assert.Equal("Error_Garbled", service.Problem!.Key);
        Assert.Equal(0, service.Last!.Params!.Protocol);

        ports.Reader.GarbleReads = false;
        await service.ReadAsync();

        Assert.False(service.IsStale);
        Assert.Equal(1, service.Last!.Params!.Protocol);
    }

    [Fact]
    public async Task Without_a_session_record_nothing_is_sent()
    {
        var root = temp.File("not-a-folder");
        await File.WriteAllTextAsync(root, string.Empty);
        var service = new ReaderService(new SessionStore(root), ports, "test");
        await service.ConnectAsync(FakeReaderPorts.Z397);

        var applied = await Apply(service, ParamField.Protocol, 1);

        Assert.NotNull(service.Last);
        Assert.NotNull(service.RecordProblem);
        Assert.Equal(ApplyStep.Save, applied!.StoppedAt);
        Assert.Equal("Apply_NoRecord", applied.Problem!.Key);
        Assert.DoesNotContain(Command.WriteParams, ports.Reader.Commands);
    }

    [Fact]
    public async Task A_record_that_stops_after_connecting_stops_the_change_before_the_backup()
    {
        var service = await Connected();
        var session = Assert.Single(new SessionStore(temp.Path).List());
        var steps = Path.Combine(session.Folder, "steps.jsonl");
        File.SetAttributes(steps, FileAttributes.ReadOnly);
        try
        {
            await service.ReadAsync();
            Assert.NotNull(service.RecordProblem);

            var applied = await Apply(service, ParamField.Protocol, 1);

            Assert.Equal(ApplyStep.Save, applied!.StoppedAt);
            Assert.Equal("Apply_NoRecord", applied.Problem!.Key);
            Assert.DoesNotContain(Command.WriteParams, ports.Reader.Commands);
            Assert.Empty(Directory.GetFiles(session.Folder, "*.json"));
        }
        finally
        {
            File.SetAttributes(steps, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task A_change_asked_while_another_operation_runs_does_nothing()
    {
        var service = await Connected();
        var gate = new TaskCompletionSource();
        ports.Reader.Gate = gate.Task;
        var reading = service.ReadAsync();

        var applied = await Apply(service, ParamField.Protocol, 1);

        Assert.Null(applied);
        Assert.True(service.IsBusy);
        gate.SetResult();
        await reading;
        Assert.DoesNotContain(Command.WriteParams, ports.Reader.Commands);
    }

    [Fact]
    public async Task Exiting_records_the_end_once_and_says_when_an_operation_was_running()
    {
        var service = await Connected();
        var gate = new TaskCompletionSource();
        ports.Reader.Gate = gate.Task;
        var reading = service.ReadAsync();

        service.EndOnExit();
        service.EndOnExit();
        gate.SetResult();
        await reading;
        await service.DisconnectAsync();

        var store = new SessionStore(temp.Path);
        var session = Assert.Single(store.List());
        Assert.Equal(1, session.ExitCode);
        Assert.Single(store.Load(session.Id).Steps, s => s.Kind == StepKind.Closed);
        Assert.True(ports.Reader.Closed);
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

    private static Task<ParamApply?> Apply(ReaderService service, ParamField field, int value) =>
        service.ApplyParamsAsync(service.Last!.Device, service.Last.Params!, [new ParamEdit(field, value)]);

    private ReaderService Service() => new(new SessionStore(temp.Path), ports, "test");

    private async Task<ReaderService> Connected()
    {
        var service = Service();
        await service.ConnectAsync(FakeReaderPorts.Z397);
        Assert.Null(service.Problem);
        return service;
    }
}
