namespace Gatesmith.App.Tests;

using Avalonia.Controls;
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

    private static readonly PickedFile Cpz2File =
        new("cpz2mfi_v4_1_7_29.rom", FakeFlasher.File(Cpz2Banner, 223 * 132));

    [Fact]
    public Task Without_a_reader_it_leads_to_the_reader_page() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowFirmware(window);

        Assert.True(Named<Border>(window, "NotConnected").IsEffectivelyVisible);
        Click(window, Named<Button>(window, "GoToReader"));

        Assert.Same(vm.ReaderNav.Page, vm.Current);
    });

    [Fact]
    public Task A_file_for_the_reader_installs_with_progress_and_time_left_and_the_new_version_shows() => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var sim = new SimReader();
        var flasher = new FakeFlasher { PauseAt = 118, Becomes = (sim, "10 00 00 01") };
        var (window, vm, _) = Connect(temp, sim, platform, flasher);
        ShowFirmware(window);

        Click(window, Named<Button>(window, "ChooseFile"));
        Assert.Equal("This file fits your reader", Named<TextBlock>(window, "Verdict").Text);
        Assert.Equal("mii_mfi_0_0_16.rom", Named<TextBlock>(window, "FileName").Text);
        Assert.Equal("Matrix-II MF-I", Named<TextBlock>(window, "MadeFor").Text);
        Assert.Equal("1 Feb 2019", Named<TextBlock>(window, "Built").Text);
        Assert.EndsWith("It takes about 3 min.", Named<TextBlock>(window, "Estimate").Text);
        Assert.False(Named<TextBlock>(window, "NotAvailable").IsEffectivelyVisible);
        Assert.False(Named<CheckBox>(window, "Confirm").IsEffectivelyVisible);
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

        Assert.Equal("Firmware updated", Named<TextBlock>(window, "ResultTitle").Text);
        Assert.Equal("Your reader now runs firmware 0.0.16.", Named<TextBlock>(window, "ResultText").Text);
        Assert.Equal(MatrixFile.Bytes, Assert.Single(flasher.Sent).Stream);
        Assert.All(Page(vm).Stages, s => Assert.True(s.IsDone));
        Snapshot(window, "Light-English-firmware-done");
        vm.Reader.ReadAsync().GetAwaiter().GetResult();
        Dispatch();
        Assert.Equal("Firmware updated", Named<TextBlock>(window, "ResultTitle").Text);

        Click(window, Named<Button>(window, "BackToReader"));
        Assert.Same(vm.ReaderNav.Page, vm.Current);
        Assert.Equal("Firmware 0.0.16", Named<TextBlock>(window, "Firmware").Text);
    });

    [Fact]
    public Task A_finished_update_whose_read_fails_says_to_read_again() => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var sim = new SimReader();
        var (window, vm, _) = Connect(temp, sim, platform, new FakeFlasher());
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));
        sim.GarbleReads = true;

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal("Firmware updated", Named<TextBlock>(window, "ResultTitle").Text);
        Assert.Equal(
            "Read the reader again to see the firmware it runs now.", Named<TextBlock>(window, "ResultText").Text);
        Assert.True(Page(vm).Stages[^1].IsFailed);
        Assert.NotNull(Named<TextBlock>(window, "Problem").Text);
    });

    [Fact]
    public Task A_stopped_update_leaves_the_reader_in_update_mode_and_starts_again_on_it() => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var flasher = new FakeFlasher { PauseAt = 10 };
        var (window, vm, _) = Connect(temp, new SimReader(), platform, flasher);
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));
        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Click(window, Named<Button>(window, "Stop"));
        Dispatch();

        Assert.Equal("Update stopped", Named<TextBlock>(window, "ResultTitle").Text);
        Assert.StartsWith("The reader may wait in update mode", Named<TextBlock>(window, "ResultText").Text);
        Assert.EndsWith("Start the update again.", Named<TextBlock>(window, "ResultText").Text);
        Assert.True(vm.Reader.IsStale);
        Snapshot(window, "Light-English-firmware-stopped");
        Click(window, Named<RadioButton>(window, "ReaderButton"));
        Assert.StartsWith("An update did not finish", Named<TextBlock>(window, "Note").Text);
        ShowFirmware(window);

        Click(window, Named<Button>(window, "Again"));
        Assert.True(Named<Border>(window, "InUpdateMode").IsEffectivelyVisible);
        Assert.False(Named<Border>(window, "Stale").IsEffectivelyVisible);
        Assert.Equal("This file fits your reader", Named<TextBlock>(window, "Verdict").Text);
        flasher.PauseAt = null;
        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal("Firmware updated", Named<TextBlock>(window, "ResultTitle").Text);
        Assert.Equal(2, flasher.Sent.Count);
        Assert.False(vm.Reader.IsStale);
        Assert.False(vm.Reader.InUpdateMode);
    });

    [Fact]
    public Task A_retry_that_fails_before_sending_still_says_the_reader_may_wait_in_update_mode() => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var flasher = new FakeFlasher { PauseAt = 10 };
        var (window, _, _) = Connect(temp, new SimReader(), platform, flasher);
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));
        Click(window, Named<Button>(window, "Start"));
        Dispatch();
        Click(window, Named<Button>(window, "Stop"));
        Dispatch();
        Click(window, Named<Button>(window, "Again"));
        (flasher.PauseAt, flasher.Throws, flasher.FailAt) = (null, new DeviceException(ErrorCode.NoReply, "no"), 0);

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal("Update failed", Named<TextBlock>(window, "ResultTitle").Text);
        Assert.EndsWith("Start the update again.", Named<TextBlock>(window, "ResultText").Text);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_stopped_update_drops_its_result_once_a_reader_answers(bool another) => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var sim = new SimReader();
        var (window, vm, _) = Connect(temp, sim, platform, new FakeFlasher { PauseAt = 10 });
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));
        Click(window, Named<Button>(window, "Start"));
        Dispatch();
        Click(window, Named<Button>(window, "Stop"));
        Dispatch();
        sim.Identity = another ? SimReader.Cpz2 : sim.Identity;

        vm.Reader.ReadAsync().GetAwaiter().GetResult();
        Dispatch();

        Assert.Null(Named<TextBlock>(window, "ResultTitle").Text);
        Assert.False(vm.Reader.InUpdateMode);
        Assert.Equal(
            another ? "This file is for Matrix-II MF-I" : "This file fits your reader",
            Named<TextBlock>(window, "Verdict").Text);
    });

    [Fact]
    public Task A_link_lost_during_an_update_says_it_cannot_start_again_here() => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var flasher = new FakeFlasher { Throws = new DeviceException(ErrorCode.LinkLost, "COM11 is gone"), FailAt = 3 };
        var (window, vm, _) = Connect(temp, new SimReader(), platform, flasher);
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));

        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal("Update failed", Named<TextBlock>(window, "ResultTitle").Text);
        Assert.EndsWith(StuckEnding, Named<TextBlock>(window, "ResultText").Text);
        Assert.Null(vm.Reader.Port);
    });

    [Fact]
    public Task A_disconnect_after_a_stopped_update_keeps_saying_the_reader_may_wait_in_update_mode() => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var (window, vm, _) = Connect(temp, new SimReader(), platform, new FakeFlasher { PauseAt = 10 });
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));
        Click(window, Named<Button>(window, "Start"));
        Dispatch();
        Click(window, Named<Button>(window, "Stop"));
        Dispatch();

        vm.Reader.DisconnectAsync().GetAwaiter().GetResult();
        Dispatch();

        Assert.Equal("Update stopped", Named<TextBlock>(window, "ResultTitle").Text);
        Assert.EndsWith(StuckEnding, Named<TextBlock>(window, "ResultText").Text);
        Assert.False(Named<Button>(window, "Again").IsEffectivelyVisible);
        Assert.True(Named<Button>(window, "BackToReader").IsEffectivelyVisible);
    });

    [Fact]
    public Task A_record_that_stops_after_an_unfinished_update_says_it_cannot_start_again_here() => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var (window, vm, _) = Connect(temp, new SimReader(), platform, new FakeFlasher { PauseAt = 10 });
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));
        Click(window, Named<Button>(window, "Start"));
        Dispatch();
        Click(window, Named<Button>(window, "Stop"));
        Dispatch();
        var steps = Path.Combine(Assert.Single(vm.Reader.Store.List()).Folder, SessionFiles.Steps);
        File.SetAttributes(steps, FileAttributes.ReadOnly);
        try
        {
            // A refusal is the next step recorded, and the record stops there.
            var other = Rom.Read(FakeFlasher.File(Cpz2Banner, 132)).Image!;
            vm.Reader.FlashAsync(vm.Reader.Last!.Device, other, false, new Progress<FlashProgress>(_ => { }), default)
                .GetAwaiter().GetResult();
            Dispatch();

            Assert.NotNull(vm.Reader.RecordProblem);
            Assert.True(vm.Reader.InUpdateMode);
            Assert.EndsWith(StuckEnding, Named<TextBlock>(window, "ResultText").Text);
            Assert.False(Named<Button>(window, "Again").IsEffectivelyVisible);
            Click(window, Named<Button>(window, "BackToReader"));
            Assert.EndsWith(StuckEnding, Named<TextBlock>(window, "Note").Text);
            ShowFirmware(window);
            Click(window, Named<Button>(window, "ChooseFile"));
            Assert.False(Named<Border>(window, "InUpdateMode").IsEffectivelyVisible);
            Assert.NotNull(Named<TextBlock>(window, "RecordProblem").Text);
            Assert.False(Named<Button>(window, "Start").IsEffectivelyEnabled);
        }
        finally
        {
            File.SetAttributes(steps, FileAttributes.Normal);
        }
    });

    [Fact]
    public Task Stop_goes_once_sending_ended() => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var flasher = new FakeFlasher { PauseAtRestart = true };
        var (window, _, _) = Connect(temp, new SimReader(), platform, flasher);
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));
        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal("Waiting for the reader to restart", Named<TextBlock>(window, "StageText").Text);
        Assert.False(Named<Button>(window, "Stop").IsEffectivelyVisible);

        flasher.Resume();
        Dispatch();
        Assert.Equal("Firmware updated", Named<TextBlock>(window, "ResultTitle").Text);
    });

    [Fact]
    public Task A_stopped_session_record_blocks_the_update_and_says_why() => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var (window, vm, _) = Connect(temp, new SimReader(), platform, new FakeFlasher());
        var steps = Path.Combine(Assert.Single(vm.Reader.Store.List()).Folder, SessionFiles.Steps);
        File.SetAttributes(steps, FileAttributes.ReadOnly);
        try
        {
            vm.Reader.ReadAsync().GetAwaiter().GetResult();
            ShowFirmware(window);
            Click(window, Named<Button>(window, "ChooseFile"));

            Assert.Equal("This file fits your reader", Named<TextBlock>(window, "Verdict").Text);
            Assert.False(Named<Button>(window, "Start").IsEffectivelyEnabled);
            Assert.NotNull(Named<TextBlock>(window, "RecordProblem").Text);
        }
        finally
        {
            File.SetAttributes(steps, FileAttributes.Normal);
        }
    });

    [Fact]
    public Task A_failed_update_says_why_with_technical_details() => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var flasher = new FakeFlasher { Ends = FlashEnd.Failed };
        var (window, vm, _) = Connect(temp, new SimReader(), platform, flasher);
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));
        Click(window, Named<Button>(window, "Start"));
        Dispatch();

        Assert.Equal("Update failed", Named<TextBlock>(window, "ResultTitle").Text);
        Assert.Equal(
            "The reader stopped answering or refused a part", Named<TextBlock>(window, "ResultProblem").Text);
        Assert.True(vm.Reader.InUpdateMode);
        Assert.True(vm.Reader.IsStale);
        ShowPreferences(window);
        Click(window, Technical(window));
        ShowFirmware(window);

        Assert.Equal(
            "The reader stopped answering or refused a part (no reply to record 112)",
            Named<TextBlock>(window, "ResultProblem").Text);
    });

    [Fact]
    public Task A_file_that_may_be_for_another_reader_starts_only_once_the_user_says_it_is_for_this_one() =>
        Run(temp =>
        {
            var platform = new FakePlatform { Firmware = Cpz2File };
            var sim = new SimReader(SimReader.Cpz2);
            var flasher = new FakeFlasher();
            var (window, vm, _) = Connect(temp, sim, platform, flasher);
            ShowFirmware(window);
            Click(window, Named<Button>(window, "ChooseFile"));

            Assert.Equal("This file may be for another reader", Named<TextBlock>(window, "Verdict").Text);
            Assert.StartsWith(
                "Files for CP-Z-2 MF, CP-Z-2 MF-I, Matrix-II MF-I carry",
                Named<TextBlock>(window, "VerdictHelp").Text);
            Assert.False(Named<Button>(window, "Start").IsEffectivelyEnabled);

            Click(window, Named<CheckBox>(window, "Confirm"));
            Dispatch();
            Assert.True(Named<Button>(window, "Start").IsEffectivelyEnabled);

            // The user's word was for the reader read then, not for another one read since.
            sim.Identity = "1D 07 01 04";
            vm.Reader.ReadAsync().GetAwaiter().GetResult();
            Dispatch();
            Assert.False(Named<CheckBox>(window, "Confirm").IsChecked);
            Assert.False(Named<Button>(window, "Start").IsEffectivelyEnabled);

            Click(window, Named<CheckBox>(window, "Confirm"));
            Dispatch();
            Click(window, Named<Button>(window, "Start"));
            Dispatch();
            Assert.Equal("Firmware updated", Named<TextBlock>(window, "ResultTitle").Text);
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

        Assert.StartsWith("This file is for Matrix-III NFC", Named<TextBlock>(window, "Verdict").Text);
        Assert.StartsWith("Your reader is a CP-Z-2 MF-I", Named<TextBlock>(window, "VerdictHelp").Text);
        Assert.False(Named<Button>(window, "Start").IsEffectivelyEnabled);
        Assert.Null(Named<TextBlock>(window, "Estimate").Text);
        Snapshot(window, "Light-English-firmware-other");

        platform.Firmware = new("notes.rom", [1, 2, 3]);
        Click(window, Named<Button>(window, "ChooseFile"));
        Assert.Equal("This isn't a firmware file Gatesmith can read", Named<TextBlock>(window, "Verdict").Text);
        Assert.False(Named<Button>(window, "Start").IsEffectivelyEnabled);

        platform.Firmware = new("cut.rom", FakeFlasher.File(MatrixBanner, 133));
        Click(window, Named<Button>(window, "ChooseFile"));
        Assert.Equal("This file looks damaged or cut short", Named<TextBlock>(window, "Verdict").Text);
        Assert.StartsWith("Download the firmware again", Named<TextBlock>(window, "VerdictHelp").Text);

        platform.Firmware = new("huge.rom", FakeFlasher.File(MatrixBanner, 40_000 * 132));
        Click(window, Named<Button>(window, "ChooseFile"));
        Dispatch();
        Assert.Equal("This isn't a firmware file Gatesmith can read", Named<TextBlock>(window, "Verdict").Text);

        platform.FirmwareFails = new IOException("locked");
        Click(window, Named<Button>(window, "ChooseFile"));
        Dispatch();
        Assert.Equal("The file could not be read", Named<TextBlock>(window, "Verdict").Text);
        Assert.StartsWith("Close the file in other programs", Named<TextBlock>(window, "VerdictHelp").Text);

        Click(window, Named<Button>(window, "Clear"));
        Assert.False(Named<Border>(window, "FileCard").IsEffectivelyVisible);
    });

    [Fact]
    public Task Without_a_flasher_a_file_is_checked_but_not_installed() => Run(temp =>
    {
        var platform = new FakePlatform { Firmware = MatrixFile };
        var (window, _, _) = Connect(temp, new SimReader(), platform);
        ShowFirmware(window);
        Click(window, Named<Button>(window, "ChooseFile"));

        Assert.Equal("This file fits your reader", Named<TextBlock>(window, "Verdict").Text);
        Assert.True(Named<TextBlock>(window, "NotAvailable").IsEffectivelyVisible);
        Assert.False(Named<Button>(window, "Start").IsEffectivelyEnabled);
    });

    private static FirmwarePageViewModel Page(MainViewModel vm) => (FirmwarePageViewModel)vm.FirmwareNav.Page;

    private static void ShowFirmware(Window window) => Click(window, Named<RadioButton>(window, "FirmwareButton"));
}
