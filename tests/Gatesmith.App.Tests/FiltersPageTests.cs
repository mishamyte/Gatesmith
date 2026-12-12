namespace Gatesmith.App.Tests;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Gatesmith.App.Controls;
using Gatesmith.App.ViewModels;
using Gatesmith.Protocol;

/// <summary>
/// The filters page in a headless window with simulated readers: switches one by one on a Matrix3-NFC, reviewed and
/// sent once; automatic setup on a CP-Z-2, sent once per Start; and the filters as read where neither is possible.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class FiltersPageTests(UiSession ui) : UiTest(ui)
{
    /// <summary>The default block with Counter on (0x10 bit 0x01), as automatic setup might leave it.</summary>
    private const string CounterOn =
        "AA 55 00 00 10 00 00 00 02 00 00 00 00 00 00 00 31 35 00 00 00 00 00 00 00 00 00 00 00 00 00 00";

    [Fact]
    public Task Without_a_reader_it_leads_to_the_reader_page() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowFilters(window);

        Assert.True(Named<NoticeCard>(window, "NotConnected").IsEffectivelyVisible);
        Click(window, Named<Button>(window, "GoToReader"));

        Assert.Same(vm.ReaderNav.Page, vm.Current);
    });

    [Fact]
    public Task A_matrix_ii_shows_its_filters_as_read_and_why_they_cannot_change() => Run(temp =>
    {
        var (window, _, _) = Connect(temp, new SimReader { Filters = SimReader.DefaultFilters });
        ShowFilters(window);

        Assert.Contains(
            "Gatesmith cannot change this reader's filters.", Texts(Named<NoticeCard>(window, "FiltersNote")));
        var on = Texts(Named<ItemsControl>(window, "On"));
        Assert.Contains("Filter 1", on);
        Assert.Contains("MF3", on);
        Assert.DoesNotContain("Zero", on);
        var off = Texts(Named<ItemsControl>(window, "Off"));
        Assert.Contains("Zero", off);
        Assert.DoesNotContain("MF3", off);
        Assert.Equal(FilterFields.All.Length, on.Count + off.Count);
        Assert.False(Named<StackPanel>(window, "Edit").IsEffectivelyVisible);
        Assert.False(Named<Border>(window, "AutoCard").IsEffectivelyVisible);
    });

    [Fact]
    public Task A_desktop_reader_makes_a_parameters_card_reviewed_then_sent_once() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, new SimReader(SimReader.Z2));
        ShowFilters(window);
        var rows = Named<ItemsControl>(window, "CardRows");

        Assert.True(Named<StackPanel>(window, "CardEdit").IsEffectivelyVisible);
        Assert.False(Named<NoticeCard>(window, "FiltersNote").IsEffectivelyVisible);
        Assert.False(Named<StackPanel>(window, "Edit").IsEffectivelyVisible);
        Assert.False(Named<Border>(window, "AutoCard").IsEffectivelyVisible);
        Assert.Equal(FilterFields.OnCard.Length, rows.GetVisualDescendants().OfType<ToggleSwitch>().Count());
        Assert.True(Toggle(rows, "OTP 1").IsChecked);
        Assert.False(CardBar(window, "Discard").IsEffectivelyEnabled);
        Assert.Contains("Every filter at its factory setting.", Texts(Named<PendingBar>(window, "CardPending")));
        Snapshot(window, "Light-English-filters-card");

        Toggle(rows, "OTP 1").IsChecked = false;
        Toggle(rows, "MF3").IsChecked = false;
        Dispatch();
        Assert.Contains("factory: On", Texts(rows));
        Assert.Contains("Not at the factory setting: OTP 1, MF3.", Texts(Named<PendingBar>(window, "CardPending")));
        Click(window, CardBar(window, "Review"));

        var review = Named<ReviewCard>(window, "CardReviewCard");
        Assert.True(review.IsEffectivelyVisible);
        Assert.Equal(["OTP 1", "On", "Off", "MF3", "On", "Off"], Texts(Named<ItemsControl>(window, "CardChanges")));
        Assert.DoesNotContain(Command.Z2FilterCode, ports.Reader!.Commands);
        Snapshot(window, "Light-English-filters-card-review");

        Click(window, Named<Button>(review, "Apply"));

        Assert.Equal("01 04 11 08 0D 13 19 17", ports.Reader.Codes);
        Assert.Equal("The Z-2 is ready to write the card: its light turns yellow.", Said(window, "CardHeadline"));
        Assert.True(Named<ItemsControl>(window, "CardNext").IsEffectivelyVisible);
        Snapshot(window, "Light-English-filters-card-result");

        Click(window, Named<Button>(window, "CardDone"));
        Assert.False(Toggle(rows, "OTP 1").IsChecked);
        ShowHistory(window);
        Assert.Contains("Parameters card", Texts(window));
    });

    [Fact]
    public Task On_a_parameters_card_OTP_2_off_turns_OTP_2_Plus_off_and_locks_it() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, new SimReader(SimReader.Z2));
        ShowFilters(window);
        var rows = Named<ItemsControl>(window, "CardRows");

        Toggle(rows, "OTP 2").IsChecked = false;
        Dispatch();

        Assert.False(Toggle(rows, "OTP 2 Plus").IsChecked);
        Assert.False(Toggle(rows, "OTP 2 Plus").IsEffectivelyEnabled);
        Click(window, CardBar(window, "Review"));
        Assert.Equal(
            ["OTP 2", "On", "Off", "OTP 2 Plus", "On", "Off"], Texts(Named<ItemsControl>(window, "CardChanges")));

        SendCard(window);

        // OTP 2 Plus goes as the original sends it: a reader keeps it off without OTP 2 (hardware).
        Assert.Equal("01 05 08 0D 13 19 17", ports.Reader!.Codes);
        Click(window, Named<Button>(window, "CardDone"));
        Toggle(rows, "OTP 2").IsChecked = true;
        Dispatch();
        Assert.True(Toggle(rows, "OTP 2 Plus").IsChecked);
        Assert.True(Toggle(rows, "OTP 2 Plus").IsEffectivelyEnabled);

        // OTP 2 Plus off first, then OTP 2 off: the same review, so the same codes.
        Toggle(rows, "OTP 2 Plus").IsChecked = false;
        Toggle(rows, "OTP 2").IsChecked = false;
        Dispatch();
        ports.Reader.Written.Clear();
        Click(window, CardBar(window, "Review"));
        SendCard(window);
        Assert.Equal("01 05 08 0D 13 19 17", ports.Reader.Codes);
    });

    [Fact]
    public Task A_Z2_that_takes_only_part_of_the_card_says_to_send_it_again() => Run(temp =>
    {
        var codes = 0;
        var sim = new SimReader(SimReader.Z2)
        {
            AfterWrite = s => s.CardStatus = ++codes == 2 ? (byte)0x02 : s.CardStatus,
        };
        var (window, _, _) = Connect(temp, sim);
        ShowFilters(window);

        Click(window, CardBar(window, "Review"));
        SendCard(window);

        Assert.Equal("01 08 0D", sim.Codes);
        Assert.StartsWith("The Z-2 accepted some codes, then refused one", Said(window, "CardHeadline"));
        Assert.False(Named<ItemsControl>(window, "CardNext").IsEffectivelyVisible);
        Assert.Empty(Marks(window, "CardHeadline"));
    });

    [Fact]
    public Task A_Z2_that_refuses_the_first_code_says_no_more_was_sent() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, new SimReader(SimReader.Z2) { CardStatus = 0x02 });
        ShowFilters(window);

        Click(window, CardBar(window, "Review"));
        SendCard(window);

        Assert.Equal("01", ports.Reader!.Codes);
        Assert.Equal("The Z-2 refused the card's first code, so Gatesmith sent no more.", Said(window, "CardHeadline"));
        Assert.False(Named<ItemsControl>(window, "CardNext").IsEffectivelyVisible);
    });

    [Fact]
    public Task A_Z2_that_stops_answering_keeps_its_result_on_show_though_the_read_after_it_failed() => Run(temp =>
    {
        var codes = 0;
        var sim = new SimReader(SimReader.Z2) { AfterWrite = s => s.Silent |= ++codes == 2 };
        var (window, vm, _) = Connect(temp, sim);
        ShowFilters(window);

        Click(window, CardBar(window, "Review"));
        SendCard(window);

        Assert.Equal("01 08 0D", sim.Codes);
        Assert.True(vm.Reader.IsStale);
        Assert.True(Named<Border>(window, "CardResult").IsEffectivelyVisible);
        Assert.StartsWith("The Z-2's answer was lost", Said(window, "CardHeadline"));
        Assert.False(Named<TextBlock>(window, "CardProblem").IsEffectivelyVisible);
    });

    [Fact]
    public Task Another_reader_read_drops_the_card_review_and_the_same_Z2_read_again_keeps_the_result() => Run(temp =>
    {
        var sim = new SimReader(SimReader.Z2);
        var (window, _, _) = Connect(temp, sim);
        ShowFilters(window);
        var rows = Named<ItemsControl>(window, "CardRows");
        Toggle(rows, "MF3").IsChecked = false;
        Dispatch();
        Click(window, CardBar(window, "Review"));

        sim.Identity = "05 06 00 0B";
        Click(window, Named<Button>(window, "PART_Refresh"));

        Assert.False(Named<ReviewCard>(window, "CardReviewCard").IsEffectivelyVisible);
        Assert.False(Toggle(rows, "MF3").IsChecked);
        Assert.Equal(string.Empty, sim.Codes);

        sim.Identity = SimReader.Z2;
        Click(window, Named<Button>(window, "PART_Refresh"));
        Click(window, CardBar(window, "Review"));
        SendCard(window);
        Click(window, Named<Button>(window, "PART_Refresh"));

        Assert.True(Named<Border>(window, "CardResult").IsEffectivelyVisible);
        Assert.True(Named<ItemsControl>(window, "CardNext").IsEffectivelyVisible);
    });

    [Fact]
    public Task A_Z2_that_has_not_seen_its_Object_card_says_so_and_takes_no_more_codes() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, new SimReader(SimReader.Z2) { CardStatus = 0x20 });
        ShowFilters(window);

        Click(window, CardBar(window, "Review"));
        Assert.Contains("Every filter at its factory setting.", Texts(Named<ReviewCard>(window, "CardReviewCard")));
        Assert.Empty(Named<ItemsControl>(window, "CardChanges").Items);
        SendCard(window);

        Assert.Equal("01", ports.Reader!.Codes);
        Assert.StartsWith("The Z-2 has not seen the Object card", Said(window, "CardHeadline"));
        Assert.False(Named<ItemsControl>(window, "CardNext").IsEffectivelyVisible);
        Assert.Empty(Marks(window, "CardHeadline"));
    });

    [Fact]
    public Task Switches_not_read_cannot_be_edited() => Run(temp =>
    {
        var (window, _, _) = Connect(temp, new SimReader(SimReader.Nfc, SimReader.NfcParams));
        ShowFilters(window);

        Assert.Contains(
            "The filters were not read: the reader gives them only in protected mode. Read it again once it is in "
            + "protected mode.",
            Texts(Named<NoticeCard>(window, "FiltersNote")));
        Assert.False(Named<StackPanel>(window, "Edit").IsEffectivelyVisible);
    });

    [Fact]
    public Task A_switch_change_is_reviewed_then_sent_once_and_read_back() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, SimReader.NfcWithFilters());
        ShowFilters(window);
        Snapshot(window, "Light-English-filters-edit");

        Toggle(window, "Counter").IsChecked = true;
        Dispatch();
        Assert.Contains("was Off", Texts(Named<ItemsControl>(window, "Rows")));
        Click(window, Named<Button>(window, "Review"));

        Assert.True(Named<ReviewCard>(window, "ReviewCard").IsEffectivelyVisible);
        Assert.Equal(["Counter", "Off", "On"], Texts(Named<ItemsControl>(window, "Changes")));
        Assert.DoesNotContain((byte)0x2C, ports.Reader!.Commands);
        Snapshot(window, "Light-English-filters-review");

        Click(window, Named<Button>(window, "Apply"));

        Assert.Equal("The reader holds the new filters.", Said(window, "Headline"));
        Assert.Single(ports.Reader.Commands, c => c == 0x2C);
        Assert.Equal(0x31, Hex.Parse(ports.Reader.Filters!)[0x10]);
        Click(window, Named<Button>(window, "Done"));
        Assert.True(Toggle(window, "Counter").IsChecked);
        Assert.False(Named<Button>(window, "Discard").IsEnabled);
    });

    [Fact]
    public Task Filter_2_turns_off_what_it_excludes_and_offers_its_exception() => Run(temp =>
    {
        var (window, _, _) = Connect(temp, SimReader.NfcWithFilters());
        ShowFilters(window);
        Assert.False(Toggle(window, "Filter 2 exception").IsEffectivelyEnabled);
        Assert.False(Toggle(window, "Counter: create").IsEffectivelyEnabled);

        Click(window, Radio(window, "Filter 2"));

        Assert.True(Toggle(window, "Filter 2 exception").IsEffectivelyEnabled);
        Assert.False(Toggle(window, "Zero").IsEffectivelyEnabled);
        Assert.False(Toggle(window, "OTP 2 Plus").IsEffectivelyEnabled);
        Assert.True(Toggle(window, "SMK").IsEffectivelyEnabled);
        Assert.True(Named<Button>(window, "Review").IsEnabled);

        Click(window, Radio(window, "Filter 1"));

        Assert.True(Toggle(window, "Zero").IsEffectivelyEnabled);
        Assert.False(Named<Button>(window, "Review").IsEnabled);
    });

    [Fact]
    public Task Edits_are_dropped_when_another_reader_is_read() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, SimReader.NfcWithFilters());
        ShowFilters(window);
        Toggle(window, "Counter").IsChecked = true;
        Dispatch();

        ports.Reader!.Identity = "01 00 02 0F";
        ShowReader(window);
        Click(window, Named<Button>(window, "ReadAgain"));
        ShowFilters(window);

        Assert.False(Toggle(window, "Counter").IsChecked);
        Assert.False(Named<Button>(window, "Review").IsEnabled);
    });

    /// <summary>
    /// A CP-Z-2 whose firmware refuses its filters (1.6.5 does, to every read in protected mode) is pointed at newer
    /// firmware when this app can install it, never told to read again; one whose reply cannot be used is told to read
    /// again. Automatic setup is offered either way, and says that what it changes may not show.
    /// </summary>
    [Theory]
    [InlineData(null, true, "This reader's firmware does not give its filters", true, false)]
    [InlineData(null, false, "This reader's firmware does not give its filters", false, false)]
    [InlineData("AA 55 01", true, "The reader did not give its filters this time", false, true)]
    public Task A_CP_Z_2_that_gives_no_filters_says_why_and_still_offers_automatic_setup(
        string? filters, bool canFlash, string says, bool offersFirmware, bool offersReadAgain) => Run(temp =>
    {
        var (window, _, ports) = Connect(
            temp, new SimReader(SimReader.Cpz2) { Filters = filters }, flasher: canFlash ? new FakeFlasher() : null);
        ShowFilters(window);

        Assert.True(Named<Border>(window, "FiltersMissingCard").IsEffectivelyVisible);
        Assert.StartsWith(says, Named<TextBlock>(window, "FiltersMissing").Text);
        Assert.Equal(offersFirmware, Named<Button>(window, "ToFirmware").IsEffectivelyVisible);
        Assert.Equal(offersReadAgain, Named<Button>(window, "MissingReadAgain").IsEffectivelyVisible);
        Assert.False(Named<Border>(window, "FiltersNow").IsEffectivelyVisible);
        Assert.True(Named<Border>(window, "AutoCard").IsEffectivelyVisible);
        Assert.Contains("may not show", Named<TextBlock>(window, "AutoIntro").Text);
        Assert.Equal(
            "This cannot be undone on this reader. History records that it was sent.",
            Named<TextBlock>(window, "AutoWarning").Text);
        Assert.Single(ports.Reader!.Commands, c => c == 0x2B);
    });

    [Fact]
    public Task Update_firmware_opens_the_firmware_page() => Run(temp =>
    {
        var (window, vm, _) =
            Connect(temp, new SimReader(SimReader.Cpz2) { Filters = null }, flasher: new FakeFlasher());
        ShowFilters(window);

        Click(window, Named<Button>(window, "ToFirmware"));

        Assert.Same(vm.FirmwareNav.Page, vm.Current);
    });

    /// <summary>Reading again after a broken reply shows the filters once they come, and the card goes.</summary>
    [Fact]
    public Task Read_again_shows_the_filters_once_they_come() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, new SimReader(SimReader.Cpz2) { Filters = "AA 55 01" });
        ShowFilters(window);

        ports.Reader!.Filters = SimReader.DefaultFilters;
        Click(window, Named<Button>(window, "MissingReadAgain"));

        Assert.Equal(2, ports.Reader.Commands.Count(c => c == 0x2B));
        Assert.False(Named<Border>(window, "FiltersMissingCard").IsEffectivelyVisible);
        Assert.True(Named<Border>(window, "FiltersNow").IsEffectivelyVisible);
    });

    /// <summary>
    /// The page for a CP-Z-2 on firmware 1.6.5, which refuses its filters (SPEC §8 row 23), at the desktop's and a
    /// phone's width in every language: its snapshots are where a revisit of this page starts.
    /// </summary>
    [Fact]
    public Task A_CP_Z_2_on_firmware_1_6_5_shows_why_its_filters_are_missing_everywhere() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp, new SimReader("05 06 01 04"));
        foreach (var language in EachLanguage(window, vm))
        {
            foreach (var (size, width) in new[] { ("desktop", 1180.0), ("phone", 400.0) })
            {
                Resize(window, width);
                ShowFilters(window);
                Snapshot(window, $"Filters-refused-{language}-{size}");

                Assert.Contains("1.6.13", Named<TextBlock>(window, "FiltersMissing").Text);
                Assert.True(Named<Border>(window, "AutoCard").IsEffectivelyVisible);
            }
        }
    });

    /// <summary>Out of protected mode the CP-Z-2 is not asked for its filters: those read before go.</summary>
    [Fact]
    public Task Filters_read_before_go_when_the_reader_leaves_protected_mode() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, SimReader.Cpz2AutoSetting(CounterOn));
        ShowFilters(window);
        Assert.True(Named<Border>(window, "FiltersNow").IsEffectivelyVisible);

        ports.Reader!.Store("00 00 00 00 A7");
        Click(window, Named<Button>(window, "PART_Refresh"));

        Assert.False(Named<Border>(window, "FiltersNow").IsEffectivelyVisible);
        Assert.Null(Named<TextBlock>(window, "FiltersMissing").Text);
        Assert.Single(ports.Reader.Commands, c => c == 0x2B);
    });

    /// <summary>A parameters card changes the filters without the app: the header's icon reads them again.</summary>
    [Fact]
    public Task The_refresh_icon_shows_filters_changed_on_the_reader() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp, SimReader.Cpz2AutoSetting(CounterOn));
        ShowFilters(window);
        Assert.DoesNotContain("Counter", Texts(Named<ItemsControl>(window, "On")));

        ports.Reader!.Filters = CounterOn;
        Click(window, Named<Button>(window, "PART_Refresh"));

        Assert.Contains("Counter", Texts(Named<ItemsControl>(window, "On")));
        Assert.Equal(2, vm.Reader.Reads);
        Assert.DoesNotContain(ports.Reader.Commands, c => c is 0x2C or 0x2D);
    });

    [Fact]
    public Task Automatic_setup_runs_once_per_start_and_shows_what_it_changed() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, SimReader.Cpz2AutoSetting(CounterOn));
        ShowFilters(window);
        Assert.True(Named<Border>(window, "FiltersNow").IsEffectivelyVisible);
        Assert.True(Named<TextBlock>(window, "FiltersUnsure").IsEffectivelyVisible);
        Assert.StartsWith("To switch these filters one by one", Named<TextBlock>(window, "ParamsCard").Text);
        Assert.False(Named<StackPanel>(window, "Edit").IsEffectivelyVisible);
        Assert.False(Named<Border>(window, "ResultCard").IsEffectivelyVisible);
        Snapshot(window, "Light-English-filters-auto");

        Click(window, Named<Button>(window, "Start"));

        Assert.Equal("Done: the reader accepted automatic setup.", Said(window, "Headline"));
        Assert.Equal(["Counter", "Off", "On"], Texts(Named<ItemsControl>(window, "AutoChanges")));
        Assert.Contains(
            "On this reader model, Gatesmith cannot yet confirm what every filter means.",
            Texts(Named<Border>(window, "ResultCard")));
        Assert.Single(ports.Reader!.Commands, c => c == 0x2C);
        Assert.False(Named<Button>(window, "Start").IsEffectivelyVisible);
        Snapshot(window, "Light-English-filters-auto-done");

        // A second Enter, as a key held down, sends nothing: Done comes first.
        Press(window, Key.Enter, PhysicalKey.Enter);
        Assert.Single(ports.Reader.Commands, c => c == 0x2C);
        Click(window, Named<Button>(window, "Done"));
        Assert.True(Named<Button>(window, "Start").IsEffectivelyEnabled);
        Assert.False(Named<Border>(window, "ResultCard").IsEffectivelyVisible);
    });

    [Fact]
    public Task Automatic_setup_left_unconfirmed_is_sent_once_and_claims_nothing() => Run(temp =>
    {
        var reader = SimReader.Cpz2AutoSetting(CounterOn);
        reader.GarbleFilterWrites = true;
        var (window, vm, _) = Connect(temp, reader);
        ShowFilters(window);

        Click(window, Named<Button>(window, "Start"));

        Assert.Equal("The reader did not confirm the change.", Said(window, "Headline"));
        Assert.False(Named<ItemsControl>(window, "AutoChanges").IsEffectivelyVisible);
        Assert.Null(((FiltersPageViewModel)vm.FiltersNav.Page).AutoEffect);
        Press(window, Key.Enter, PhysicalKey.Enter);
        Assert.Single(reader.Commands, c => c == 0x2C);
    });

    [Fact]
    public Task A_switch_change_left_unconfirmed_says_so_and_is_not_sent_again() => Run(temp =>
    {
        var reader = SimReader.NfcWithFilters();
        reader.GarbleFilterWrites = true;
        var (window, _, _) = Connect(temp, reader);
        ShowFilters(window);
        Toggle(window, "Counter").IsChecked = true;
        Dispatch();
        Click(window, Named<Button>(window, "Review"));

        Click(window, Named<Button>(window, "Apply"));

        Assert.Equal("The reader did not confirm the change.", Said(window, "Headline"));
        Assert.Single(reader.Commands, c => c == 0x2C);
        Click(window, Named<Button>(window, "Done"));
        Assert.False(Named<Button>(window, "Review").IsEnabled);
        Assert.Equal(
            (Hex.Parse(reader.Filters!)[0x10] & 0x01) != 0, Toggle(window, "Counter").IsChecked);
    });

    [Fact]
    public Task Automatic_setup_cannot_start_twice_while_it_runs() => Run(temp =>
    {
        var reader = SimReader.Cpz2AutoSetting(CounterOn);
        var (window, _, _) = Connect(temp, reader);
        ShowFilters(window);
        var gate = new TaskCompletionSource();
        reader.Gate = gate.Task;

        Click(window, Named<Button>(window, "Start"));
        Dispatch();
        Assert.False(Named<Button>(window, "Start").IsEffectivelyEnabled);
        Press(window, Key.Enter, PhysicalKey.Enter);
        Click(window, Named<Button>(window, "Start"));
        gate.SetResult();
        Dispatch();

        Assert.Single(reader.Commands, c => c == 0x2C);
        Assert.Equal("Done: the reader accepted automatic setup.", Said(window, "Headline"));
    });

    [Fact]
    public Task Automatic_setup_that_changes_no_switch_says_so_and_shows_bytes_only_when_asked() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp, SimReader.Cpz2AutoSetting(SimReader.AutoSetFilters));
        ShowFilters(window);

        Press(window, Key.Enter, PhysicalKey.Enter);

        Assert.StartsWith("No filter shown here changed", Named<TextBlock>(window, "AutoEffect").Text);
        Assert.False(Named<SelectableTextBlock>(window, "AutoBytes").IsVisible);

        vm.Preferences.SetTechnical(true);
        Dispatch();

        Assert.Equal("Bytes changed: 0x11 35 → 75", Named<SelectableTextBlock>(window, "AutoBytes").Text);
    });

    [Fact]
    public Task Automatic_setup_that_changes_nothing_says_so() => Run(temp =>
    {
        var (window, _, _) = Connect(temp, SimReader.Cpz2AutoSetting(SimReader.DefaultFilters));
        ShowFilters(window);

        Press(window, Key.Enter, PhysicalKey.Enter);

        Assert.Equal("Nothing in the reader's filters changed.", Named<TextBlock>(window, "AutoEffect").Text);
    });

    [Fact]
    public Task Automatic_setup_the_reader_refuses_says_to_try_master_mode_again() => Run(temp =>
    {
        var reader = SimReader.Cpz2AutoSetting(SimReader.AutoSetFilters);
        reader.FilterWriteStatus = 0x02;
        var (window, _, _) = Connect(temp, reader);
        ShowFilters(window);

        Click(window, Named<Button>(window, "Start"));

        Assert.StartsWith("The reader did not accept it", Said(window, "Headline"));
        Assert.Single(reader.Commands, c => c == 0x2C);
        Assert.Equal(SimReader.DefaultFilters, reader.Filters);
        Click(window, Named<Button>(window, "Done"));
        Assert.True(Named<Button>(window, "Start").IsEffectivelyEnabled);
    });

    /// <summary>A button of the parameters card's bar: Review, or Discard (factory settings).</summary>
    internal static Button CardBar(Window window, string name) =>
        Named<Button>(Named<PendingBar>(window, "CardPending"), name);

    /// <summary>Sends the parameters card under review.</summary>
    internal static void SendCard(Window window) =>
        Click(window, Named<Button>(Named<ReviewCard>(window, "CardReviewCard"), "Apply"));
}
