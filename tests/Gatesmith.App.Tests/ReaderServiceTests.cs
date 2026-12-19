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
    internal const string MatrixRom = "MIIimfi(1-65535) /bild 10:00 01.02.19";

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

        var session = new SessionStore(temp.Path).List().ShouldHaveSingleItem();
        session.Problem.ShouldBe(string.Empty);
        session.ExitCode.ShouldBe(0);
        session.Command.ShouldBe("app");
        session.Readers.ShouldHaveSingleItem();
        File.Exists(Path.Combine(session.Folder, "traffic.jsonl")).ShouldBeTrue();
        ports.Reader.Closed.ShouldBeTrue();
    }

    [Fact]
    public async Task A_change_is_backed_up_first_sent_once_and_verified()
    {
        var service = await Connected();
        var before = service.Last!.Params!;

        var applied = await Apply(service, ParamField.Protocol, 1);

        applied.ShouldNotBeNull();
        applied.StoppedAt.ShouldBeNull();
        applied.Outcome.ShouldBe(WriteOutcome.Verified);
        applied.Before.ShouldBe(before);
        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
        service.Last!.Params!.Protocol.ShouldBe(1);
        service.IsStale.ShouldBeFalse();
        var store = new SessionStore(temp.Path);
        var session = store.List().ShouldHaveSingleItem();
        session.Writes.ShouldBe(1);
        session.Outcome.ShouldBe(WriteOutcome.Verified);
        var file = Directory.GetFiles(session.Folder, "*.json").ShouldHaveSingleItem();
        var backup = Backup.OfJson(await File.ReadAllTextAsync(file));
        backup.Params.ShouldBe(before.Raw);
        backup.Version.ShouldBe(service.Last.Device.Raw);
        var kinds = store.Load(session.Id).Steps.Select(s => s.Kind).ToList();
        kinds.IndexOf(StepKind.BackupSaved).ShouldBeInRange(0, kinds.IndexOf(StepKind.Sent) - 1);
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

        applied!.Outcome.ShouldBe(outcome);
        applied.StoppedAt.ShouldBe(stoppedAt);
        applied.Write.ShouldNotBeNull();
        reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
        new SessionStore(temp.Path).List().ShouldHaveSingleItem().Outcome.ShouldBe(outcome);
        if (how == Refusal.StoredOtherwise)
        {
            // Interface goes out in the same byte as the protocol, so a different value there is a mismatch too.
            applied.Write.Mismatches.Select(c => c.Field).ShouldBe([ParamField.Protocol, ParamField.Interface]);
        }
    }

    [Fact]
    public async Task A_reader_changed_since_it_was_read_stops_before_sending()
    {
        var service = await Connected();
        ports.Reader.Store("01 02 00 00 A4");

        var applied = await Apply(service, ParamField.Protocol, 1);

        applied!.StoppedAt.ShouldBe(ApplyStep.Check);
        applied.Outcome.ShouldBeNull();
        applied.Problem!.Key.ShouldBe("Error_ReaderChanged");
        ports.Reader.Commands.ShouldNotContain(Command.WriteParams);
        service.Last!.Params!.Protocol.ShouldBe(2);
        var store = new SessionStore(temp.Path);
        var session = store.List().ShouldHaveSingleItem();
        session.Writes.ShouldBe(0);
        session.WriteInFlight.ShouldBeFalse();
        store.Load(session.Id).Steps.ShouldContain(s => s.Kind == StepKind.Refused);
    }

    [Fact]
    public async Task A_failed_read_after_a_change_that_was_not_sent_is_not_stale()
    {
        var service = await Connected();
        ports.Reader.GarbleReads = true;

        var applied = await Apply(service, ParamField.Protocol, 1);

        applied!.StoppedAt.ShouldBe(ApplyStep.Check);
        applied.WasSent.ShouldBeFalse();
        service.Problem!.Key.ShouldBe("Error_Garbled");
        service.IsStale.ShouldBeFalse();
        ports.Reader.Commands.ShouldNotContain(Command.WriteParams);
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

        applied!.StoppedAt.ShouldBe(ApplyStep.Save);
        applied.Problem!.Key.ShouldBe("Error_ReaderChanged");
        ports.Reader.Written.Count.ShouldBe(sent);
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

        applied!.StoppedAt.ShouldBe(ApplyStep.Save);
        applied.Problem!.Key.ShouldBe("Error_ReaderChanged");
        ports.Reader.Written.Count.ShouldBe(sent);
        Directory.GetFiles(new SessionStore(temp.Path).List().ShouldHaveSingleItem().Folder, "*.json").ShouldBeEmpty();
    }

    [Fact]
    public async Task An_unconfirmed_write_is_reported_and_never_repeated()
    {
        var service = await Connected();
        ports.Reader.GarbleWrites = true;

        var applied = await Apply(service, ParamField.Protocol, 1);

        applied!.StoppedAt.ShouldBe(ApplyStep.Send);
        applied.Outcome.ShouldBe(WriteOutcome.Unconfirmed);
        applied.Problem!.Key.ShouldBe("Error_WriteUnconfirmed");
        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
        service.Last!.Params!.Protocol.ShouldBe(1);
    }

    /// <summary>
    /// Whether the link says so at once or not, a loss during a write is the write's: unconfirmed, never "no change
    /// was cut off" (Error_LostIdle).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_reader_unplugged_during_the_write_ends_the_session_and_the_write_stays_unconfirmed(bool says)
    {
        var service = await Connected();
        ports.Reader.AfterWrite = says ? r => r.Unplug() : r => r.Unplugged = true;

        var applied = await Apply(service, ParamField.Protocol, 1);

        applied!.Outcome.ShouldBe(WriteOutcome.Unconfirmed);
        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
        service.Problem!.Key.ShouldBe("Error_LinkLost");
        service.Port.ShouldBeNull();
        ports.Reader.Closed.ShouldBeTrue();
        var session = new SessionStore(temp.Path).List().ShouldHaveSingleItem();
        session.ExitCode.ShouldBe(1);
        session.Outcome.ShouldBe(WriteOutcome.Unconfirmed);
    }

    [Fact]
    public async Task A_failed_read_after_a_change_marks_the_last_read_stale_until_a_read_works()
    {
        var service = await Connected();
        ports.Reader.AfterWrite = r => r.GarbleReads = true;

        var applied = await Apply(service, ParamField.Protocol, 1);

        applied!.Outcome.ShouldBe(WriteOutcome.NotVerified);
        applied.Write!.After.ShouldBeNull();
        service.IsStale.ShouldBeTrue();
        service.Problem!.Key.ShouldBe("Error_Garbled");
        service.Last!.Params!.Protocol.ShouldBe(0);

        ports.Reader.GarbleReads = false;
        await service.ReadAsync();

        service.IsStale.ShouldBeFalse();
        service.Last!.Params!.Protocol.ShouldBe(1);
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

        run!.End.ShouldBeNull();
        run.Problem!.Key.ShouldBe("Firmware_NotForReader");
        flasher.Sent.ShouldBeEmpty();
        service.IsStale.ShouldBeFalse();
        Refusals().ShouldBe(1);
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

        other!.Problem!.Key.ShouldBe("Firmware_ReaderChanged");
        plain.CanFlash.ShouldBeFalse();
        none!.Problem!.Key.ShouldBe("Firmware_NotAvailable");
        gone!.Problem!.Key.ShouldBe("Firmware_Connect");
        flasher.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_file_that_may_be_for_another_reader_goes_out_on_the_users_start_and_its_record_says_so()
    {
        var flasher = new FakeFlasher();
        var service = await Connected(flasher);
        var image = Image("cpz2m(1-65535)", 132);

        await Flash(service, Image(MatrixRom, 132));
        var run = await Flash(service, image);

        Rom.Fit(run!.Device, image).ShouldBe(RomFit.Unsure);
        run!.End.ShouldBe(FlashEnd.Done);
        flasher.Sent[1].ShouldBeSameAs(image);
        run.After.ShouldBe(run.Device);
        var store = new SessionStore(temp.Path);
        var sent = store.Load(store.List().ShouldHaveSingleItem().Id)
            .Steps.Where(s => s.Kind == StepKind.Sent).ToList();
        sent[0].Technical.ShouldNotContain("share", Case.Sensitive);
        sent[1].Technical.ShouldEndWith(
            "; images for CP-Z-2 MF, CP-Z-2 MF-I, Matrix-II MF-I share its banner");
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
        var steps = store.Load(store.List().ShouldHaveSingleItem().Id).Steps;
        var writes = steps.Where(s => s.Write == WriteKind.Firmware).Select(s => (s.Kind, s.Outcome)).ToList();
        var kinds = steps.Select(s => s.Kind).ToList();
        writes.ShouldBe([
                (StepKind.Sent, null), (StepKind.Result, WriteOutcome.Applied),
                (StepKind.Sent, null), (StepKind.Result, WriteOutcome.Unconfirmed),
            ]);
        kinds.Count(k => k == StepKind.BackupSaved).ShouldBe(3);
        kinds.IndexOf(StepKind.BackupSaved).ShouldBeInRange(0, kinds.IndexOf(StepKind.Sent) - 1);
        steps.Last(s => s.Kind == StepKind.Result).Text.ShouldBe("no reply to record 3");
        steps.Last(s => s.Kind == StepKind.Refused).Text.ShouldBe("firmware not installed: another reader answered");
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
        var raised = new List<string?>();
        service.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        var next = await Flash(service, Image(MatrixRom, 132));

        // Refused before it ran: IsFlashing never changed, so nothing would have told a platform of it.
        raised.ShouldNotContain(nameof(ReaderService.IsFlashing));
        run!.End.ShouldBe(FlashEnd.Done);
        run.After.ShouldBeNull();
        run.Problem.ShouldBeNull();
        why.ShouldBe("Error_Garbled");
        next!.Problem!.Key.ShouldBe("Reader_NoteStale");
        service.State.ShouldBe(ReaderState.Stale);
        flasher.Sent.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Firmware_is_refused_once_the_record_has_stopped()
    {
        var flasher = new FakeFlasher();
        var service = await Connected(flasher);
        using var steps = new ReadOnlyFile(temp.StepsFile());
        await service.ReadAsync();

        var run = await Flash(service, Image(MatrixRom, 132));

        run!.Problem!.Key.ShouldBe("Apply_NoRecord");
        flasher.Sent.ShouldBeEmpty();
        service.IsStale.ShouldBeFalse();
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

        stale.Count.ShouldBe(6);
        stale.ShouldAllBe(s => s);
        run!.End.ShouldBe(end);
        state.ShouldBe(ReaderState.UpdateMode);
        (run.Problem?.Key).ShouldBe(problem);
        change!.Problem!.Key.ShouldBe("Reader_NoteStale");
        ports.Reader.Commands.ShouldNotContain(Command.WriteParams);
        stillWaits.ShouldBe(ReaderState.UpdateMode);
        again!.End.ShouldBe(FlashEnd.Done);
        flasher.Sent.Count.ShouldBe(2);
        flasher.Resuming.ShouldBe([false, true]);
        service.State.ShouldBe(ReaderState.Current);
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

        flashing.ShouldBeTrue();
        refused.ShouldBeNull();
        cutShort.ShouldBeFalse();
        (await stopping).ShouldBeTrue();
        (await running)!.End.ShouldBe(FlashEnd.Done);
        service.IsFlashing.ShouldBeFalse();
        (await service.StopFlashAsync(TimeSpan.Zero)).ShouldBeTrue();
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

        await Should.ThrowAsync<InvalidOperationException>(() => stopping);
        await Should.ThrowAsync<InvalidOperationException>(() => running);
    }

    [Fact]
    public async Task Firmware_is_refused_when_the_backup_before_it_cannot_be_recorded()
    {
        var flasher = new FakeFlasher();
        var service = await Connected(flasher);
        await service.ReadAsync();
        using var steps = new ReadOnlyFile(temp.StepsFile());
        var raised = new List<string?>();
        service.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        var run = await Flash(service, Image(MatrixRom, 132));

        run!.Problem!.Key.ShouldBe("Apply_NoRecord");
        flasher.Sent.ShouldBeEmpty();
        service.State.ShouldBe(ReaderState.Current);

        // Refused before it ran: IsFlashing never changed, so nothing would have told a platform of it.
        raised.ShouldNotContain(nameof(ReaderService.IsFlashing));
    }

    [Fact]
    public async Task Firmware_is_refused_for_a_read_without_settings_to_back_up()
    {
        var flasher = new FakeFlasher();
        var service = await Connected(flasher);
        ports.Reader.ReadStatus = 0x02;
        await service.ReadAsync();

        var run = await Flash(service, Image(MatrixRom, 132));

        run!.Problem!.Key.ShouldBe("Apply_NoBackup");
        service.WhyNotFlash(service.Last!.Device, Image(MatrixRom, 132))!.Key.ShouldBe("Apply_NoBackup");
        flasher.Sent.ShouldBeEmpty();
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

        run!.Problem!.Key.ShouldBe("Error_ReaderChanged");
        service.State.ShouldBe(ReaderState.Stale);
        Refusals().ShouldBe(1);
    }

    [Fact]
    public async Task An_update_that_fails_before_reporting_anything_sent_nothing()
    {
        var service = await Connected(
            new FakeFlasher { Throws = new DeviceException(ErrorCode.NoReply, "no reply to E0"), FailAt = 0 });

        var run = await Flash(service, Image(MatrixRom, 132));

        run!.End.ShouldBe(FlashEnd.Failed);
        service.State.ShouldBe(ReaderState.Current);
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

        retry!.End.ShouldBe(FlashEnd.Failed);
        waits.ShouldBe((ReaderState.UpdateMode, true));
        again!.End.ShouldBe(FlashEnd.Done);
        flasher.Sent.Count.ShouldBe(3);
    }

    [Fact]
    public async Task A_link_lost_during_an_update_closes_the_connection()
    {
        var service = await Connected(
            new FakeFlasher { Throws = new DeviceException(ErrorCode.LinkLost, "COM11 is gone"), FailAt = 3 });

        var run = await Flash(service, Image(MatrixRom, 9 * 132));

        run!.End.ShouldBe(FlashEnd.Failed);
        run.Problem!.Key.ShouldBe("Error_LinkLost");
        service.Port.ShouldBeNull();
        service.Last.ShouldBeNull();
        service.State.ShouldBe(ReaderState.UpdateModeStuck);
    }

    [Fact]
    public async Task Without_a_session_record_nothing_is_sent()
    {
        var root = temp.File("not-a-folder");
        await File.WriteAllTextAsync(root, string.Empty);
        var service = new ReaderService(new SessionStore(root), ports, "test");
        await service.ConnectAsync(FakeReaderPorts.Z397);

        var applied = await Apply(service, ParamField.Protocol, 1);

        service.Last.ShouldNotBeNull();
        service.RecordProblem.ShouldNotBeNull();
        applied!.StoppedAt.ShouldBe(ApplyStep.Save);
        applied.Problem!.Key.ShouldBe("Apply_NoRecord");
        ports.Reader.Commands.ShouldNotContain(Command.WriteParams);
    }

    [Fact]
    public async Task A_record_that_stops_after_connecting_stops_the_change_before_the_backup()
    {
        var service = await Connected();
        var session = new SessionStore(temp.Path).List().ShouldHaveSingleItem();
        using var steps = new ReadOnlyFile(temp.StepsFile());
        await service.ReadAsync();
        service.RecordProblem.ShouldNotBeNull();

        var applied = await Apply(service, ParamField.Protocol, 1);

        applied!.StoppedAt.ShouldBe(ApplyStep.Save);
        applied.Problem!.Key.ShouldBe("Apply_NoRecord");
        ports.Reader.Commands.ShouldNotContain(Command.WriteParams);
        Directory.GetFiles(session.Folder, "*.json").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_record_that_stops_during_the_write_marks_it_unrecorded_and_stops_the_next()
    {
        var service = await Connected();
        using var steps = ReadOnlyFile.Later(temp.StepsFile());
        ports.Reader.AfterWrite = _ => steps.Take();
        var applied = await Apply(service, ParamField.Protocol, 1);

        applied!.Outcome.ShouldBe(WriteOutcome.Verified);
        applied.Unrecorded.ShouldBeTrue();
        var next = await Apply(service, ParamField.Protocol, 2);
        next!.StoppedAt.ShouldBe(ApplyStep.Save);
        next.Problem!.Key.ShouldBe("Apply_NoRecord");
        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_change_asked_while_another_operation_runs_does_nothing()
    {
        var service = await Connected();
        var gate = new TaskCompletionSource();
        ports.Reader.Gate = gate.Task;
        var reading = service.ReadAsync();

        var applied = await Apply(service, ParamField.Protocol, 1);

        applied.ShouldBeNull();
        service.IsBusy.ShouldBeTrue();
        gate.SetResult();
        await reading;
        ports.Reader.Commands.ShouldNotContain(Command.WriteParams);
    }

    [Fact]
    public async Task Exiting_records_the_end_once()
    {
        var service = await Connected();

        service.EndOnExit();
        service.EndOnExit();
        await service.DisconnectAsync();

        var store = new SessionStore(temp.Path);
        var session = store.List().ShouldHaveSingleItem();
        session.ExitCode.ShouldBe(0);
        store.Load(session.Id).Steps.Where(s => s.Kind == StepKind.Closed).ShouldHaveSingleItem();
        ports.Reader.Closed.ShouldBeTrue();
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

        var session = new SessionStore(temp.Path).List().ShouldHaveSingleItem();
        session.ExitCode.ShouldBeNull();
        session.WriteInFlight.ShouldBeTrue();
        gate.SetResult();
        await applying;
        await service.DisconnectAsync();
        new SessionStore(temp.Path).List().ShouldHaveSingleItem().ExitCode.ShouldBeNull();
    }

    [Fact]
    public async Task A_port_list_that_fails_is_a_problem_until_a_listing_works()
    {
        var service = Service();
        ports.ListFailure = new DeviceException(ErrorCode.PortError, "registry unreadable");

        service.ListPorts();

        service.Ports.ShouldBeEmpty();
        service.Problem!.Key.ShouldBe("Error_ListPorts");

        ports.ListFailure = null;
        service.ListPorts();

        service.Problem.ShouldBeNull();
        service.Ports.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(ErrorCode.PortBusy, "Error_PortBusy")]
    [InlineData(ErrorCode.PortDenied, "Error_PortDenied")]
    [InlineData(ErrorCode.PortError, "Error_PortError")]
    public void A_port_failure_names_its_own_advice(ErrorCode code, string key) =>
        ReaderService.Describe(new DeviceException(code, "COM11")).Key.ShouldBe(key);

    [Fact]
    public async Task A_device_failure_becomes_a_problem_and_the_next_operation_clears_it()
    {
        var service = Service();
        ports.OpenFailure = new DeviceException(ErrorCode.PortBusy, "COM11 is in use by another program");

        await service.ConnectAsync(FakeReaderPorts.Z397);

        service.Problem.ShouldBe(new("Error_PortBusy", "COM11 is in use by another program"));
        service.BusyPort.ShouldBe(FakeReaderPorts.Z397);
        (await service.IsFreeAsync(FakeReaderPorts.Z397)).ShouldBeFalse();
        service.Port.ShouldBeNull();
        new SessionStore(temp.Path).List().ShouldHaveSingleItem().ExitCode.ShouldBe(1);

        ports.OpenFailure = null;
        var free = await service.IsFreeAsync(FakeReaderPorts.Z397);
        var closedAfterLook = ports.Reader.Closed;
        var sessionsAfterLook = new SessionStore(temp.Path).List().Length;
        await service.ConnectAsync(FakeReaderPorts.Z397);

        free.ShouldBeTrue();
        closedAfterLook.ShouldBeTrue();
        sessionsAfterLook.ShouldBe(1);
        service.Problem.ShouldBeNull();
        service.BusyPort.ShouldBeNull();
        service.Last.ShouldNotBeNull();
    }

    [Fact]
    public async Task Filter_switches_are_backed_up_first_sent_once_and_verified()
    {
        ports.Reader = SimReader.NfcWithFilters();
        var service = await Connected();
        var r = service.Last!;
        var edited = r.Filters!.Decode(FilterLayout.Standard).With(FilterField.MPlus, true);

        var applied = await service.ApplyFiltersAsync(r.Device, r.Params!, r.Filters, edited);

        applied.ShouldNotBeNull();
        applied.Outcome.ShouldBe(WriteOutcome.Verified);
        applied.StoppedAt.ShouldBeNull();
        ports.Reader.Commands.Where(c => c == Command.WriteFilters).ShouldHaveSingleItem();
        service.Last!.Filters!.Decode(FilterLayout.Standard).MPlus.ShouldBeTrue();
        var session = new SessionStore(temp.Path).List().ShouldHaveSingleItem();
        session.LastWrite.ShouldBe(WriteKind.Filters);
        Directory.GetFiles(session.Folder, "*.json").ShouldHaveSingleItem();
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
        service.IsStale.ShouldBeTrue();
        ports.Reader.GarbleReads = false;

        // The read before the change still holds what the review was made against; the reader may not.
        var applied = await service.ApplyFiltersAsync(r.Device, r.Params!, r.Filters, edited);

        applied!.StoppedAt.ShouldBe(ApplyStep.Save);
        applied.Problem!.Key.ShouldBe("Reader_NoteStale");
        ports.Reader.Commands.ShouldNotContain(Command.WriteFilters);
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

        (stale!.StoppedAt, stale.Problem!.Key).ShouldBe((ApplyStep.Save, "Error_ReaderChanged"));
        (changed!.StoppedAt, changed.Problem!.Key).ShouldBe((ApplyStep.Check, "Error_ReaderChanged"));
        ports.Reader.Commands.ShouldNotContain(Command.WriteFilters);
    }

    [Fact]
    public async Task Automatic_filter_setup_is_backed_up_first_sent_once_and_shows_its_effect()
    {
        ports.Reader = SimReader.Cpz2AutoSetting(SimReader.AutoSetFilters);
        var service = await Connected();
        var r = service.Last!;
        r.Filters!.Raw.ShouldBe(Hex.Parse(SimReader.DefaultFilters));

        var applied = await service.AutoSetFiltersAsync(r.Device, r.Params!);

        applied.ShouldNotBeNull();
        applied.Outcome.ShouldBe(WriteOutcome.Applied);
        applied.StoppedAt.ShouldBeNull();
        applied.Write!.Before!.Raw.ShouldBe(Hex.Parse(SimReader.DefaultFilters));
        applied.Write.After!.Raw.ShouldBe(Hex.Parse(SimReader.AutoSetFilters));
        ports.Reader.Written.Where(f => f == Hex.Format(FilterWrite.AutoSet())).ShouldHaveSingleItem();
        var session = new SessionStore(temp.Path).List().ShouldHaveSingleItem();
        session.LastWrite.ShouldBe(WriteKind.FilterAutoSet);
        Directory.GetFiles(session.Folder, "*.json").ShouldHaveSingleItem();
        service.Last!.Filters!.Raw.ShouldBe(Hex.Parse(SimReader.AutoSetFilters));
    }

    [Fact]
    public async Task Automatic_filter_setup_the_reader_refuses_changes_nothing()
    {
        ports.Reader = SimReader.Cpz2AutoSetting(SimReader.AutoSetFilters);
        ports.Reader.FilterWriteStatus = 0x02;
        var service = await Connected();

        var applied = await service.AutoSetFiltersAsync(service.Last!.Device, service.Last.Params!);

        (applied!.Outcome, applied.StoppedAt).ShouldBe((WriteOutcome.Refused, ApplyStep.Send));
        ports.Reader.Filters.ShouldBe(SimReader.DefaultFilters);
    }

    [Fact]
    public async Task A_filter_write_this_reader_has_not_is_the_callers_mistake()
    {
        var service = await Connected();
        var r = service.Last!;
        var block = new FilterBlock(Hex.Parse(SimReader.DefaultFilters));

        await Should.ThrowAsync<ArgumentException>(
            () => service.ApplyFiltersAsync(r.Device, r.Params!, block, FilterSet.Default));
        await Should.ThrowAsync<ArgumentException>(() => service.AutoSetFiltersAsync(r.Device, r.Params!));
        ports.Reader.Commands.ShouldNotContain(Command.WriteFilters);
    }

    [Fact]
    public async Task A_parameters_card_goes_to_the_Z2_once_and_is_recorded_with_its_switches()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        var card = FilterSet.Default.With(FilterField.Mf3, false);

        var made = await service.MakeCardAsync(service.Last!.Device, card);

        made!.Outcome.ShouldBe(WriteOutcome.Applied);
        made.Write!.Armed.ShouldBeTrue();
        ports.Reader.Codes.ShouldBe(Hex.Format(FilterWrite.CardCodes(card)));
        var store = new SessionStore(temp.Path);
        var session = store.List().ShouldHaveSingleItem();
        session.LastWrite.ShouldBe(WriteKind.ParametersCard);
        Directory.GetFiles(session.Folder, "*.json").ShouldBeEmpty();
        var sent = store.Load(session.Id).Steps.Single(x => x.Kind == StepKind.Sent);
        sent.Changes.Select(c => c.Field).ShouldBe(["MF3"]);
    }

    [Fact]
    public async Task A_parameters_card_for_another_reader_than_the_one_read_sends_nothing()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        var other = DeviceInfo.TryDecode(Hex.Parse("05 06 00 0B"))!;

        var made = await service.MakeCardAsync(other, FilterSet.Default);

        made!.WasSent.ShouldBeFalse();
        made.Problem!.Key.ShouldBe("Error_ReaderChanged");
        ports.Reader.Commands.ShouldNotContain(Command.Z2FilterCode);
        Refusals().ShouldBe(1);
    }

    [Fact]
    public async Task A_parameters_card_whose_answer_is_lost_is_recorded_unconfirmed_and_the_lost_link_closes()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        ports.Reader.AfterWrite = sim => sim.Unplugged = true;

        var made = await service.MakeCardAsync(service.Last!.Device, FilterSet.Default);

        made!.Outcome.ShouldBe(WriteOutcome.Unconfirmed);
        ports.Reader.Codes.ShouldBe("01");
        service.Problem!.Key.ShouldBe("Error_LinkLost");
        service.Port.ShouldBeNull();
        var session = new SessionStore(temp.Path).List().ShouldHaveSingleItem();
        (session.LastWrite, session.Outcome).ShouldBe((WriteKind.ParametersCard, WriteOutcome.Unconfirmed));
    }

    [Fact]
    public async Task A_parameters_card_cut_off_between_codes_is_unconfirmed_not_nothing_sent()
    {
        ports.Reader = new SimReader(SimReader.Z2) { UnplugAfterCodes = 1 };
        var service = await Connected();

        var made = await service.MakeCardAsync(service.Last!.Device, FilterSet.Default);

        made!.WasSent.ShouldBeTrue();
        made.Outcome.ShouldBe(WriteOutcome.Unconfirmed);
        ports.Reader.Codes.ShouldBe("01");
        Refusals().ShouldBe(0);
        var session = new SessionStore(temp.Path).List().ShouldHaveSingleItem();
        (session.LastWrite, session.Outcome).ShouldBe((WriteKind.ParametersCard, WriteOutcome.Unconfirmed));
    }

    [Fact]
    public async Task A_parameters_card_for_a_Z2_swapped_since_the_read_is_refused_by_the_Z2_check()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        var device = service.Last!.Device;
        ports.Reader.Identity = "05 06 00 0B";

        var made = await service.MakeCardAsync(device, FilterSet.Default);

        made!.WasSent.ShouldBeFalse();
        made.Problem!.Key.ShouldBe("Error_ReaderChanged");
        ports.Reader.Codes.ShouldBe(string.Empty);
        Refusals().ShouldBe(1);
        service.Last!.Device.ShouldNotBe(device);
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

        made!.Outcome.ShouldBe(WriteOutcome.Applied);
        service.IsStale.ShouldBeTrue();
        var next = await service.MakeCardAsync(device, FilterSet.Default);
        next!.Problem!.Key.ShouldBe("Reader_NoteStale");
        ports.Reader.Commands.Count(c => c == Command.Z2FilterCode).ShouldBe(codes);

        ports.Reader.Silent = false;
        await service.ReadAsync();
        service.IsStale.ShouldBeFalse();
    }

    [Fact]
    public async Task A_parameters_card_is_refused_once_the_record_has_stopped()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        using var steps = new ReadOnlyFile(temp.StepsFile());
        await service.ReadAsync();

        var made = await service.MakeCardAsync(service.Last!.Device, FilterSet.Default);

        made!.WasSent.ShouldBeFalse();
        made.Problem!.Key.ShouldBe("Apply_NoRecord");
        ports.Reader.Codes.ShouldBe(string.Empty);
    }

    [Fact]
    public async Task A_record_that_stops_during_a_parameters_card_marks_it_unrecorded_and_stops_the_next()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        using var steps = ReadOnlyFile.Later(temp.StepsFile());
        ports.Reader.AfterWrite = _ => steps.Take();
        var made = await service.MakeCardAsync(service.Last!.Device, FilterSet.Default);

        made!.Outcome.ShouldBe(WriteOutcome.Applied);
        made.Unrecorded.ShouldBeTrue();
        var codes = ports.Reader.Codes;
        var next = await service.MakeCardAsync(service.Last!.Device, FilterSet.Default);
        next!.Problem!.Key.ShouldBe("Apply_NoRecord");
        ports.Reader.Codes.ShouldBe(codes);
    }

    [WindowsFact]
    public async Task A_traffic_log_that_stops_between_card_codes_stops_the_card_unrecorded()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();
        using var traffic = FileLock.Later(temp.TrafficFile());
        ports.Reader.AfterWrite = _ => traffic.Take();

        var made = await service.MakeCardAsync(service.Last!.Device, FilterSet.Default);

        made!.Outcome.ShouldBe(WriteOutcome.Unconfirmed);
        made.Unrecorded.ShouldBeTrue();
        made.Problem!.Cause.ShouldNotBeNull().ShouldContain("nothing more was sent");
        ports.Reader.Codes.ShouldBe("01");
        var session = new SessionStore(temp.Path).List().ShouldHaveSingleItem();
        (session.LastWrite, session.Outcome).ShouldBe((WriteKind.ParametersCard, WriteOutcome.Unconfirmed));
    }

    [Fact]
    public async Task A_parameters_card_with_a_switch_no_card_carries_is_the_callers_mistake()
    {
        ports.Reader = new SimReader(SimReader.Z2);
        var service = await Connected();

        await Should.ThrowAsync<ArgumentException>(
            () => service.MakeCardAsync(service.Last!.Device, FilterSet.Default.With(FilterField.Counter, true)));
        ports.Reader.Codes.ShouldBe(string.Empty);
    }

    [Fact]
    public async Task Only_a_Z2_makes_parameters_cards()
    {
        var service = await Connected();

        await Should.ThrowAsync<ArgumentException>(
            () => service.MakeCardAsync(service.Last!.Device, FilterSet.Default));
        ports.Reader.Commands.ShouldNotContain(Command.Z2FilterCode);
    }

    /// <summary>A firmware file read: <paramref name="payload"/> bytes under <paramref name="banner"/>.</summary>
    internal static RomImage Image(string banner, int payload) =>
        Rom.Read(FakeFlasher.File(banner, payload)).Image ?? throw new InvalidOperationException("not read");

    private static Task<ChangeApply<ParamWriteResult>?> Apply(ReaderService service, ParamField field, int value) =>
        service.ApplyParamsAsync(service.Last!.Device, service.Last.Params!, [new ParamEdit(field, value)]);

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
        return store.Load(store.List().ShouldHaveSingleItem().Id).Steps.Count(s => s.Kind == StepKind.Refused);
    }

    private async Task<ReaderService> Connected(IFlasher? flasher = null)
    {
        var service = Service(flasher);
        await service.ConnectAsync(FakeReaderPorts.Z397);
        service.Problem.ShouldBeNull();
        return service;
    }
}
