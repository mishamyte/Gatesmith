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

    /// <summary>The other pages that show the reader notices, with their snapshot names.</summary>
    private static readonly (Action<Window> Show, string Page)[] OtherPages =
        [(ShowSettings, "settings"), (ShowFilters, "filters")];

    [Fact]
    public Task Without_a_reader_it_leads_to_the_reader_page() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowFirmware(window);

        Named<NoticeCard>(window, "NotConnected").IsEffectivelyVisible.ShouldBeTrue();
        Click(window, Named<Button>(window, "GoToReader"));

        vm.Current.ShouldBeSameAs(vm.ReaderNav.Page);
    });

    /// <summary>
    /// A reader Gatesmith does not update says so at once, instead of offering a file it could only refuse.
    /// </summary>
    [Fact]
    public Task A_reader_gatesmith_does_not_update_says_so_before_any_file() => Run(temp =>
    {
        var nfc = new SimReader(SimReader.Nfc, SimReader.NfcParams);
        var (window, _, _) = Connect(temp, nfc, flasher: new FakeFlasher());
        ShowFirmware(window);

        Named<NoticeCard>(window, "CannotUpdate").Text.ShouldBe(
            "Gatesmith can't update the firmware of the Matrix-III NFC yet: this reader takes updates a newer way. "
            + "Iron Logic's own configurator can update it.");
        Named<PairPanel>(window, "Choose").IsEffectivelyVisible.ShouldBeFalse();
        Misfits(window).ShouldBeEmpty();
    });

    [Fact]
    public Task A_reader_gatesmith_updates_offers_a_file_without_that_notice() => Run(temp =>
    {
        var (window, _, _) = Connect(temp, flasher: new FakeFlasher());
        ShowFirmware(window);

        Named<NoticeCard>(window, "CannotUpdate").IsEffectivelyVisible.ShouldBeFalse();
        Named<Button>(window, "ChooseFile").IsEffectivelyVisible.ShouldBeTrue();
    });

    [Fact]
    public Task A_file_for_the_reader_installs_with_progress_and_time_left_and_the_new_version_shows() => Run(temp =>
    {
        var sim = new SimReader();
        var flasher = new FakeFlasher { PauseAt = 118, Becomes = (sim, "10 00 00 01") };
        var (window, vm) = Chosen(temp, flasher, sim);

        Said(window, "Verdict").ShouldBe("This file fits your reader");
        Marks(window, "Verdict").ShouldBe(["ok"]);
        Named<TextBlock>(window, "FileName").Text.ShouldBe("mii_mfi_0_0_16.rom");
        Named<TextBlock>(window, "MadeFor").Text.ShouldBe("Matrix-II MF-I");
        Named<TextBlock>(window, "Built").Text.ShouldBe("1 Feb 2019");
        Named<TextBlock>(window, "Estimate").Text.ShouldEndWith("It takes about 2 min.");
        Named<TextBlock>(window, "NotAvailable").IsEffectivelyVisible.ShouldBeFalse();
        Snapshot(window, "Light-English-firmware-file");

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Named<TextBlock>(window, "StageText").Text.ShouldBe("Sending the new firmware");
        Named<TextBlock>(window, "PartText").Text.ShouldBe("Part 118 of 224");
        Named<TextBlock>(window, "ElapsedText").Text.ShouldBe("Elapsed 1:05");
        Named<TextBlock>(window, "TimeLeft").Text.ShouldBe("Time left about 1:00");
        Named<TextBlock>(window, "PercentText").Text.ShouldBe("52%");
        Page(vm).Stages.Select(s => s.State)
            .ShouldBe([StepState.Done, StepState.Active, StepState.NotReached, StepState.NotReached]);
        Named<Button>(window, "Stop").IsEffectivelyVisible.ShouldBeTrue();
        vm.Reader.IsBusy.ShouldBeTrue();
        Snapshot(window, "Light-English-firmware-progress");

        flasher.Resume();
        Dispatch();

        Said(window, "ResultTitle").ShouldBe("Firmware updated");
        Marks(window, "ResultTitle").ShouldBe(["ok"]);
        Named<TextBlock>(window, "ResultText").Text.ShouldBe("Your reader now runs firmware 0.0.16.");
        flasher.Sent.ShouldHaveSingleItem().Stream.ToArray().ShouldBe(MatrixFile.Bytes);
        Page(vm).Stages.ShouldAllBe(s => s.State == StepState.Done);
        Snapshot(window, "Light-English-firmware-done");
        vm.Reader.ReadAsync().GetAwaiter().GetResult();
        Dispatch();
        Said(window, "ResultTitle").ShouldBe("Firmware updated");

        Click(window, Named<Button>(window, "BackToReader"));
        vm.Current.ShouldBeSameAs(vm.ReaderNav.Page);
        Named<TextBlock>(window, "Firmware").Text.ShouldBe("Firmware 0.0.16");
    });

    [Fact]
    public Task A_finished_update_whose_read_fails_says_to_read_again() => Run(temp =>
    {
        var sim = new SimReader();
        var (window, vm) = Chosen(temp, new FakeFlasher(), sim);
        sim.GarbleReads = true;

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Said(window, "ResultTitle").ShouldBe("Firmware updated");
        Marks(window, "ResultTitle").ShouldBeEmpty();
        Named<TextBlock>(window, "ResultText").Text.ShouldBe("Read the reader again to see the firmware it runs now.");
        Page(vm).Stages[^1].State.ShouldBe(StepState.Failed);
        Named<TextBlock>(window, "Problem").Text.ShouldNotBeNull();
        Notices(window).IsVisible.ShouldBeFalse();

        // Choosing the next file, the read-again notice shows.
        Click(window, Named<Button>(window, "BackToReader"));
        ShowFirmware(window);
        Named<NoticeCard>(window, "Stale").IsEffectivelyVisible.ShouldBeTrue();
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
        plate.Status.ShouldBe("Waiting in update mode");
        plate.IsWaiting.ShouldBeTrue();
        Named<NoticeCard>(window, "Note").IsEffectivelyVisible.ShouldBeTrue();
    });

    [Fact]
    public Task Settings_and_Filters_lead_a_reader_left_in_update_mode_to_the_update_not_to_a_read() => Run(temp =>
    {
        var (window, vm, _) = Stopped(temp);

        foreach (var (show, page) in OtherPages)
        {
            show(window);
            Snapshot(window, $"Light-English-{page}-update-mode");
            UpdateNoticeText(window, leads: true).ShouldStartWith("An update did not finish");
            Named<NoticeCard>(window, "Stale").IsVisible.ShouldBeFalse();
            Click(window, Named<Button>(window, "NoticeFinishUpdate"));
            vm.Current.ShouldBeSameAs(vm.FirmwareNav.Page);
        }
    });

    [Fact]
    public Task A_stopped_update_leaves_the_reader_in_update_mode_and_starts_again_on_it() => Run(temp =>
    {
        var (window, vm, flasher) = Stopped(temp);

        Said(window, "ResultTitle").ShouldBe("Update stopped");
        Marks(window, "ResultTitle").ShouldBeEmpty();
        Named<TextBlock>(window, "ResultText").Text.ShouldStartWith(
            "The reader may wait in update mode");
        Named<TextBlock>(window, "ResultText").Text.ShouldEndWith("Start the update again.");
        vm.Reader.IsStale.ShouldBeTrue();
        Snapshot(window, "Light-English-firmware-stopped");
        ShowReader(window);
        Named<NoticeCard>(window, "Note").Text.ShouldStartWith("An update did not finish");

        // The faceplate's light waits, and the note leads back to the update.
        var plate = Named<Faceplate>(window, "Faceplate");
        plate.Status.ShouldBe("Waiting in update mode");
        plate.IsWaiting.ShouldBeTrue();
        Named<NoticeCard>(window, "Note").Classes.ShouldContain("warn");
        Named<Button>(window, "NoteReadAgain").IsEffectivelyVisible.ShouldBeFalse();
        Click(window, Named<Button>(window, "FinishUpdate"));
        vm.Current.ShouldBeSameAs(vm.FirmwareNav.Page);

        Click(window, Named<Button>(window, "Again"));
        UpdateNoticeText(window, leads: false).ShouldStartWith("The reader may wait in update mode");
        Named<NoticeCard>(window, "Stale").IsVisible.ShouldBeFalse();
        Said(window, "Verdict").ShouldBe("This file fits your reader");
        flasher.PauseAt = null;
        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Said(window, "ResultTitle").ShouldBe("Firmware updated");
        flasher.Sent.Count.ShouldBe(2);
        vm.Reader.State.ShouldBe(ReaderState.Current);
    });

    [Fact]
    public Task A_retry_that_fails_before_sending_still_says_the_reader_may_wait_in_update_mode() => Run(temp =>
    {
        var (window, _, flasher) = Stopped(temp);
        Click(window, Named<Button>(window, "Again"));
        (flasher.PauseAt, flasher.Throws, flasher.FailAt) = (null, new DeviceException(ErrorCode.NoReply, "no"), 0);

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Said(window, "ResultTitle").ShouldBe("Update failed");
        Named<TextBlock>(window, "ResultText").Text.ShouldEndWith("Start the update again.");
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

        Said(window, "ResultTitle").ShouldBeNull();
        vm.Reader.State.ShouldBe(ReaderState.Current);
        Said(window, "Verdict").ShouldBe(another ? "This file is for Matrix-II MF-I" : "This file fits your reader");
    });

    [Fact]
    public Task A_link_lost_during_an_update_says_it_cannot_start_again_here() => Run(temp =>
    {
        var flasher = new FakeFlasher { Throws = new DeviceException(ErrorCode.LinkLost, "COM11 is gone"), FailAt = 3 };
        var (window, vm) = Chosen(temp, flasher);

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Said(window, "ResultTitle").ShouldBe("Update failed");
        Named<TextBlock>(window, "ResultText").Text.ShouldEndWith(StuckEnding);
        vm.Reader.Port.ShouldBeNull();
    });

    [Fact]
    public Task A_disconnect_after_a_stopped_update_keeps_saying_the_reader_may_wait_in_update_mode() => Run(temp =>
    {
        var (window, vm, _) = Stopped(temp);

        vm.Reader.DisconnectAsync().GetAwaiter().GetResult();
        Dispatch();

        Said(window, "ResultTitle").ShouldBe("Update stopped");
        Named<TextBlock>(window, "ResultText").Text.ShouldEndWith(StuckEnding);
        Named<Button>(window, "Again").IsEffectivelyVisible.ShouldBeFalse();
        Named<Button>(window, "BackToReader").IsEffectivelyVisible.ShouldBeTrue();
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

        vm.Reader.RecordProblem.ShouldNotBeNull();
        vm.Reader.State.ShouldBe(ReaderState.UpdateModeStuck);
        Named<TextBlock>(window, "ResultText").Text.ShouldEndWith(StuckEnding);
        Named<Button>(window, "Again").IsEffectivelyVisible.ShouldBeFalse();
        Click(window, Named<Button>(window, "BackToReader"));
        Named<NoticeCard>(window, "Note").Text.ShouldEndWith(StuckEnding);
        Named<Button>(window, "FinishUpdate").IsEffectivelyVisible.ShouldBeFalse();
        foreach (var (show, _) in OtherPages)
        {
            show(window);
            UpdateNoticeText(window, leads: false).ShouldEndWith(StuckEnding);
        }

        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));
        UpdateNoticeText(window, leads: false).ShouldEndWith(StuckEnding);
        Named<TextBlock>(window, "RecordProblem").Text.ShouldNotBeNull();
        Named<Button>(window, "Start").IsEffectivelyEnabled.ShouldBeFalse();
    });

    [Fact]
    public Task Stop_goes_once_sending_ended() => Run(temp =>
    {
        var flasher = new FakeFlasher { PauseAtRestart = true };
        var (window, _) = Chosen(temp, flasher);
        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Named<TextBlock>(window, "StageText").Text.ShouldBe("Waiting for the reader to restart");
        Named<Button>(window, "Stop").IsEffectivelyVisible.ShouldBeFalse();

        flasher.Resume();
        Dispatch();
        Said(window, "ResultTitle").ShouldBe("Firmware updated");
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

        Said(window, "Verdict").ShouldBe("This file fits your reader");
        Named<Button>(window, "Start").IsEffectivelyEnabled.ShouldBeFalse();
        Named<TextBlock>(window, "RecordProblem").Text.ShouldStartWith(
            "Changes are off for this connection");
    });

    [Fact]
    public Task An_update_refused_at_its_backup_tells_the_platform_nothing() => Run(temp =>
    {
        var platform = new FakePlatform();
        var (window, vm) = Chosen(temp, new FakeFlasher(), platform: platform);

        // The steps file turns read-only. No step was written since, so Start stays on, and the backup's step is the
        // first to fail.
        using var steps = new ReadOnlyFile(temp.StepsFile());
        Named<Button>(window, "Start").IsEffectivelyEnabled.ShouldBeTrue();

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Page(vm).Problem.ShouldNotBeNull().ShouldStartWith("The session record or its log stopped");
        platform.Updates.ShouldBeEmpty();
    });

    [Fact]
    public Task A_failed_update_says_why_with_technical_details() => Run(temp =>
    {
        var (window, vm) = Chosen(temp, new FakeFlasher { Fails = true });
        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Said(window, "ResultTitle").ShouldBe("Update failed");
        Marks(window, "ResultTitle").ShouldBe(["bad"]);
        Named<TextBlock>(window, "ResultProblem").Text.ShouldBe("The reader stopped answering or refused a part");
        vm.Reader.State.ShouldBe(ReaderState.UpdateMode);
        vm.Reader.IsStale.ShouldBeTrue();
        ShowPreferences(window);
        Click(window, Technical(window));
        ShowFirmware(window);

        Named<TextBlock>(window, "ResultProblem").Text.ShouldBe(
            "The reader stopped answering or refused a part (no reply to record 112)");
    });

    [Fact]
    public Task A_CP_Z_2_MF_I_file_fits_its_reader_though_small_files_for_other_readers_carry_its_name() => Run(temp =>
    {
        var (window, _) = Chosen(temp, new FakeFlasher(), new SimReader(SimReader.Cpz2), Cpz2File);

        Said(window, "Verdict").ShouldBe("This file fits your reader");
        Named<TextBlock>(window, "MadeFor").Text.ShouldBe("CP-Z-2 MF-I");
        Named<Button>(window, "Start").IsEffectivelyEnabled.ShouldBeTrue();
    });

    [Fact]
    public Task A_file_that_may_be_for_another_reader_warns_and_starts_on_the_users_click() => Run(temp =>
    {
        var flasher = new FakeFlasher();
        var (window, _) = Chosen(temp, flasher, new SimReader(SimReader.Cpz2), SmallCpz2File);

        Said(window, "Verdict").ShouldBe("This file may be for another reader");
        Marks(window, "Verdict").ShouldBeEmpty();
        Named<TextBlock>(window, "VerdictHelp").Text.ShouldStartWith(
            "Files for CP-Z-2 MF, CP-Z-2 MF-I, Matrix-II MF-I carry");

        Click(window, Named<Button>(window, "Start"));
        Dispatch();
        Said(window, "ResultTitle").ShouldBe("Firmware updated");
        flasher.Sent.ShouldHaveSingleItem();
    });

    [Fact]
    public Task Files_for_other_readers_and_files_that_are_not_firmware_cannot_start() => Run(temp =>
    {
        var nfc = new PickedFile("m3nfc.rom", FakeFlasher.File("cpz2nfc_2(1-65535) /build 10:00 01.02.24", 3 * 262));
        var platform = new FakePlatform();
        var (window, _) = Chosen(temp, new FakeFlasher(), new SimReader(SimReader.Cpz2), nfc, platform);

        Said(window, "Verdict").ShouldStartWith("This file is for Matrix-III NFC");
        Marks(window, "Verdict").ShouldBe(["bad"]);
        Named<TextBlock>(window, "VerdictHelp").Text.ShouldStartWith("Your reader is a CP-Z-2 MF-I");
        Named<Button>(window, "Start").IsEffectivelyEnabled.ShouldBeFalse();
        Named<TextBlock>(window, "Estimate").Text.ShouldBeNull();
        Snapshot(window, "Light-English-firmware-other");

        platform.Firmware = new("notes.rom", [1, 2, 3]);
        Click(window, Named<Button>(window, "ChooseFile"));
        Said(window, "Verdict").ShouldBe("This isn't a firmware file Gatesmith can read");
        Named<Button>(window, "Start").IsEffectivelyEnabled.ShouldBeFalse();

        platform.Firmware = new("cut.rom", FakeFlasher.File(MatrixBanner, 133));
        Click(window, Named<Button>(window, "ChooseFile"));
        Said(window, "Verdict").ShouldBe("This file looks damaged or cut short");
        Named<TextBlock>(window, "VerdictHelp").Text.ShouldStartWith("Download the firmware again");

        platform.Firmware = new("huge.rom", FakeFlasher.File(MatrixBanner, 40_000 * 132));
        Click(window, Named<Button>(window, "ChooseFile"));
        Dispatch();
        Said(window, "Verdict").ShouldBe("This isn't a firmware file Gatesmith can read");

        platform.FirmwareFails = new IOException("locked");
        Click(window, Named<Button>(window, "ChooseFile"));
        Dispatch();
        Said(window, "Verdict").ShouldBe("The file could not be read");
        Named<TextBlock>(window, "VerdictHelp").Text.ShouldStartWith(
            "Close the file in other programs");

        Click(window, Named<Button>(window, "Clear"));
        Named<Border>(window, "FileCard").IsEffectivelyVisible.ShouldBeFalse();
    });

    [Fact]
    public Task Without_a_flasher_a_file_is_checked_but_not_installed() => Run(temp =>
    {
        var (window, _) = Chosen(temp, null);

        Said(window, "Verdict").ShouldBe("This file fits your reader");
        Named<TextBlock>(window, "NotAvailable").IsEffectivelyVisible.ShouldBeTrue();
        Named<Button>(window, "Start").IsEffectivelyEnabled.ShouldBeFalse();
    });

    [Fact]
    public Task An_update_keeps_the_screen_on_and_the_back_button_goes_back_to_it() => Run(temp =>
    {
        var platform = new FakePlatform();
        var (window, vm) = Chosen(temp, new FakeFlasher { PauseAt = 10 }, platform: platform);
        platform.Awake.ShouldBeEmpty();

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        platform.Awake.ShouldBe([true]);
        PressBack(window).ShouldBeTrue();
        Dispatch();
        vm.Current.ShouldBeSameAs(vm.FirmwareNav.Page);
        vm.Reader.IsFlashing.ShouldBeTrue();

        // Preferences opened during the update: back goes back to the update.
        ShowPreferences(window);
        vm.ShowsPreferences.ShouldBeTrue();
        PressBack(window).ShouldBeTrue();
        Dispatch();
        vm.Current.ShouldBeSameAs(vm.FirmwareNav.Page);
        vm.Reader.IsFlashing.ShouldBeTrue();

        // Another page: back shows the update again.
        ShowReader(window);
        PressBack(window).ShouldBeTrue();
        Dispatch();
        vm.Current.ShouldBeSameAs(vm.FirmwareNav.Page);
        vm.Reader.IsFlashing.ShouldBeTrue();

        Click(window, Named<Button>(window, "Stop"));
        Dispatch();

        platform.Awake.ShouldBe([true, false]);
        PressBack(window).ShouldBeFalse();
    });

    [Fact]
    public Task A_phone_shows_how_far_an_update_is_until_it_ends() => Run(temp =>
    {
        var platform = new FakePlatform();
        var (window, vm, _) = Started(temp, platform: platform);

        var shown = platform.Updates.Select(u => u.ShouldNotBeNull()).ToList();
        shown[0].ShouldBe(new UpdateNotice(
            "Firmware updates",
            "Updating the reader's firmware",
            "Keep the converter plugged in until the update ends.",
            0));
        shown.Select(u => u.Percent).ShouldBeInOrder();
        shown.Select(u => u.Percent).Distinct().Count().ShouldBe(shown.Count);
        shown[^1].Percent.ShouldBe((int)Page(vm).Percent);
        shown[^1].Percent.ShouldBeGreaterThan(0);

        // The language changes the notice too.
        ShowPreferences(window);
        Click(window, Radio(window, "Українська"));
        platform.Updates[^1].ShouldNotBeNull().Title.ShouldBe("Оновлення прошивки зчитувача");
        ShowFirmware(window);

        Click(window, Named<Button>(window, "Stop"));
        Dispatch();
        var ended = platform.Updates.Count;
        Dispatch();

        platform.Updates[^1].ShouldBeNull();
        platform.Updates.Count.ShouldBe(ended);
    });

    [Fact]
    public Task A_phone_that_refuses_the_update_as_it_starts_says_to_stay_on_screen_while_it_runs() => Run(temp =>
    {
        var platform = new FakePlatform { RefusesAtStart = true };
        var (window, vm, _) = Started(temp, platform: platform);

        vm.Reader.IsFlashing.ShouldBeTrue();
        Named<NoticeCard>(window, "StayOnScreen").IsEffectivelyVisible.ShouldBeTrue();
        Click(window, Named<Button>(window, "Stop"));
        Dispatch();
        platform.Awake.ShouldBe([true, false]);
    });

    [Fact]
    public Task A_phone_that_will_not_run_the_update_off_screen_says_to_stay_on_it_until_it_ends() => Run(temp =>
    {
        var platform = new FakePlatform();
        var (window, vm, _) = Started(temp, platform: platform);
        Named<NoticeCard>(window, "StayOnScreen").IsEffectivelyVisible.ShouldBeFalse();

        // The phone may say so from another thread.
        Task.Run(platform.Unguarded.ShouldNotBeNull()).Wait();
        Dispatch();

        Named<NoticeCard>(window, "StayOnScreen").IsEffectivelyVisible.ShouldBeTrue();
        Named<NoticeCard>(window, "StayOnScreen").Text.ShouldStartWith("Keep Gatesmith on screen");

        Click(window, Named<Button>(window, "Stop"));
        Dispatch();
        Named<NoticeCard>(window, "StayOnScreen").IsEffectivelyVisible.ShouldBeFalse();

        // The next update starts without it.
        Restart(window);
        vm.Reader.IsFlashing.ShouldBeTrue();
        Named<NoticeCard>(window, "StayOnScreen").IsEffectivelyVisible.ShouldBeFalse();
        Click(window, Named<Button>(window, "Stop"));
        Dispatch();
    });

    /// <summary>
    /// Under a first update the read is stale; under one started again the reader may wait in update mode. Either way
    /// every page says the update runs.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task While_an_update_runs_every_page_says_so_and_offers_neither_a_read_nor_the_update(bool again) =>
        Run(temp =>
        {
            var (window, vm, _) = again ? Stopped(temp) : Started(temp);
            if (again)
            {
                vm.Reader.State.ShouldBe(ReaderState.UpdateMode);
                Restart(window);
            }

            (vm.Reader.State, vm.Reader.IsStale).ShouldBe((ReaderState.Updating, true));
            foreach (var (show, _) in OtherPages)
            {
                show(window);
                UpdateNoticeText(window, leads: false).ShouldStartWith("The reader's firmware is being updated");
                Named<NoticeCard>(window, "Stale").IsVisible.ShouldBeFalse();
            }

            // No edit is offered on a read the update makes out of date.
            ShowSettings(window);
            Named<StackPanel>(window, "Edit").IsEffectivelyVisible.ShouldBeFalse();

            ShowReader(window);
            var plate = Named<Faceplate>(window, "Faceplate");
            (plate.Status, plate.IsWaiting).ShouldBe(("Updating firmware", true));
            Named<NoticeCard>(window, "Note").Text.ShouldStartWith("The reader's firmware is being updated");
            Named<Button>(window, "FinishUpdate").IsEffectivelyVisible.ShouldBeFalse();
            Named<Button>(window, "NoteReadAgain").IsEffectivelyVisible.ShouldBeFalse();

            // The Firmware page shows the update itself, with no notice over it, as it runs and once it stopped.
            ShowFirmware(window);
            Notices(window).IsVisible.ShouldBeFalse();
            Click(window, Named<Button>(window, "Stop"));
            Dispatch();
            Said(window, "ResultTitle").ShouldBe("Update stopped");
            Notices(window).IsVisible.ShouldBeFalse();
        });

    /// <summary>The screen may sleep again however an update ends: done, failed, or with the link lost.</summary>
    [Theory]
    [InlineData("done")]
    [InlineData("failed")]
    [InlineData("lost")]
    public Task The_screen_may_sleep_again_however_an_update_ends(string end) => Run(temp =>
    {
        var platform = new FakePlatform();
        var flasher = end switch
        {
            "failed" => new FakeFlasher { Fails = true },
            "lost" => new FakeFlasher { Throws = new DeviceException(ErrorCode.LinkLost, "COM11 is gone"), FailAt = 3 },
            _ => new FakeFlasher(),
        };
        var (window, vm, _) = Started(temp, flasher, platform: platform);

        vm.Reader.IsFlashing.ShouldBeFalse();
        platform.Awake.ShouldBe([true, false]);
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
        closed.ShouldBeFalse();
        question.IsEffectivelyVisible.ShouldBeTrue();
        Snapshot(window, "Light-English-close-question");

        Click(window, Named<Button>(window, "KeepUpdating"));
        question.IsEffectivelyVisible.ShouldBeFalse();
        vm.Reader.IsFlashing.ShouldBeTrue();

        window.Close();
        Dispatch();
        Click(window, Named<Button>(window, "StopAndClose"));
        Dispatch();
        Dispatch();

        closed.ShouldBeTrue();
        busyAtClose.ShouldBeFalse();
        vm.Reader.State.ShouldBe(ReaderState.UpdateMode);
        LastFirmwareStep(temp).Text.ShouldBe("stopped");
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

        waiting.ShouldBeTrue();
        buttons.ShouldBeFalse();
        openWhileFinishing.ShouldBeTrue();
        closed.ShouldBeTrue();
        vm.Reader.State.ShouldBe(ReaderState.Current);
        LastFirmwareStep(temp).Outcome.ShouldBe(WriteOutcome.Applied);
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

        asked.ShouldBeTrue();
        stillAsked.ShouldBeFalse();
        closed.ShouldBeTrue();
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

        closed.ShouldBeTrue();
        Named<Border>(window, "CloseQuestion").IsEffectivelyVisible.ShouldBeFalse();
    });

    /// <summary>After an update ended: the same file again (the reader read last is the same).</summary>
    private static void Restart(Window window)
    {
        Click(window, Named<Button>(window, "Again"));
        Click(window, Named<Button>(window, "Start"));
        Dispatch();
    }

    /// <summary>
    /// The update notice of the page shown, which must show: its text, and whether it leads to the Firmware page.
    /// </summary>
    private static string UpdateNoticeText(Window window, bool leads)
    {
        var notice = Named<NoticeCard>(window, "InUpdateMode");
        notice.IsEffectivelyVisible.ShouldBeTrue();
        Named<Button>(window, "NoticeFinishUpdate").IsEffectivelyVisible.ShouldBe(leads);
        return notice.Text.ShouldNotBeNull();
    }

    private static FirmwarePageViewModel Page(MainViewModel vm) => (FirmwarePageViewModel)vm.FirmwareNav.Page;

    /// <summary>The last firmware step of the only session: how the update ended, as recorded.</summary>
    private static SessionStep LastFirmwareStep(TempFolder temp)
    {
        var store = new SessionStore(temp.Path);
        return store.Load(store.List().ShouldHaveSingleItem().Id).Steps.Last(s => s.Write == WriteKind.Firmware);
    }

    /// <summary>
    /// The app on <paramref name="platform"/> (a new one unless given) with <paramref name="sim"/> (a Matrix-II unless
    /// given) read, and <paramref name="file"/> (else <see cref="MatrixFile"/>) chosen on the firmware page.
    /// </summary>
    private (Window Window, MainViewModel Vm) Chosen(
        TempFolder temp,
        FakeFlasher? flasher,
        SimReader? sim = null,
        PickedFile? file = null,
        FakePlatform? platform = null)
    {
        platform ??= new FakePlatform();
        platform.Firmware = file ?? MatrixFile;
        var (window, vm, _) = Connect(temp, sim, platform, flasher);
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));
        return (window, vm);
    }

    /// <summary>
    /// An update of <see cref="MatrixFile"/> on <paramref name="sim"/> (a Matrix-II unless given), running on
    /// <paramref name="platform"/> (a new one unless given), paused after record 10 unless given a flasher.
    /// </summary>
    private (Window Window, MainViewModel Vm, FakeFlasher Flasher) Started(
        TempFolder temp, FakeFlasher? flasher = null, SimReader? sim = null, FakePlatform? platform = null)
    {
        flasher ??= new FakeFlasher { PauseAt = 10 };
        var (window, vm) = Chosen(temp, flasher, sim, platform: platform);
        Click(window, Named<Button>(window, "Start"));
        Dispatch();
        return (window, vm, flasher);
    }

    /// <summary>
    /// An update of <see cref="MatrixFile"/> on <paramref name="sim"/> (a Matrix-II unless given), stopped after record
    /// 10: the reader may wait in update mode.
    /// </summary>
    private (Window Window, MainViewModel Vm, FakeFlasher Flasher) Stopped(TempFolder temp, SimReader? sim = null)
    {
        var (window, vm, flasher) = Started(temp, sim: sim);
        Click(window, Named<Button>(window, "Stop"));
        Dispatch();
        return (window, vm, flasher);
    }
}
