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
    /// <summary>A Matrix-II MF-I image's banner (ironlogic_re REPORT §14): it fits the default sim only.</summary>
    private const string MatrixRom = "MIIimfi(1-65535) /bild 10:00 01.02.19";

    /// <summary>Stop, asked for before the update starts: the fake flasher notices it at its pause.</summary>
    private static readonly CancellationToken Stopped = new(canceled: true);

    private static readonly IProgress<FlashProgress> NoReports = new Relay(_ => { });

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
        Assert.InRange(kinds.IndexOf(StepKind.BackupSaved), 0, kinds.IndexOf(StepKind.Sent) - 1);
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
        var store = new SessionStore(temp.Path);
        var session = Assert.Single(store.List());
        Assert.Equal(0, session.Writes);
        Assert.False(session.WriteInFlight);
        Assert.Contains(store.Load(session.Id).Steps, s => s.Kind == StepKind.Refused);
    }

    [Fact]
    public async Task A_failed_read_after_a_change_that_was_not_sent_is_not_stale()
    {
        var service = await Connected();
        ports.Reader.GarbleReads = true;

        var applied = await Apply(service, ParamField.Protocol, 1);

        Assert.Equal(ApplyStep.Check, applied!.StoppedAt);
        Assert.False(applied.WasSent);
        Assert.Equal("Error_Garbled", service.Problem!.Key);
        Assert.False(service.IsStale);
        Assert.DoesNotContain(Command.WriteParams, ports.Reader.Commands);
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

        Assert.Equal(ApplyStep.Save, applied!.StoppedAt);
        Assert.Equal("Error_ReaderChanged", applied.Problem!.Key);
        Assert.Equal(sent, ports.Reader.Written.Count);
    }

    /// <summary>The device layer would let it through: reader B holds the same settings as reader A.</summary>
    [Fact]
    public async Task A_change_reviewed_on_another_reader_is_refused_without_talking_to_it()
    {
        var service = await Connected();
        var (device, before) = (service.Last!.Device, service.Last.Params!);
        ports.Reader.Identity = "0E 00 00 01";
        await service.ReadAsync();
        var sent = ports.Reader.Written.Count;

        var applied = await service.ApplyParamsAsync(device, before, [new ParamEdit(ParamField.Protocol, 1)]);

        Assert.Equal(ApplyStep.Save, applied!.StoppedAt);
        Assert.Equal("Error_ReaderChanged", applied.Problem!.Key);
        Assert.Equal(sent, ports.Reader.Written.Count);
        Assert.Empty(Directory.GetFiles(Assert.Single(new SessionStore(temp.Path).List()).Folder, "*.json"));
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

    [Theory]
    [InlineData(SimReader.Cpz2, MatrixRom, 132)]
    [InlineData(SimReader.Cpz2, "cpz2(1-65535)", 132)]
    [InlineData(SimReader.Nfc, "cpz2nfc_2(1-65535)", 262)]
    public async Task Firmware_not_for_the_reader_is_refused_and_recorded_and_nothing_reaches_the_flasher(
        string identity, string banner, int payload)
    {
        ports.Reader = identity == SimReader.Nfc ? SimReader.NfcWithFilters() : new SimReader(identity);
        var flasher = new FakeFlasher();
        var service = await Connected(flasher);

        var run = await Flash(service, Image(banner, payload));

        Assert.Null(run!.End);
        Assert.Equal("Firmware_NotForReader", run.Problem!.Key);
        Assert.Empty(flasher.Sent);
        Assert.False(service.IsStale);
        Assert.Equal(1, Refusals());
    }

    [Fact]
    public async Task Firmware_for_a_reader_not_read_last_or_without_a_flasher_or_a_reader_is_refused()
    {
        var flasher = new FakeFlasher();
        var service = await Connected(flasher);
        var nfc = DeviceInfo.TryDecode(Hex.Parse(SimReader.Nfc))!;
        var image = Image(MatrixRom, 132);
        var plain = await Connected();

        var other = await service.FlashAsync(nfc, image, NoReports, CancellationToken.None);
        var none = await Flash(plain, image);
        await service.DisconnectAsync();
        var gone = await service.FlashAsync(nfc, image, NoReports, CancellationToken.None);

        Assert.Equal("Firmware_ReaderChanged", other!.Problem!.Key);
        Assert.False(plain.CanFlash);
        Assert.Equal("Firmware_NotAvailable", none!.Problem!.Key);
        Assert.Equal("Firmware_Connect", gone!.Problem!.Key);
        Assert.Empty(flasher.Sent);
    }

    [Fact]
    public async Task A_file_that_may_be_for_another_reader_goes_out_on_the_users_start_and_its_record_says_so()
    {
        var flasher = new FakeFlasher();
        var service = await Connected(flasher);
        var image = Image("cpz2m(1-65535)", 132);

        await Flash(service, Image(MatrixRom, 132));
        var run = await Flash(service, image);

        Assert.Equal(RomFit.Unsure, Rom.Fit(run!.Device, image));
        Assert.Equal(FlashEnd.Done, run!.End);
        Assert.Same(image, flasher.Sent[1]);
        Assert.Equal(run.Device, run.After);
        var store = new SessionStore(temp.Path);
        var sent = store.Load(Assert.Single(store.List()).Id).Steps.Where(s => s.Kind == StepKind.Sent).ToList();
        Assert.DoesNotContain("share", sent[0].Technical);
        Assert.EndsWith("; images for CP-Z-2 MF, CP-Z-2 MF-I, Matrix-II MF-I share its banner", sent[1].Technical);
    }

    [Fact]
    public async Task An_update_is_recorded_after_a_backup_with_how_it_ended_and_one_that_sent_nothing_as_refused()
    {
        var flasher = new FakeFlasher();
        var service = await Connected(flasher);

        await Flash(service, Image(MatrixRom, 9 * 132));
        (flasher.Fails, flasher.FailAt) = (true, 3);
        await Flash(service, Image(MatrixRom, 9 * 132));
        (flasher.Fails, flasher.FailAt) = (false, 0);
        flasher.Throws = new DeviceException(ErrorCode.ReaderChanged, "another reader answered");
        await Flash(service, Image(MatrixRom, 9 * 132));

        var store = new SessionStore(temp.Path);
        var steps = store.Load(Assert.Single(store.List()).Id).Steps;
        var writes = steps.Where(s => s.Write == WriteKind.Firmware).Select(s => (s.Kind, s.Outcome)).ToList();
        var kinds = steps.Select(s => s.Kind).ToList();
        Assert.Equal(
            [
                (StepKind.Sent, null), (StepKind.Result, WriteOutcome.Applied),
                (StepKind.Sent, null), (StepKind.Result, WriteOutcome.Unconfirmed),
            ],
            writes);
        Assert.Equal(3, kinds.Count(k => k == StepKind.BackupSaved));
        Assert.InRange(kinds.IndexOf(StepKind.BackupSaved), 0, kinds.IndexOf(StepKind.Sent) - 1);
        Assert.Equal("no reply to record 3", steps.Last(s => s.Kind == StepKind.Result).Text);
        Assert.Equal(
            "firmware not installed: another reader answered", steps.Last(s => s.Kind == StepKind.Refused).Text);
    }

    [Fact]
    public async Task A_finished_update_whose_read_fails_stays_stale_and_refuses_the_next_update()
    {
        var flasher = new FakeFlasher();
        var service = await Connected(flasher);
        ports.Reader.GarbleReads = true;

        var run = await Flash(service, Image(MatrixRom, 132));
        var why = service.Problem?.Key;
        ports.Reader.GarbleReads = false;
        var next = await Flash(service, Image(MatrixRom, 132));

        Assert.Equal(FlashEnd.Done, run!.End);
        Assert.Null(run.After);
        Assert.Null(run.Problem);
        Assert.Equal("Error_Garbled", why);
        Assert.Equal("Reader_NoteStale", next!.Problem!.Key);
        Assert.Equal(ReaderState.Stale, service.State);
        Assert.Single(flasher.Sent);
    }

    [Fact]
    public async Task Firmware_is_refused_once_the_record_has_stopped()
    {
        var flasher = new FakeFlasher();
        var service = await Connected(flasher);
        using var steps = new ReadOnlyFile(temp.StepsFile());
        await service.ReadAsync();

        var run = await Flash(service, Image(MatrixRom, 132));

        Assert.Equal("Apply_NoRecord", run!.Problem!.Key);
        Assert.Empty(flasher.Sent);
        Assert.False(service.IsStale);
    }

    [Theory]
    [InlineData("failed", FlashEnd.Failed, "Firmware_FailedWhy")]
    [InlineData("throws", FlashEnd.Failed, "Firmware_FailedWhy")]
    [InlineData("stopped", FlashEnd.Stopped, null)]
    [InlineData("stop throws", FlashEnd.Stopped, null)]
    public async Task An_unfinished_update_leaves_the_read_stale_refuses_changes_and_may_start_again(
        string how, FlashEnd end, string? problem)
    {
        var flasher = how switch
        {
            "failed" => new FakeFlasher { Fails = true },
            "throws" => new FakeFlasher { Throws = new DeviceException(ErrorCode.NoReply, "no reply to record 5") },
            _ => new FakeFlasher { PauseAt = 5, StopThrows = how == "stop throws" },
        };
        var service = await Connected(flasher);
        var stale = new List<bool>();

        var run = await Flash(
            service, Image(MatrixRom, 9 * 132), progress: new Relay(_ => stale.Add(service.IsStale)), stop: Stopped);
        var state = service.State;
        var change = await Apply(service, ParamField.Protocol, 1);
        ports.Reader.GarbleReads = true;
        await service.ReadAsync();
        var stillWaits = service.State;
        ports.Reader.GarbleReads = false;
        (flasher.Fails, flasher.Throws, flasher.PauseAt) = (false, null, null);
        var again = await Flash(service, Image(MatrixRom, 9 * 132));

        Assert.Equal(6, stale.Count);
        Assert.All(stale, Assert.True);
        Assert.Equal(end, run!.End);
        Assert.Equal(ReaderState.UpdateMode, state);
        Assert.Equal(problem, run.Problem?.Key);
        Assert.Equal("Reader_NoteStale", change!.Problem!.Key);
        Assert.DoesNotContain(Command.WriteParams, ports.Reader.Commands);
        Assert.Equal(ReaderState.UpdateMode, stillWaits);
        Assert.Equal(FlashEnd.Done, again!.End);
        Assert.Equal(2, flasher.Sent.Count);
        Assert.Equal([false, true], flasher.Resuming);
        Assert.Equal(ReaderState.Current, service.State);
    }

    [Fact]
    public async Task Stopping_an_update_waits_for_its_end_within_a_limit()
    {
        var flasher = new FakeFlasher { PauseAtRestart = true };
        var service = await Connected(flasher);
        var running = Flash(service, Image(MatrixRom, 9 * 132));
        var flashing = service.IsFlashing;
        var refused = await Flash(service, Image(MatrixRom, 9 * 132));

        // Past sending, Stop has no effect: the update goes on until resumed, the refused one aside.
        var cutShort = await service.StopFlashAsync(TimeSpan.FromMilliseconds(50));
        var stopping = service.StopFlashAsync(TimeSpan.FromSeconds(30));
        flasher.Resume();

        Assert.True(flashing);
        Assert.Null(refused);
        Assert.False(cutShort);
        Assert.True(await stopping);
        Assert.Equal(FlashEnd.Done, (await running)!.End);
        Assert.False(service.IsFlashing);
        Assert.True(await service.StopFlashAsync(TimeSpan.Zero));
    }

    [Fact]
    public async Task Stopping_an_update_that_ends_in_a_bug_passes_the_bug_on()
    {
        var flasher = new FakeFlasher
        {
            PauseAtRestart = true, ThrowsAfterRestart = new InvalidOperationException("a bug"),
        };
        var service = await Connected(flasher);
        var running = Flash(service, Image(MatrixRom, 9 * 132));
        var stopping = service.StopFlashAsync(TimeSpan.FromSeconds(30));
        flasher.Resume();

        await Assert.ThrowsAsync<InvalidOperationException>(() => stopping);
        await Assert.ThrowsAsync<InvalidOperationException>(() => running);
    }

    [Fact]
    public async Task Firmware_is_refused_when_the_backup_before_it_cannot_be_recorded()
    {
        var flasher = new FakeFlasher();
        var service = await Connected(flasher);
        await service.ReadAsync();
        using var steps = new ReadOnlyFile(temp.StepsFile());

        var run = await Flash(service, Image(MatrixRom, 132));

        Assert.Equal("Apply_NoRecord", run!.Problem!.Key);
        Assert.Empty(flasher.Sent);
        Assert.Equal(ReaderState.Current, service.State);
    }

    [Fact]
    public async Task Firmware_is_refused_for_a_read_without_settings_to_back_up()
    {
        var flasher = new FakeFlasher();
        var service = await Connected(flasher);
        ports.Reader.ReadStatus = 0x02;
        await service.ReadAsync();

        var run = await Flash(service, Image(MatrixRom, 132));

        Assert.Equal("Apply_NoBackup", run!.Problem!.Key);
        Assert.Equal("Apply_NoBackup", service.WhyNotFlash(service.Last!.Device, Image(MatrixRom, 132))!.Key);
        Assert.Empty(flasher.Sent);
    }

    [Fact]
    public async Task An_update_that_finds_another_reader_says_so_and_leaves_the_read_stale()
    {
        var service = await Connected(new FakeFlasher
        {
            Throws = new DeviceException(ErrorCode.ReaderChanged, "the reader's model or firmware changed"),
            FailAt = 0,
        });
        await service.ReadAsync();

        var run = await Flash(service, Image(MatrixRom, 132));

        Assert.Equal("Error_ReaderChanged", run!.Problem!.Key);
        Assert.Equal(ReaderState.Stale, service.State);
        Assert.Equal(1, Refusals());
    }

    [Fact]
    public async Task An_update_that_fails_before_reporting_anything_sent_nothing()
    {
        var service = await Connected(
            new FakeFlasher { Throws = new DeviceException(ErrorCode.NoReply, "no reply to E0"), FailAt = 0 });

        var run = await Flash(service, Image(MatrixRom, 132));

        Assert.Equal(FlashEnd.Failed, run!.End);
        Assert.Equal(ReaderState.Current, service.State);
    }

    [Fact]
    public async Task A_retry_on_a_reader_in_update_mode_that_fails_before_reporting_leaves_it_there()
    {
        var flasher = new FakeFlasher { PauseAt = 5 };
        var service = await Connected(flasher);
        var image = Image(MatrixRom, 9 * 132);
        await Flash(service, image, stop: Stopped);
        (flasher.PauseAt, flasher.Throws, flasher.FailAt) = (null, new DeviceException(ErrorCode.NoReply, "no"), 0);

        var retry = await Flash(service, image);
        var waits = (service.State, service.IsStale);
        flasher.Throws = null;
        var again = await Flash(service, image);

        Assert.Equal(FlashEnd.Failed, retry!.End);
        Assert.Equal((ReaderState.UpdateMode, true), waits);
        Assert.Equal(FlashEnd.Done, again!.End);
        Assert.Equal(3, flasher.Sent.Count);
    }

    [Fact]
    public async Task A_link_lost_during_an_update_closes_the_connection()
    {
        var service = await Connected(
            new FakeFlasher { Throws = new DeviceException(ErrorCode.LinkLost, "COM11 is gone"), FailAt = 3 });

        var run = await Flash(service, Image(MatrixRom, 9 * 132));

        Assert.Equal(FlashEnd.Failed, run!.End);
        Assert.Equal("Error_LinkLost", run.Problem!.Key);
        Assert.Null(service.Port);
        Assert.Null(service.Last);
        Assert.Equal(ReaderState.UpdateModeStuck, service.State);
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
        using var steps = new ReadOnlyFile(temp.StepsFile());
        await service.ReadAsync();
        Assert.NotNull(service.RecordProblem);

        var applied = await Apply(service, ParamField.Protocol, 1);

        Assert.Equal(ApplyStep.Save, applied!.StoppedAt);
        Assert.Equal("Apply_NoRecord", applied.Problem!.Key);
        Assert.DoesNotContain(Command.WriteParams, ports.Reader.Commands);
        Assert.Empty(Directory.GetFiles(session.Folder, "*.json"));
    }

    [Fact]
    public async Task A_record_that_stops_during_the_write_marks_it_unrecorded_and_stops_the_next()
    {
        var service = await Connected();
        var steps = Path.Combine(Assert.Single(new SessionStore(temp.Path).List()).Folder, SessionFiles.Steps);
        ports.Reader.AfterWrite = _ => File.SetAttributes(steps, FileAttributes.ReadOnly);
        try
        {
            var applied = await Apply(service, ParamField.Protocol, 1);

            Assert.Equal(WriteOutcome.Verified, applied!.Outcome);
            Assert.True(applied.Unrecorded);
            var next = await Apply(service, ParamField.Protocol, 2);
            Assert.Equal(ApplyStep.Save, next!.StoppedAt);
            Assert.Equal("Apply_NoRecord", next.Problem!.Key);
            Assert.Single(ports.Reader.Commands, c => c == Command.WriteParams);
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
    public async Task Exiting_records_the_end_once()
    {
        var service = await Connected();

        service.EndOnExit();
        service.EndOnExit();
        await service.DisconnectAsync();

        var store = new SessionStore(temp.Path);
        var session = Assert.Single(store.List());
        Assert.Equal(0, session.ExitCode);
        Assert.Single(store.Load(session.Id).Steps, s => s.Kind == StepKind.Closed);
        Assert.True(ports.Reader.Closed);
    }

    /// <summary>The frame may have gone out: the record must not say the session ended with nothing written.</summary>
    [Fact]
    public async Task Exiting_during_a_change_leaves_the_record_unfinished_with_the_write_in_flight()
    {
        var service = await Connected();
        var gate = new TaskCompletionSource();
        ports.Reader.Gate = gate.Task;
        var applying = Apply(service, ParamField.Protocol, 1);

        service.EndOnExit();

        var session = Assert.Single(new SessionStore(temp.Path).List());
        Assert.Null(session.ExitCode);
        Assert.True(session.WriteInFlight);
        gate.SetResult();
        await applying;
        await service.DisconnectAsync();
        Assert.Null(Assert.Single(new SessionStore(temp.Path).List()).ExitCode);
    }

    [Fact]
    public async Task A_port_list_that_fails_is_a_problem_until_a_listing_works()
    {
        var service = Service();
        ports.ListFailure = new DeviceException(ErrorCode.PortError, "registry unreadable");

        service.ListPorts();

        Assert.Empty(service.Ports);
        Assert.Equal("Error_ListPorts", service.Problem!.Key);

        ports.ListFailure = null;
        service.ListPorts();

        Assert.Null(service.Problem);
        Assert.Single(service.Ports);
    }

    [Theory]
    [InlineData(ErrorCode.PortBusy, "Error_PortBusy")]
    [InlineData(ErrorCode.PortDenied, "Error_PortDenied")]
    [InlineData(ErrorCode.PortError, "Error_PortError")]
    public void A_port_failure_names_its_own_advice(ErrorCode code, string key) =>
        Assert.Equal(key, ReaderService.Describe(new DeviceException(code, "COM11")).Key);

    [Fact]
    public async Task A_device_failure_becomes_a_problem_and_the_next_operation_clears_it()
    {
        var service = Service();
        ports.OpenFailure = new DeviceException(ErrorCode.PortBusy, "COM11 is in use by another program");

        await service.ConnectAsync(FakeReaderPorts.Z397);

        Assert.Equal(new("Error_PortBusy", "COM11 is in use by another program"), service.Problem);
        Assert.Equal(FakeReaderPorts.Z397, service.BusyPort);
        Assert.False(await service.IsFreeAsync(FakeReaderPorts.Z397));
        Assert.Null(service.Port);
        Assert.Equal(1, Assert.Single(new SessionStore(temp.Path).List()).ExitCode);

        ports.OpenFailure = null;
        var free = await service.IsFreeAsync(FakeReaderPorts.Z397);
        var closedAfterLook = ports.Reader.Closed;
        var sessionsAfterLook = new SessionStore(temp.Path).List().Length;
        await service.ConnectAsync(FakeReaderPorts.Z397);

        Assert.True(free);
        Assert.True(closedAfterLook);
        Assert.Equal(1, sessionsAfterLook);
        Assert.Null(service.Problem);
        Assert.Null(service.BusyPort);
        Assert.NotNull(service.Last);
    }

    [Fact]
    public async Task Filter_switches_are_backed_up_first_sent_once_and_verified()
    {
        ports.Reader = SimReader.NfcWithFilters();
        var service = await Connected();
        var r = service.Last!;
        var edited = r.Filters!.Decode(FilterLayout.Standard).With(FilterField.MPlus, true);

        var applied = await service.ApplyFiltersAsync(r.Device, r.Params!, r.Filters, edited);

        Assert.NotNull(applied);
        Assert.Equal(WriteOutcome.Verified, applied.Outcome);
        Assert.Null(applied.StoppedAt);
        Assert.Single(ports.Reader.Commands, c => c == Command.WriteFilters);
        Assert.True(service.Last!.Filters!.Decode(FilterLayout.Standard).MPlus);
        var session = Assert.Single(new SessionStore(temp.Path).List());
        Assert.Equal(WriteKind.Filters, session.LastWrite);
        Assert.Single(Directory.GetFiles(session.Folder, "*.json"));
    }

    [Fact]
    public async Task A_change_reviewed_before_a_failed_read_gets_nothing()
    {
        ports.Reader = SimReader.NfcWithFilters();
        var service = await Connected();
        var r = service.Last!;
        var edited = r.Filters!.Decode(FilterLayout.Standard).With(FilterField.MPlus, true);
        ports.Reader.AfterWrite = s => s.GarbleReads = true;
        await Apply(service, ParamField.Protocol, 1);
        Assert.True(service.IsStale);
        ports.Reader.GarbleReads = false;

        // The read before the change still holds what the review was made against; the reader may not.
        var applied = await service.ApplyFiltersAsync(r.Device, r.Params!, r.Filters, edited);

        Assert.Equal(ApplyStep.Save, applied!.StoppedAt);
        Assert.Equal("Reader_NoteStale", applied.Problem!.Key);
        Assert.DoesNotContain(Command.WriteFilters, ports.Reader.Commands);
    }

    [Fact]
    public async Task Filters_that_changed_since_the_review_get_nothing()
    {
        ports.Reader = SimReader.NfcWithFilters();
        var service = await Connected();
        var r = service.Last!;
        var edited = r.Filters!.Decode(FilterLayout.Standard).With(FilterField.MPlus, true);
        var other = new FilterBlock(Hex.Parse(SimReader.AutoSetFilters));

        var stale = await service.ApplyFiltersAsync(r.Device, r.Params!, other, edited);
        ports.Reader.Filters = SimReader.AutoSetFilters;
        var changed = await service.ApplyFiltersAsync(r.Device, r.Params!, r.Filters, edited);

        Assert.Equal((ApplyStep.Save, "Error_ReaderChanged"), (stale!.StoppedAt, stale.Problem!.Key));
        Assert.Equal((ApplyStep.Check, "Error_ReaderChanged"), (changed!.StoppedAt, changed.Problem!.Key));
        Assert.DoesNotContain(Command.WriteFilters, ports.Reader.Commands);
    }

    [Fact]
    public async Task Automatic_filter_setup_is_backed_up_first_sent_once_and_shows_its_effect()
    {
        ports.Reader = SimReader.Cpz2AutoSetting(SimReader.AutoSetFilters);
        var service = await Connected();
        var r = service.Last!;
        Assert.Equal(Hex.Parse(SimReader.DefaultFilters), r.Filters!.Raw);

        var applied = await service.AutoSetFiltersAsync(r.Device, r.Params!);

        Assert.NotNull(applied);
        Assert.Equal(WriteOutcome.Applied, applied.Outcome);
        Assert.Null(applied.StoppedAt);
        Assert.Equal(Hex.Parse(SimReader.DefaultFilters), applied.Write!.Before!.Raw);
        Assert.Equal(Hex.Parse(SimReader.AutoSetFilters), applied.Write.After!.Raw);
        Assert.Single(ports.Reader.Written, f => f == Hex.Format(FilterWrite.AutoSet()));
        var session = Assert.Single(new SessionStore(temp.Path).List());
        Assert.Equal(WriteKind.FilterAutoSet, session.LastWrite);
        Assert.Single(Directory.GetFiles(session.Folder, "*.json"));
        Assert.Equal(Hex.Parse(SimReader.AutoSetFilters), service.Last!.Filters!.Raw);
    }

    [Fact]
    public async Task Automatic_filter_setup_the_reader_refuses_changes_nothing()
    {
        ports.Reader = SimReader.Cpz2AutoSetting(SimReader.AutoSetFilters);
        ports.Reader.FilterWriteStatus = 0x02;
        var service = await Connected();

        var applied = await service.AutoSetFiltersAsync(service.Last!.Device, service.Last.Params!);

        Assert.Equal((WriteOutcome.Refused, ApplyStep.Send), (applied!.Outcome, applied.StoppedAt));
        Assert.Equal(SimReader.DefaultFilters, ports.Reader.Filters);
    }

    [Fact]
    public async Task A_filter_write_this_reader_has_not_is_the_callers_mistake()
    {
        var service = await Connected();
        var r = service.Last!;
        var block = new FilterBlock(Hex.Parse(SimReader.DefaultFilters));

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.ApplyFiltersAsync(r.Device, r.Params!, block, FilterSet.Default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.AutoSetFiltersAsync(r.Device, r.Params!));
        Assert.DoesNotContain(Command.WriteFilters, ports.Reader.Commands);
    }

    [Fact]
    public async Task A_parameters_card_goes_to_the_Z2_once_and_is_recorded_with_its_switches()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        var card = FilterSet.Default.With(FilterField.Mf3, false);

        var made = await service.MakeCardAsync(service.Last!.Device, card);

        Assert.Equal(WriteOutcome.Applied, made!.Outcome);
        Assert.True(made.Write!.Armed);
        Assert.Equal(Hex.Format(FilterWrite.CardCodes(card)), ports.Reader.Codes);
        var store = new SessionStore(temp.Path);
        var session = Assert.Single(store.List());
        Assert.Equal(WriteKind.ParametersCard, session.LastWrite);
        Assert.Empty(Directory.GetFiles(session.Folder, "*.json"));
        var sent = store.Load(session.Id).Steps.Single(x => x.Kind == StepKind.Sent);
        Assert.Equal(["MF3"], sent.Changes.Select(c => c.Field));
    }

    [Fact]
    public async Task A_parameters_card_for_another_reader_than_the_one_read_sends_nothing()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        var other = DeviceInfo.TryDecode(Hex.Parse("05 06 00 0B"))!;

        var made = await service.MakeCardAsync(other, FilterSet.Default);

        Assert.False(made!.WasSent);
        Assert.Equal("Error_ReaderChanged", made.Problem!.Key);
        Assert.DoesNotContain(Command.Z2FilterCode, ports.Reader.Commands);
        Assert.Equal(1, Refusals());
    }

    [Fact]
    public async Task A_parameters_card_whose_answer_is_lost_is_recorded_unconfirmed_and_the_lost_link_closes()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        ports.Reader.AfterWrite = sim => sim.Unplugged = true;

        var made = await service.MakeCardAsync(service.Last!.Device, FilterSet.Default);

        Assert.Equal(WriteOutcome.Unconfirmed, made!.Outcome);
        Assert.Equal("01", ports.Reader.Codes);
        Assert.Equal("Error_LinkLost", service.Problem!.Key);
        Assert.Null(service.Port);
        var session = Assert.Single(new SessionStore(temp.Path).List());
        Assert.Equal((WriteKind.ParametersCard, WriteOutcome.Unconfirmed), (session.LastWrite, session.Outcome));
    }

    [Fact]
    public async Task A_parameters_card_cut_off_between_codes_is_unconfirmed_not_nothing_sent()
    {
        ports.Reader = new SimReader(SimReader.Z2) { UnplugAfterCodes = 1 };
        var service = await Connected();

        var made = await service.MakeCardAsync(service.Last!.Device, FilterSet.Default);

        Assert.True(made!.WasSent);
        Assert.Equal(WriteOutcome.Unconfirmed, made.Outcome);
        Assert.Equal("01", ports.Reader.Codes);
        Assert.Equal(0, Refusals());
        var session = Assert.Single(new SessionStore(temp.Path).List());
        Assert.Equal((WriteKind.ParametersCard, WriteOutcome.Unconfirmed), (session.LastWrite, session.Outcome));
    }

    [Fact]
    public async Task A_parameters_card_for_a_Z2_swapped_since_the_read_is_refused_by_the_Z2_check()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        var device = service.Last!.Device;
        ports.Reader.Identity = "05 06 00 0B";

        var made = await service.MakeCardAsync(device, FilterSet.Default);

        Assert.False(made!.WasSent);
        Assert.Equal("Error_ReaderChanged", made.Problem!.Key);
        Assert.Equal(string.Empty, ports.Reader.Codes);
        Assert.Equal(1, Refusals());
        Assert.NotEqual(device, service.Last!.Device);
    }

    [Fact]
    public async Task A_parameters_card_whose_following_read_fails_leaves_the_read_stale_and_refuses_the_next()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        var device = service.Last!.Device;
        var codes = FilterWrite.CardCodes(FilterSet.Default).Length;
        var sent = 0;
        ports.Reader.AfterWrite = sim => sim.Silent |= ++sent == codes;

        var made = await service.MakeCardAsync(device, FilterSet.Default);

        Assert.Equal(WriteOutcome.Applied, made!.Outcome);
        Assert.True(service.IsStale);
        var next = await service.MakeCardAsync(device, FilterSet.Default);
        Assert.Equal("Reader_NoteStale", next!.Problem!.Key);
        Assert.Equal(codes, ports.Reader.Commands.Count(c => c == Command.Z2FilterCode));

        ports.Reader.Silent = false;
        await service.ReadAsync();
        Assert.False(service.IsStale);
    }

    [Fact]
    public async Task A_parameters_card_is_refused_once_the_record_has_stopped()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        using var steps = new ReadOnlyFile(temp.StepsFile());
        await service.ReadAsync();

        var made = await service.MakeCardAsync(service.Last!.Device, FilterSet.Default);

        Assert.False(made!.WasSent);
        Assert.Equal("Apply_NoRecord", made.Problem!.Key);
        Assert.Equal(string.Empty, ports.Reader.Codes);
    }

    [Fact]
    public async Task A_record_that_stops_during_a_parameters_card_marks_it_unrecorded_and_stops_the_next()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        var steps = Path.Combine(Assert.Single(new SessionStore(temp.Path).List()).Folder, SessionFiles.Steps);
        ports.Reader.AfterWrite = _ => File.SetAttributes(steps, FileAttributes.ReadOnly);
        try
        {
            var made = await service.MakeCardAsync(service.Last!.Device, FilterSet.Default);

            Assert.Equal(WriteOutcome.Applied, made!.Outcome);
            Assert.True(made.Unrecorded);
            var codes = ports.Reader.Codes;
            var next = await service.MakeCardAsync(service.Last!.Device, FilterSet.Default);
            Assert.Equal("Apply_NoRecord", next!.Problem!.Key);
            Assert.Equal(codes, ports.Reader.Codes);
        }
        finally
        {
            File.SetAttributes(steps, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task A_parameters_card_with_a_switch_no_card_carries_is_the_callers_mistake()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.MakeCardAsync(service.Last!.Device, FilterSet.Default.With(FilterField.Counter, true)));
        Assert.Equal(string.Empty, ports.Reader.Codes);
    }

    [Fact]
    public async Task Only_a_Z2_makes_parameters_cards()
    {
        var service = await Connected();

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.MakeCardAsync(service.Last!.Device, FilterSet.Default));
        Assert.DoesNotContain(Command.Z2FilterCode, ports.Reader.Commands);
    }

    private static Task<ChangeApply<ParamWriteResult>?> Apply(ReaderService service, ParamField field, int value) =>
        service.ApplyParamsAsync(service.Last!.Device, service.Last.Params!, [new ParamEdit(field, value)]);

    private static RomImage Image(string banner, int payload) =>
        Rom.Read(FakeFlasher.File(banner, payload)).Image ?? throw new InvalidOperationException("not read");

    private static Task<FlashRun?> Flash(
        ReaderService service,
        RomImage image,
        IProgress<FlashProgress>? progress = null,
        CancellationToken stop = default) =>
        service.FlashAsync(service.Last!.Device, image, progress ?? NoReports, stop);

    private ReaderService Service(IFlasher? flasher = null) =>
        new(new SessionStore(temp.Path), ports, "test", flasher);

    private int Refusals()
    {
        var store = new SessionStore(temp.Path);
        return store.Load(Assert.Single(store.List()).Id).Steps.Count(s => s.Kind == StepKind.Refused);
    }

    private async Task<ReaderService> Connected(IFlasher? flasher = null)
    {
        var service = Service(flasher);
        await service.ConnectAsync(FakeReaderPorts.Z397);
        Assert.Null(service.Problem);
        return service;
    }
}
