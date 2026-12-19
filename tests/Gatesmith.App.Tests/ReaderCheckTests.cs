namespace Gatesmith.App.Tests;

using Avalonia.Controls;
using Gatesmith.App.Controls;
using Gatesmith.App.Readers;
using Gatesmith.App.ViewModels;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The check while idle (<see cref="ReaderService.CheckAsync"/>): a reader that misses two checks in a row shows so on
/// the Reader, Settings, Filters and Firmware pages and takes no change, the traffic log notes only when it stops and
/// starts answering, and a reader that answers again, another reader that answers, or one that did not answer the
/// connect, is read, once.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class ReaderCheckTests(UiSession ui) : UiTest(ui)
{
    [Fact]
    public Task A_reader_that_stops_answering_shows_so_and_is_read_again_once_it_answers() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp, SimReader.NfcWithFilters());
        var before = Traffic(temp).Length;

        Check(vm);
        var afterAnswer = Traffic(temp).Length;
        ports.Reader.Silent = true;
        Check(vm);
        var quietAfterOne = vm.Reader.QuietSince;
        Check(vm);

        afterAnswer.ShouldBe(before);
        quietAfterOne.ShouldBeNull();
        var stopped = Traffic(temp)[before..].ShouldHaveSingleItem();
        stopped.ShouldContain("the reader stopped answering the idle check");
        var plate = Named<Faceplate>(window, "Faceplate");
        plate.IsQuiet.ShouldBeTrue();
        plate.Status.ShouldBe("Not answering");
        Named<TextBlock>(window, "Status").Text.ShouldBe("Z-397 Guard on COM11: not answering");
        Named<NoticeCard>(window, "Note").Text.ShouldNotBeNull().ShouldStartWith("The reader has not answered since ");
        foreach (var theme in EachTheme(window, vm))
        {
            Snapshot(window, $"{theme}-English-reader-not-answering");
        }

        ShowFilters(window);
        Named<NoticeCard>(window, "NotAnswering").IsEffectivelyVisible.ShouldBeTrue();
        Toggle(window, "Counter").IsChecked = true;
        Dispatch();
        Named<Button>(window, "Review").IsEnabled.ShouldBeFalse();

        ports.Reader.Silent = false;
        Check(vm);

        var after = Traffic(temp)[before..];
        after[1].ShouldContain("the reader answers the idle check again");
        after.Length.ShouldBeGreaterThan(2);
        vm.Reader.Reads.ShouldBe(2);
        Named<NoticeCard>(window, "NotAnswering").IsEffectivelyVisible.ShouldBeFalse();
        Named<Button>(window, "Review").IsEnabled.ShouldBeTrue();
        Named<TextBlock>(window, "Status").Text.ShouldBe("Z-397 Guard on COM11");
    });

    /// <summary>Another reader answering is read; one whose read fails is not read again for the same answer.</summary>
    [Fact]
    public Task Another_reader_answering_is_read_once() => Run(temp =>
    {
        var (_, vm, ports) = Connect(temp);

        ports.Reader.Identity = SimReader.Nfc;
        ports.Reader.GarbleReads = true;
        Check(vm);
        Check(vm);
        var versions = Versions(ports.Reader);
        ports.Reader.GarbleReads = false;
        Check(vm);
        Check(vm);

        // The connect's read, two checks and one read for the new answer, which failed; then only checks.
        versions.ShouldBe(4);
        (vm.Reader.Problem?.Key).ShouldBe("Error_Garbled");
        vm.Reader.State.ShouldBe(ReaderState.Stale);
        Hex.Format(vm.Reader.Last.ShouldNotBeNull().Device.Raw).ShouldBe("0F 00 00 01");
        Versions(ports.Reader).ShouldBe(6);
        vm.Reader.Reads.ShouldBe(1);
    });

    /// <summary>
    /// A reader that did not answer the connect (powered later) is asked without a line in the log and read at its first
    /// answer; a read that fails is tried again only once it went silent and answers again.
    /// </summary>
    [Fact]
    public Task A_reader_powered_after_the_connect_is_read_once_it_answers() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397) { Reader = new SimReader { Silent = true } };
        var (window, vm) = Open(temp, ports: ports);
        Until(vm.Reader.ConnectAsync(FakeReaderPorts.Z397));
        var connectProblem = vm.Reader.Problem?.Key;
        var before = Traffic(temp).Length;

        Check(vm);
        Check(vm);
        var silent = (Traffic(temp).Length, vm.Reader.State);
        var asked = Versions(ports.Reader);
        ports.Reader.Silent = false;
        ports.Reader.GarbleReads = true;
        Check(vm);
        Check(vm);
        var failed = (vm.Reader.Problem?.Key, Versions(ports.Reader));
        ports.Reader.Silent = true;
        Check(vm);
        ports.Reader.Silent = false;
        ports.Reader.GarbleReads = false;
        Check(vm);
        Check(vm);

        connectProblem.ShouldBe("Error_NoReply");
        silent.ShouldBe((before, ReaderState.Current));

        // Two checks, one read for the first answer, which failed: one 28 each.
        failed.ShouldBe(("Error_Garbled", asked + 3));
        Traffic(temp).Count(l => l.Contains("the reader answers the idle check", StringComparison.Ordinal))
            .ShouldBe(2);
        vm.Reader.Reads.ShouldBe(1);
        vm.Reader.Problem.ShouldBeNull();
        vm.Reader.State.ShouldBe(ReaderState.Current);
        Named<TextBlock>(window, "Status").Text.ShouldBe("Z-397 Guard on COM11");
    });

    /// <summary>An operation that starts while the check's 28 is out waits for its answer, then runs.</summary>
    [Fact]
    public Task A_read_started_during_a_check_waits_for_it() => Run(temp =>
    {
        var (_, vm, ports) = Connect(temp);
        var gate = new TaskCompletionSource();
        ports.Reader.Gate = gate.Task;

        var check = vm.Reader.CheckAsync();
        var read = vm.Reader.ReadAsync();
        var waited = !read.IsCompleted;
        ports.Reader.Gate = null;
        gate.SetResult();
        Until(Task.WhenAll(check, read));

        waited.ShouldBeTrue();
        vm.Reader.Problem.ShouldBeNull();
        vm.Reader.Reads.ShouldBe(2);
    });

    /// <summary>A link lost under the check closes the connection, as when the link says so itself.</summary>
    [Fact]
    public Task A_check_that_finds_the_link_lost_closes_the_connection() => Run(temp =>
    {
        var (_, vm, ports) = Connect(temp);
        ports.Reader.Unplugged = true;

        Check(vm);

        (vm.Reader.Problem?.Key).ShouldBe("Error_LostIdle");
        vm.IsConnected.ShouldBeFalse();
        ports.Reader.Closed.ShouldBeTrue();
        Traffic(temp).ShouldContain(
            l => l.Contains("the link was lost while no operation ran", StringComparison.Ordinal));
    });

    /// <summary>A change reviewed before the reader stopped answering is refused before its backup.</summary>
    [Fact]
    public Task A_change_is_refused_while_the_reader_is_not_answering() => Run(temp =>
    {
        var (_, vm, ports) = Connect(temp, flasher: new FakeFlasher());
        var last = vm.Reader.Last.ShouldNotBeNull();
        ports.Reader.Silent = true;
        Check(vm);
        Check(vm);
        var sent = ports.Reader.Written.Count;

        var applied = vm.Reader.ApplyParamsAsync(last.Device, last.Params!, [new ParamEdit(ParamField.Protocol, 1)]);
        Until(applied);

        applied.Result.ShouldNotBeNull().Problem.ShouldNotBeNull().Key.ShouldBe("Apply_NotAnswering");
        ports.Reader.Written.Count.ShouldBe(sent);
        (vm.Reader.WhyNotFlash(last.Device, Image())?.Key).ShouldBe("Apply_NotAnswering");
    });

    /// <summary>
    /// An update stopped while it waits for the check's answer sends nothing: Stop and close relies on it.
    /// </summary>
    [Fact]
    public Task An_update_stopped_while_it_waits_for_a_check_sends_nothing() => Run(temp =>
    {
        var flasher = new FakeFlasher();
        var (_, vm, ports) = Connect(temp, flasher: flasher);
        var gate = new TaskCompletionSource();
        ports.Reader.Gate = gate.Task;

        var check = vm.Reader.CheckAsync();
        var flash = vm.Reader.FlashAsync(
            vm.Reader.Last.ShouldNotBeNull().Device, Image(), new Progress<FlashProgress>(), CancellationToken.None);
        var stopping = vm.Reader.StopFlashAsync(TimeSpan.FromSeconds(30));
        Until(flash);
        ports.Reader.Gate = null;
        gate.SetResult();
        Until(Task.WhenAll(check, stopping));

        stopping.Result.ShouldBeTrue();
        (flash.Result?.End).ShouldBe(FlashEnd.Stopped);
        flasher.Sent.ShouldBeEmpty();
        vm.Reader.IsFlashing.ShouldBeFalse();
    });

    /// <summary>
    /// No check while the reader may wait in update mode: it would not answer, and a read would forget it.
    /// </summary>
    [Fact]
    public Task Nothing_is_asked_while_the_reader_may_wait_in_update_mode() => Run(temp =>
    {
        var (_, vm, ports) = Connect(temp, flasher: new FakeFlasher { Fails = true });
        Until(vm.Reader.FlashAsync(
            vm.Reader.Last.ShouldNotBeNull().Device, Image(), new Progress<FlashProgress>(), CancellationToken.None));
        var sent = ports.Reader.Written.Count;

        Check(vm);

        vm.Reader.State.ShouldBe(ReaderState.UpdateMode);
        ports.Reader.Written.Count.ShouldBe(sent);
    });

    private static void Check(MainViewModel vm) => Until(vm.Reader.CheckAsync());

    /// <summary>A firmware file for the default simulated reader, a Matrix-II MF-I.</summary>
    private static RomImage Image() => ReaderServiceTests.Image(ReaderServiceTests.MatrixRom, 9 * 132);

    /// <summary>The traffic log's lines so far: the session still has it open.</summary>
    private static string[] Traffic(TempFolder temp)
    {
        using var file = new FileStream(temp.TrafficFile(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var text = new StreamReader(file);
        return text.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    private static int Versions(SimReader reader) => reader.Commands.Count(c => c == Command.Version);
}
