namespace Gatesmith.App.Tests;

using Avalonia.Controls;
using Gatesmith.App.Controls;
using Gatesmith.App.Localization;
using Gatesmith.App.ViewModels;
using Gatesmith.Protocol;

/// <summary>
/// The Filters page's wait for master mode: a reader that gives its filters only in master mode (models 1, 2, 15 and
/// 16 in protected mode) is read every few seconds while the user shows it its Object card, and the filters show with
/// no click. The wait ends once they come, after its time, on Stop, or when it cannot go on. It only reads.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class FiltersWaitTests(UiSession ui) : UiTest(ui)
{
    private const string ReadOnly = "Gatesmith cannot change this reader's filters.";

    private const string MasterMode = "The reader gives its filters only in master mode. Press Wait for master mode";

    private const string Waiting =
        "Gatesmith waits for master mode: show the reader its Object card. The filters show as soon as they come.";

    private const string WaitedOut = "The filters did not come in 30 seconds. Wait again, and show the reader its";

    private const int Reads = FiltersPageViewModel.WaitSeconds / FiltersPageViewModel.ReadEvery;

    [Fact]
    public Task A_matrix_ii_that_refuses_its_filters_offers_to_wait_for_master_mode() => Run(temp =>
    {
        var (window, _, _) = Connect(temp, new SimReader());
        ShowFilters(window);

        Named<NoticeCard>(window, "MasterMode").Text.ShouldNotBeNull().ShouldStartWith($"{ReadOnly}\n{MasterMode}");
        Notices(window).IsVisible.ShouldBeFalse();
        Named<Button>(window, "Wait").IsEffectivelyVisible.ShouldBeTrue();
        Named<Button>(window, "MasterModeReadAgain").IsEffectivelyVisible.ShouldBeTrue();
        Named<Border>(window, "FiltersNow").IsEffectivelyVisible.ShouldBeFalse();
        Named<Border>(window, "FiltersMissingCard").IsEffectivelyVisible.ShouldBeFalse();
    });

    /// <summary>
    /// Once the reader is in master mode, the next read of the wait gets the filters: a Matrix-II shows them as read, a
    /// Matrix-III NFC its switches, and nothing more is read.
    /// </summary>
    [Theory]
    [InlineData("0F 00 00 01", SimReader.Matrix2Params, "FiltersNow")]
    [InlineData(SimReader.Nfc, SimReader.NfcParams, "Edit")]
    public Task Waiting_reads_every_few_seconds_and_shows_the_filters_once_they_come(
        string identity, string parameters, string shows) => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp, new SimReader(identity, parameters));
        ShowFilters(window);
        var asked = Asked(ports);

        Click(window, Named<Button>(window, "Wait"));
        var card = Named<NoticeCard>(window, "MasterMode");
        card.Text.ShouldBe($"{Waiting} 30 s left.");
        Named<Button>(window, "StopWaiting").IsEffectivelyVisible.ShouldBeTrue();
        Named<Button>(window, "Wait").IsEffectivelyVisible.ShouldBeFalse();
        Tick(vm, FiltersPageViewModel.ReadEvery - 1);
        card.Text.ShouldBe($"{Waiting} 28 s left.");
        Asked(ports).ShouldBe(asked);

        // The user shows the reader its Object card: it gives its filters now.
        ports.Reader.Filters = SimReader.DefaultFilters;
        Tick(vm, 1);

        Asked(ports).ShouldBe(asked + 1);
        vm.FiltersPage.IsWaiting.ShouldBeFalse();
        card.IsEffectivelyVisible.ShouldBeFalse();
        Named<Control>(window, shows).IsEffectivelyVisible.ShouldBeTrue();
        Tick(vm, FiltersPageViewModel.WaitSeconds);
        Asked(ports).ShouldBe(asked + 1);
        ports.Reader.Commands.ShouldNotContain(Command.WriteFilters);
        ports.Reader.Commands.ShouldNotContain(Command.WriteParams);
    });

    [Fact]
    public Task A_wait_without_master_mode_ends_after_its_time_and_says_what_to_try() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp, new SimReader());
        ShowFilters(window);
        var asked = Asked(ports);

        Click(window, Named<Button>(window, "Wait"));
        Tick(vm, FiltersPageViewModel.WaitSeconds);

        Asked(ports).ShouldBe(asked + Reads);
        vm.FiltersPage.IsWaiting.ShouldBeFalse();
        Named<NoticeCard>(window, "MasterMode").Text.ShouldNotBeNull().ShouldStartWith($"{ReadOnly}\n{WaitedOut}");
        Named<Button>(window, "Wait").IsEffectivelyVisible.ShouldBeTrue();
        Tick(vm, FiltersPageViewModel.WaitSeconds);
        Asked(ports).ShouldBe(asked + Reads);

        // Reading again says no more that a wait ran out; waiting again starts afresh.
        Click(window, Named<Button>(window, "MasterModeReadAgain"));
        Named<NoticeCard>(window, "MasterMode").Text.ShouldNotBeNull().ShouldStartWith($"{ReadOnly}\n{MasterMode}");
        Click(window, Named<Button>(window, "Wait"));
        Named<NoticeCard>(window, "MasterMode").Text.ShouldBe($"{Waiting} 30 s left.");
    });

    /// <summary>
    /// A read of the wait that takes longer than a second holds the wait still: no second read starts over it, the
    /// seconds left do not count down meanwhile, and the last read still runs.
    /// </summary>
    [Fact]
    public Task A_slow_read_holds_the_wait_still() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp, new SimReader());
        ShowFilters(window);
        var asked = Asked(ports);
        Click(window, Named<Button>(window, "Wait"));
        var gate = new TaskCompletionSource();
        ports.Reader.Gate = gate.Task;

        // The third second starts a read, which the gate holds; the timer goes on ticking.
        Tick(vm, FiltersPageViewModel.ReadEvery - 1);
        var reading = vm.FiltersPage.WaitTickAsync();
        for (var i = 0; i < FiltersPageViewModel.WaitSeconds; i++)
        {
            Until(vm.FiltersPage.WaitTickAsync());
        }

        var held = Named<NoticeCard>(window, "MasterMode").Text;
        gate.SetResult();
        Until(reading);
        ports.Reader.Gate = null;

        Asked(ports).ShouldBe(asked + 1);
        held.ShouldBe($"{Waiting} 27 s left.");
        Named<NoticeCard>(window, "MasterMode").Text.ShouldBe($"{Waiting} 27 s left.");
        Tick(vm, FiltersPageViewModel.WaitSeconds);
        Asked(ports).ShouldBe(asked + Reads);
        Named<NoticeCard>(window, "MasterMode").Text.ShouldNotBeNull().ShouldStartWith($"{ReadOnly}\n{WaitedOut}");
    });

    /// <summary>The filters that came by another read (the page's refresh) end the wait before its next read.</summary>
    [Fact]
    public Task Filters_that_came_by_another_read_end_the_wait_with_no_read_more() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp, new SimReader());
        ShowFilters(window);
        Click(window, Named<Button>(window, "Wait"));
        Tick(vm, FiltersPageViewModel.ReadEvery - 1);

        ports.Reader.Filters = SimReader.DefaultFilters;
        Until(vm.Reader.ReadAsync());
        var asked = Asked(ports);
        Tick(vm, 1);

        Asked(ports).ShouldBe(asked);
        vm.FiltersPage.IsWaiting.ShouldBeFalse();
        Named<Border>(window, "FiltersNow").IsEffectivelyVisible.ShouldBeTrue();
    });

    /// <summary>
    /// Stop ends the wait, and so does what leaves it nothing to wait for: another page shown, the reader no longer
    /// answering, the connection closed. Nothing more is read, and the page does not say the wait ran out.
    /// </summary>
    [Theory]
    [InlineData("stop")]
    [InlineData("leave")]
    [InlineData("quiet")]
    [InlineData("disconnect")]
    public Task A_wait_ends_on_stop_and_when_it_cannot_go_on(string how) => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp, new SimReader());
        ShowFilters(window);
        Click(window, Named<Button>(window, "Wait"));
        Tick(vm, 1);
        var asked = Asked(ports);

        switch (how)
        {
            case "stop":
                Click(window, Named<Button>(window, "StopWaiting"));
                break;
            case "leave":
                ShowSettings(window);
                break;
            case "quiet":
                ports.Reader.Silent = true;
                Until(vm.Reader.CheckAsync());
                Until(vm.Reader.CheckAsync());
                ports.Reader.Silent = false;
                break;
            default:
                Until(vm.Reader.DisconnectAsync());
                break;
        }

        Tick(vm, FiltersPageViewModel.WaitSeconds);

        vm.FiltersPage.IsWaiting.ShouldBeFalse();
        Asked(ports).ShouldBe(asked);
        if (how is "stop" or "leave")
        {
            ShowFilters(window);
            Named<NoticeCard>(window, "MasterMode").Text.ShouldNotBeNull().ShouldStartWith($"{ReadOnly}\n{MasterMode}");
        }
    });

    [Fact]
    public Task A_reader_that_does_not_answer_cannot_start_a_wait() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp, new SimReader());
        ShowFilters(window);
        ports.Reader.Silent = true;
        Until(vm.Reader.CheckAsync());
        Until(vm.Reader.CheckAsync());

        Named<Button>(window, "Wait").IsEnabled.ShouldBeFalse();
        Until(vm.FiltersPage.WaitCommand.ExecuteAsync(null));
        vm.FiltersPage.IsWaiting.ShouldBeFalse();
    });

    /// <summary>
    /// The card fits a small phone and a desktop window in every language and both themes: offering the wait, waiting,
    /// and after a wait that ran out.
    /// </summary>
    [Fact]
    public Task The_card_fits_a_phone_and_a_desktop_in_every_language() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp, new SimReader());
        ShowFilters(window);
        var wrong = new List<string>();
        foreach (var width in new[] { 360, 1180 })
        {
            Resize(window, width);
            foreach (var language in EachLanguage(window, vm))
            {
                // The language is picked on Preferences.
                vm.Show(vm.FiltersNav);
                Dispatch();
                foreach (var state in new[] { "offer", "waiting", "waitedOut" })
                {
                    // Stopped, and read again, so that the card offers the wait afresh.
                    Until(vm.FiltersPage.StopWaitCommand.ExecuteAsync(null));
                    Until(vm.Reader.ReadAsync());
                    if (state != "offer")
                    {
                        Until(vm.FiltersPage.WaitCommand.ExecuteAsync(null));
                        Tick(vm, state == "waiting" ? 1 : FiltersPageViewModel.WaitSeconds);
                    }

                    var card = Named<NoticeCard>(window, "MasterMode");
                    card.IsEffectivelyVisible.ShouldBeTrue();
                    var l = Localizer.Instance;
                    card.Text.ShouldBe(
                        state == "waiting" ? l.Format("Filters_Waiting", 29)
                        : $"{l["Filters_ReadOnly"]}\n"
                            + (state == "waitedOut" ? l.Format("Filters_WaitedOut", 30) : l["Filters_MasterMode"]));
                    foreach (var theme in EachTheme(window, vm))
                    {
                        Snapshot(window, $"{theme}-{language}-{width}-MasterMode-{state}");
                    }

                    wrong.AddRange(Misfits(window).Select(t => $"{width} {language} {state}: {t}"));
                }
            }
        }

        wrong.ShouldBeEmpty(string.Join("\n", wrong));
    });

    /// <summary>How many times the reader was asked for its filters.</summary>
    private static int Asked(FakeReaderPorts ports) => ports.Reader.Commands.Count(c => c == Command.ReadFilters);

    /// <summary>Moves the wait on <paramref name="seconds"/> seconds, as the app's timer does.</summary>
    private static void Tick(MainViewModel vm, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            Until(vm.FiltersPage.WaitTickAsync());
        }
    }
}
