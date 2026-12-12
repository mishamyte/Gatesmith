namespace Gatesmith.App.Tests;

using Avalonia.Controls;
using Gatesmith.App.Controls;
using Gatesmith.App.Readers;
using Gatesmith.App.ViewModels;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The firmware page in a headless window: a file is checked against the reader read last; an update (on a fake
/// flasher) shows its stage, progress and time left, can be stopped, and ends with what the reader runs.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class FirmwarePageTests(UiSession ui) : UiTest(ui)
{
    /// <summary>A Matrix-II MF-I banner (ironlogic_re REPORT §14): it fits the default sim, a Matrix-II MF-I.</summary>
    private const string MatrixBanner = "MIIimfi(1-65535) /bild 10:00 01.02.19 /code 10:00 01.02.19";

    /// <summary>A CP-Z-2 MF-I banner as the vendor's images have it (ironlogic_re REPORT §1).</summary>
    private const string Cpz2Banner = "cpz2m(1-65535) /bild 17:35 25.04.25 /code 17:35 25.04.25";

    /// <summary>How the result ends when the reader may wait in update mode and no update can start here.</summary>
    private const string StuckEnding = "the connection closed or its record stopped.";

    /// <summary>223 payload records plus one for the trailer: 224 old-type records, as the design shows.</summary>
    private static readonly PickedFile MatrixFile =
        new("mii_mfi_0_0_16.rom", FakeFlasher.File(MatrixBanner, 223 * 132));

    /// <summary>
    /// 29 500 bytes, as the CP-Z-2 MF-I's files: over <see cref="Rom.SmallImage"/>, so for that reader alone.
    /// </summary>
    private static readonly PickedFile Cpz2File =
        new("cpz2mfi_v4_1_7_29.rom", FakeFlasher.File(Cpz2Banner, 223 * 132));

    /// <summary>
    /// 14 848 bytes, as the old Matrix-II MF-I file that carries the CP-Z-2's banner: under
    /// <see cref="Rom.SmallImage"/>, so it may be for any of three readers.
    /// </summary>
    private static readonly PickedFile SmallCpz2File =
        new("mt2_1003.rom", FakeFlasher.File(Cpz2Banner, 112 * 132));

    [Fact]
    public Task Without_a_reader_it_leads_to_the_reader_page() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowFirmware(window);

        Assert.True(Named<NoticeCard>(window, "NotConnected").IsEffectivelyVisible);
        Click(window, Named<Button>(window, "GoToReader"));

        Assert.Same(vm.ReaderNav.Page, vm.Current);
    });

    [Fact]
    public Task A_file_for_the_reader_installs_with_progress_and_time_left_and_the_new_version_shows() => Run(temp =>
    {
        var sim = new SimReader();
        var flasher = new FakeFlasher { PauseAt = 118, Becomes = (sim, "10 00 00 01") };
        var (window, vm) = Chosen(temp, flasher, sim);

        Assert.Equal("This file fits your reader", Said(window, "Verdict"));
        Assert.Equal(["ok"], Marks(window, "Verdict"));
        Assert.Equal("mii_mfi_0_0_16.rom", Named<TextBlock>(window, "FileName").Text);
        Assert.Equal("Matrix-II MF-I", Named<TextBlock>(window, "MadeFor").Text);
        Assert.Equal("1 Feb 2019", Named<TextBlock>(window, "Built").Text);
        Assert.EndsWith("It takes about 2 min.", Named<TextBlock>(window, "Estimate").Text);
        Assert.False(Named<TextBlock>(window, "NotAvailable").IsEffectivelyVisible);
        Snapshot(window, "Light-English-firmware-file");

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal("Sending the new firmware", Named<TextBlock>(window, "StageText").Text);
        Assert.Equal("Part 118 of 224", Named<TextBlock>(window, "PartText").Text);
        Assert.Equal("Elapsed 1:05", Named<TextBlock>(window, "ElapsedText").Text);
        Assert.Equal("Time left about 1:00", Named<TextBlock>(window, "TimeLeft").Text);
        Assert.Equal("52%", Named<TextBlock>(window, "PercentText").Text);
        Assert.True(Named<Button>(window, "Stop").IsEffectivelyVisible);
        Assert.True(vm.Reader.IsBusy);
        Snapshot(window, "Light-English-firmware-progress");

        flasher.Resume();
        Dispatch();

        Assert.Equal("Firmware updated", Said(window, "ResultTitle"));
        Assert.Equal(["ok"], Marks(window, "ResultTitle"));
        Assert.Equal("Your reader now runs firmware 0.0.16.", Named<TextBlock>(window, "ResultText").Text);
        Assert.Equal(MatrixFile.Bytes, Assert.Single(flasher.Sent).Stream.ToArray());
        Assert.All(Page(vm).Stages, s => Assert.Equal(StepState.Done, s.State));
        Snapshot(window, "Light-English-firmware-done");
        vm.Reader.ReadAsync().GetAwaiter().GetResult();
        Dispatch();
        Assert.Equal("Firmware updated", Said(window, "ResultTitle"));

        Click(window, Named<Button>(window, "BackToReader"));
        Assert.Same(vm.ReaderNav.Page, vm.Current);
        Assert.Equal("Firmware 0.0.16", Named<TextBlock>(window, "Firmware").Text);
    });

    [Fact]
    public Task A_finished_update_whose_read_fails_says_to_read_again() => Run(temp =>
    {
        var sim = new SimReader();
        var (window, vm) = Chosen(temp, new FakeFlasher(), sim);
        sim.GarbleReads = true;

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal("Firmware updated", Said(window, "ResultTitle"));
        Assert.Empty(Marks(window, "ResultTitle"));
        Assert.Equal(
            "Read the reader again to see the firmware it runs now.", Named<TextBlock>(window, "ResultText").Text);
        Assert.Equal(StepState.Failed, Page(vm).Stages[^1].State);
        Assert.NotNull(Named<TextBlock>(window, "Problem").Text);
    });

    [Fact]
    public Task A_reader_left_in_update_mode_that_gives_no_read_still_says_it_waits() => Run(temp =>
    {
        var sim = new SimReader();
        var (window, _, _) = Stopped(temp, sim);
        ShowReader(window);
        Click(window, Named<Button>(window, "Disconnect"));
        sim.GarbleReads = true;

        Click(window, Named<Button>(window, "Connect"));

        var plate = Named<Faceplate>(window, "Faceplate");
        Assert.Equal("Waiting in update mode", plate.Status);
        Assert.True(plate.IsWaiting);
        Assert.True(Named<NoticeCard>(window, "Note").IsEffectivelyVisible);
    });

    [Fact]
    public Task A_stopped_update_leaves_the_reader_in_update_mode_and_starts_again_on_it() => Run(temp =>
    {
        var (window, vm, flasher) = Stopped(temp);

        Assert.Equal("Update stopped", Said(window, "ResultTitle"));
        Assert.Empty(Marks(window, "ResultTitle"));
        Assert.StartsWith("The reader may wait in update mode", Named<TextBlock>(window, "ResultText").Text);
        Assert.EndsWith("Start the update again.", Named<TextBlock>(window, "ResultText").Text);
        Assert.True(vm.Reader.IsStale);
        Snapshot(window, "Light-English-firmware-stopped");
        ShowReader(window);
        Assert.StartsWith("An update did not finish", Named<NoticeCard>(window, "Note").Text);

        // The faceplate's light waits, and the note leads back to the update.
        var plate = Named<Faceplate>(window, "Faceplate");
        Assert.Equal("Waiting in update mode", plate.Status);
        Assert.True(plate.IsWaiting);
        Assert.Contains("warn", Named<NoticeCard>(window, "Note").Classes);
        Assert.False(Named<Button>(window, "NoteReadAgain").IsEffectivelyVisible);
        Click(window, Named<Button>(window, "FinishUpdate"));
        Assert.Same(vm.FirmwareNav.Page, vm.Current);

        Click(window, Named<Button>(window, "Again"));
        Assert.True(Named<NoticeCard>(window, "InUpdateMode").IsEffectivelyVisible);
        Assert.False(Shows(window, "Stale"));
        Assert.Equal("This file fits your reader", Said(window, "Verdict"));
        flasher.PauseAt = null;
        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal("Firmware updated", Said(window, "ResultTitle"));
        Assert.Equal(2, flasher.Sent.Count);
        Assert.Equal(ReaderState.Current, vm.Reader.State);
    });

    [Fact]
    public Task A_retry_that_fails_before_sending_still_says_the_reader_may_wait_in_update_mode() => Run(temp =>
    {
        var (window, _, flasher) = Stopped(temp);
        Click(window, Named<Button>(window, "Again"));
        (flasher.PauseAt, flasher.Throws, flasher.FailAt) = (null, new DeviceException(ErrorCode.NoReply, "no"), 0);

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal("Update failed", Said(window, "ResultTitle"));
        Assert.EndsWith("Start the update again.", Named<TextBlock>(window, "ResultText").Text);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_stopped_update_drops_its_result_once_a_reader_answers(bool another) => Run(temp =>
    {
        var sim = new SimReader();
        var (window, vm, _) = Stopped(temp, sim);
        sim.Identity = another ? SimReader.Cpz2 : sim.Identity;

        vm.Reader.ReadAsync().GetAwaiter().GetResult();
        Dispatch();

        Assert.Null(Said(window, "ResultTitle"));
        Assert.Equal(ReaderState.Current, vm.Reader.State);
        Assert.Equal(
            another ? "This file is for Matrix-II MF-I" : "This file fits your reader",
            Said(window, "Verdict"));
    });

    [Fact]
    public Task A_link_lost_during_an_update_says_it_cannot_start_again_here() => Run(temp =>
    {
        var flasher = new FakeFlasher { Throws = new DeviceException(ErrorCode.LinkLost, "COM11 is gone"), FailAt = 3 };
        var (window, vm) = Chosen(temp, flasher);

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal("Update failed", Said(window, "ResultTitle"));
        Assert.EndsWith(StuckEnding, Named<TextBlock>(window, "ResultText").Text);
        Assert.Null(vm.Reader.Port);
    });

    [Fact]
    public Task A_disconnect_after_a_stopped_update_keeps_saying_the_reader_may_wait_in_update_mode() => Run(temp =>
    {
        var (window, vm, _) = Stopped(temp);

        vm.Reader.DisconnectAsync().GetAwaiter().GetResult();
        Dispatch();

        Assert.Equal("Update stopped", Said(window, "ResultTitle"));
        Assert.EndsWith(StuckEnding, Named<TextBlock>(window, "ResultText").Text);
        Assert.False(Named<Button>(window, "Again").IsEffectivelyVisible);
        Assert.True(Named<Button>(window, "BackToReader").IsEffectivelyVisible);
    });

    [Fact]
    public Task A_record_that_stops_after_an_unfinished_update_says_it_cannot_start_again_here() => Run(temp =>
    {
        var (window, vm, _) = Stopped(temp);
        using var steps = new ReadOnlyFile(temp.StepsFile());

        // A CP-Z-2 MF-I file is not for this Matrix-II: its refusal is the next step recorded, and the record stops
        // there.
        var other = Rom.Read(FakeFlasher.File(Cpz2Banner, 223 * 132)).Image!;
        vm.Reader.FlashAsync(vm.Reader.Last!.Device, other, new Relay(_ => { }), default)
            .GetAwaiter().GetResult();
        Dispatch();

        Assert.NotNull(vm.Reader.RecordProblem);
        Assert.Equal(ReaderState.UpdateModeStuck, vm.Reader.State);
        Assert.EndsWith(StuckEnding, Named<TextBlock>(window, "ResultText").Text);
        Assert.False(Named<Button>(window, "Again").IsEffectivelyVisible);
        Click(window, Named<Button>(window, "BackToReader"));
        Assert.EndsWith(StuckEnding, Named<NoticeCard>(window, "Note").Text);
        Assert.False(Named<Button>(window, "FinishUpdate").IsEffectivelyVisible);
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));
        Assert.False(Named<NoticeCard>(window, "InUpdateMode").IsEffectivelyVisible);
        Assert.NotNull(Named<TextBlock>(window, "RecordProblem").Text);
        Assert.False(Named<Button>(window, "Start").IsEffectivelyEnabled);
    });

    [Fact]
    public Task Stop_goes_once_sending_ended() => Run(temp =>
    {
        var flasher = new FakeFlasher { PauseAtRestart = true };
        var (window, _) = Chosen(temp, flasher);
        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal("Waiting for the reader to restart", Named<TextBlock>(window, "StageText").Text);
        Assert.False(Named<Button>(window, "Stop").IsEffectivelyVisible);

        flasher.Resume();
        Dispatch();
        Assert.Equal("Firmware updated", Said(window, "ResultTitle"));
    });

    [Fact]
    public Task A_stopped_session_record_blocks_the_update_and_says_why() => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var (window, vm, _) = Connect(temp, new SimReader(), platform, new FakeFlasher());
        using var steps = new ReadOnlyFile(temp.StepsFile());
        vm.Reader.ReadAsync().GetAwaiter().GetResult();
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));

        Assert.Equal("This file fits your reader", Said(window, "Verdict"));
        Assert.False(Named<Button>(window, "Start").IsEffectivelyEnabled);
        Assert.StartsWith("Changes are off for this connection", Named<TextBlock>(window, "RecordProblem").Text);
    });

    [Fact]
    public Task A_failed_update_says_why_with_technical_details() => Run(temp =>
    {
        var (window, vm) = Chosen(temp, new FakeFlasher { Fails = true });
        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal("Update failed", Said(window, "ResultTitle"));
        Assert.Equal(["bad"], Marks(window, "ResultTitle"));
        Assert.Equal(
            "The reader stopped answering or refused a part", Named<TextBlock>(window, "ResultProblem").Text);
        Assert.Equal(ReaderState.UpdateMode, vm.Reader.State);
        Assert.True(vm.Reader.IsStale);
        ShowPreferences(window);
        Click(window, Technical(window));
        ShowFirmware(window);

        Assert.Equal(
            "The reader stopped answering or refused a part (no reply to record 112)",
            Named<TextBlock>(window, "ResultProblem").Text);
    });

    [Fact]
    public Task A_CP_Z_2_MF_I_file_fits_its_reader_though_small_files_for_other_readers_carry_its_name() => Run(temp =>
    {
        var (window, _) = Chosen(temp, new FakeFlasher(), new SimReader(SimReader.Cpz2), Cpz2File);

        Assert.Equal("This file fits your reader", Said(window, "Verdict"));
        Assert.Equal("CP-Z-2 MF-I", Named<TextBlock>(window, "MadeFor").Text);
        Assert.True(Named<Button>(window, "Start").IsEffectivelyEnabled);
    });

    [Fact]
    public Task A_file_that_may_be_for_another_reader_warns_and_starts_on_the_users_click() => Run(temp =>
    {
        var flasher = new FakeFlasher();
        var (window, _) = Chosen(temp, flasher, new SimReader(SimReader.Cpz2), SmallCpz2File);

        Assert.Equal("This file may be for another reader", Said(window, "Verdict"));
        Assert.Empty(Marks(window, "Verdict"));
        Assert.StartsWith(
            "Files for CP-Z-2 MF, CP-Z-2 MF-I, Matrix-II MF-I carry",
            Named<TextBlock>(window, "VerdictHelp").Text);

        Click(window, Named<Button>(window, "Start"));
        Dispatch();
        Assert.Equal("Firmware updated", Said(window, "ResultTitle"));
        Assert.Single(flasher.Sent);
    });

    [Fact]
    public Task Files_for_other_readers_and_files_that_are_not_firmware_cannot_start() => Run(temp =>
    {
        var platform = new FakePlatform
        {
            Firmware = new("m3nfc.rom", FakeFlasher.File("cpz2nfc_2(1-65535) /build 10:00 01.02.24", 3 * 262)),
        };
        var (window, _, _) = Connect(temp, new SimReader(SimReader.Cpz2), platform, new FakeFlasher());
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));

        Assert.StartsWith("This file is for Matrix-III NFC", Said(window, "Verdict"));
        Assert.Equal(["bad"], Marks(window, "Verdict"));
        Assert.StartsWith("Your reader is a CP-Z-2 MF-I", Named<TextBlock>(window, "VerdictHelp").Text);
        Assert.False(Named<Button>(window, "Start").IsEffectivelyEnabled);
        Assert.Null(Named<TextBlock>(window, "Estimate").Text);
        Snapshot(window, "Light-English-firmware-other");

        platform.Firmware = new("notes.rom", [1, 2, 3]);
        Click(window, Named<Button>(window, "ChooseFile"));
        Assert.Equal("This isn't a firmware file Gatesmith can read", Said(window, "Verdict"));
        Assert.False(Named<Button>(window, "Start").IsEffectivelyEnabled);

        platform.Firmware = new("cut.rom", FakeFlasher.File(MatrixBanner, 133));
        Click(window, Named<Button>(window, "ChooseFile"));
        Assert.Equal("This file looks damaged or cut short", Said(window, "Verdict"));
        Assert.StartsWith("Download the firmware again", Named<TextBlock>(window, "VerdictHelp").Text);

        platform.Firmware = new("huge.rom", FakeFlasher.File(MatrixBanner, 40_000 * 132));
        Click(window, Named<Button>(window, "ChooseFile"));
        Dispatch();
        Assert.Equal("This isn't a firmware file Gatesmith can read", Said(window, "Verdict"));

        platform.FirmwareFails = new IOException("locked");
        Click(window, Named<Button>(window, "ChooseFile"));
        Dispatch();
        Assert.Equal("The file could not be read", Said(window, "Verdict"));
        Assert.StartsWith("Close the file in other programs", Named<TextBlock>(window, "VerdictHelp").Text);

        Click(window, Named<Button>(window, "Clear"));
        Assert.False(Named<Border>(window, "FileCard").IsEffectivelyVisible);
    });

    [Fact]
    public Task Without_a_flasher_a_file_is_checked_but_not_installed() => Run(temp =>
    {
        var (window, _) = Chosen(temp, null);

        Assert.Equal("This file fits your reader", Said(window, "Verdict"));
        Assert.True(Named<TextBlock>(window, "NotAvailable").IsEffectivelyVisible);
        Assert.False(Named<Button>(window, "Start").IsEffectivelyEnabled);
    });

    [Fact]
    public Task An_update_keeps_the_screen_on_and_the_back_button_cannot_leave_it() => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var (window, vm, _) = Connect(temp, null, platform, new FakeFlasher { PauseAt = 10 });
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));
        Assert.Empty(platform.Awake);

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal([true], platform.Awake);
        Assert.True(PressBack(window));
        Dispatch();
        Assert.Same(vm.FirmwareNav.Page, vm.Current);
        Assert.True(vm.Reader.IsFlashing);

        // Preferences opened during the update: back goes back to the update.
        ShowPreferences(window);
        Assert.True(vm.ShowsPreferences);
        Assert.True(PressBack(window));
        Dispatch();
        Assert.Same(vm.FirmwareNav.Page, vm.Current);
        Assert.True(vm.Reader.IsFlashing);

        Click(window, Named<Button>(window, "Stop"));
        Dispatch();

        Assert.Equal([true, false], platform.Awake);
        Assert.False(PressBack(window));
    });

    /// <summary>The screen may sleep again however an update ends: done, failed, or with the link lost.</summary>
    [Theory]
    [InlineData("done")]
    [InlineData("failed")]
    [InlineData("lost")]
    public Task The_screen_may_sleep_again_however_an_update_ends(string end) => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var flasher = end switch
        {
            "failed" => new FakeFlasher { Fails = true },
            "lost" => new FakeFlasher { Throws = new DeviceException(ErrorCode.LinkLost, "COM11 is gone"), FailAt = 3 },
            _ => new FakeFlasher(),
        };
        var (window, vm, _) = Connect(temp, null, platform, flasher);
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.False(vm.Reader.IsFlashing);
        Assert.Equal([true, false], platform.Awake);
    });

    [Fact]
    public Task Closing_during_an_update_asks_first_and_stops_it_before_closing() => Run(temp =>
    {
        var (window, vm, _) = Started(temp);
        var question = Named<Border>(window, "CloseQuestion");
        var (closed, busyAtClose) = (false, true);
        window.Closed += (_, _) => (closed, busyAtClose) = (true, vm.Reader.IsBusy);

        window.Close();
        Dispatch();
        Assert.False(closed);
        Assert.True(question.IsEffectivelyVisible);
        Snapshot(window, "Light-English-close-question");

        Click(window, Named<Button>(window, "KeepUpdating"));
        Assert.False(question.IsEffectivelyVisible);
        Assert.True(vm.Reader.IsFlashing);

        window.Close();
        Dispatch();
        Click(window, Named<Button>(window, "StopAndClose"));
        Dispatch();
        Dispatch();

        Assert.True(closed);
        Assert.False(busyAtClose);
        Assert.Equal(ReaderState.UpdateMode, vm.Reader.State);
        Assert.Equal("stopped", LastFirmwareStep(temp).Text);
    });

    [Fact]
    public Task Stop_and_close_once_every_record_went_out_waits_for_the_update_to_finish() => Run(temp =>
    {
        var flasher = new FakeFlasher { PauseAtRestart = true };
        var (window, vm, _) = Started(temp, flasher);
        var closed = false;
        window.Closed += (_, _) => closed = true;

        window.Close();
        Dispatch();
        Click(window, Named<Button>(window, "StopAndClose"));
        Dispatch();
        var waiting = Named<TextBlock>(window, "Stopping").IsEffectivelyVisible;
        var buttons = Named<Button>(window, "KeepUpdating").IsEffectivelyVisible;
        window.Close();
        Dispatch();
        var openWhileFinishing = !closed;
        flasher.Resume();
        Dispatch();
        Dispatch();

        Assert.True(waiting);
        Assert.False(buttons);
        Assert.True(openWhileFinishing);
        Assert.True(closed);
        Assert.Equal(ReaderState.Current, vm.Reader.State);
        Assert.Equal(WriteOutcome.Applied, LastFirmwareStep(temp).Outcome);
    });

    [Fact]
    public Task The_question_goes_once_the_update_ends_on_its_own() => Run(temp =>
    {
        var (window, _, flasher) = Started(temp);
        var question = Named<Border>(window, "CloseQuestion");
        var closed = false;
        window.Closed += (_, _) => closed = true;

        window.Close();
        Dispatch();
        var asked = question.IsEffectivelyVisible;
        flasher.Resume();
        Dispatch();
        var stillAsked = question.IsEffectivelyVisible;
        window.Close();
        Dispatch();

        Assert.True(asked);
        Assert.False(stillAsked);
        Assert.True(closed);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Closing_when_no_update_runs_closes_at_once(bool afterStopped) => Run(temp =>
    {
        var window = afterStopped ? Stopped(temp).Window : Chosen(temp, new FakeFlasher()).Window;
        var closed = false;
        window.Closed += (_, _) => closed = true;

        window.Close();
        Dispatch();

        Assert.True(closed);
        Assert.False(Named<Border>(window, "CloseQuestion").IsEffectivelyVisible);
    });

    private static FirmwarePageViewModel Page(MainViewModel vm) => (FirmwarePageViewModel)vm.FirmwareNav.Page;

    /// <summary>The last firmware step of the only session: how the update ended, as recorded.</summary>
    private static SessionStep LastFirmwareStep(TempFolder temp)
    {
        var store = new SessionStore(temp.Path);
        return store.Load(Assert.Single(store.List()).Id).Steps.Last(s => s.Write == WriteKind.Firmware);
    }

    /// <summary>
    /// The app with <paramref name="sim"/> (a Matrix-II unless given) read, and <paramref name="file"/> (one for it
    /// unless given) chosen on the firmware page.
    /// </summary>
    private (Window Window, MainViewModel Vm) Chosen(
        TempFolder temp, FakeFlasher? flasher, SimReader? sim = null, PickedFile? file = null)
    {
        var (window, vm, _) = Connect(temp, sim, new FakePlatform { Firmware = file ?? MatrixFile }, flasher);
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));
        return (window, vm);
    }

    /// <summary>An update of a file for the reader, running: by default paused after record 10.</summary>
    private (Window Window, MainViewModel Vm, FakeFlasher Flasher) Started(
        TempFolder temp, FakeFlasher? flasher = null, SimReader? sim = null)
    {
        flasher ??= new FakeFlasher { PauseAt = 10 };
        var (window, vm) = Chosen(temp, flasher, sim);
        Click(window, Named<Button>(window, "Start"));
        Dispatch();
        return (window, vm, flasher);
    }

    /// <summary>An update of a file for the reader, stopped at record 10: the reader may wait in update mode.</summary>
    private (Window Window, MainViewModel Vm, FakeFlasher Flasher) Stopped(TempFolder temp, SimReader? sim = null)
    {
        var (window, vm, flasher) = Started(temp, sim: sim);
        Click(window, Named<Button>(window, "Stop"));
        Dispatch();
        return (window, vm, flasher);
    }
}
