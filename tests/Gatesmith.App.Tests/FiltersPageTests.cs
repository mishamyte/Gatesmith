namespace Gatesmith.App.Tests;

using Avalonia;
using Avalonia.Automation;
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

    private const string ReadOnly = "Gatesmith cannot change this reader's filters.";

    private const string NotRead = "The filters were not read: Gatesmith asks for them only when the reader is in";

    private const string Unreadable = "The reader answered, but Gatesmith could not find the filters";

    /// <summary>The default block with its AA 55 header zeroed: 32 bytes, not decoded (B §2.1).</summary>
    private const string Headerless = "00 00 " + SimReader.DefaultFiltersBody;

    [Fact]
    public Task Without_a_reader_it_leads_to_the_reader_page() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowFilters(window);

        Named<NoticeCard>(window, "NotConnected").IsEffectivelyVisible.ShouldBeTrue();
        Click(window, Named<Button>(window, "GoToReader"));

        vm.Current.ShouldBeSameAs(vm.ReaderNav.Page);
    });

    [Fact]
    public Task A_matrix_ii_shows_its_filters_as_read_and_why_they_cannot_change() => Run(temp =>
    {
        var (window, _, _) = Connect(temp, new SimReader { Filters = SimReader.DefaultFilters });
        ShowFilters(window);

        Named<NoticeCard>(window, "ReadNote").Text.ShouldBe(ReadOnly);
        var on = Texts(Named<ItemsControl>(window, "On"));
        on.ShouldContain("Filter 1");
        on.ShouldContain("MF3");
        on.ShouldNotContain("Zero");
        var off = Texts(Named<ItemsControl>(window, "Off"));
        off.ShouldContain("Zero");
        off.ShouldNotContain("MF3");
        (on.Count + off.Count).ShouldBe(FilterFields.All.Length);
        Named<StackPanel>(window, "Edit").IsEffectivelyVisible.ShouldBeFalse();
        Named<Border>(window, "AutoCard").IsEffectivelyVisible.ShouldBeFalse();
    });

    /// <summary>
    /// A Matrix-II whose filters do not show says why under the note that Gatesmith cannot change them: settings
    /// refused say so, out of protected mode they are not asked for, and a reply too short to hold them asks to read
    /// again. A refusal asks for master mode (<see cref="FiltersWaitTests"/>).
    /// </summary>
    [Theory]
    [InlineData(SimReader.Matrix2Params, null, (byte)0x02, "The reader refused to give its settings.")]
    [InlineData(SimReader.Matrix2ParamsUnprotected, null, (byte)0x55, NotRead)]
    [InlineData(SimReader.Matrix2Params, "AA 55 01", (byte)0x55, Unreadable)]
    public Task A_matrix_ii_without_its_filters_says_why(
        string parameters, string? filters, byte status, string says) => Run(temp =>
    {
        var sim = new SimReader(parameters: parameters) { Filters = filters, ReadStatus = status };
        var (window, _, _) = Connect(temp, sim);
        ShowFilters(window);

        Named<NoticeCard>(window, "ReadNote").Text.ShouldStartWith($"{ReadOnly}\n{says}");
        Named<Border>(window, "FiltersNow").IsEffectivelyVisible.ShouldBeFalse();
        Named<Border>(window, "FiltersMissingCard").IsEffectivelyVisible.ShouldBeFalse();
    });

    /// <summary>A read-only reader whose filters are never asked for says only that they cannot change.</summary>
    [Theory]
    [InlineData("0F 00 00 00")]
    [InlineData("0F 00 00 06")]
    [InlineData("0F 00 00 07")]
    public Task A_reader_never_asked_for_its_filters_says_only_that_they_cannot_change(string identity) =>
        Run(temp =>
        {
            var (window, _, ports) = Connect(temp, new SimReader(identity) { Filters = SimReader.DefaultFilters });
            ShowFilters(window);

            Named<NoticeCard>(window, "ReadNote").Text.ShouldBe(ReadOnly);
            ports.Reader!.Commands.ShouldNotContain(Command.ReadFilters);
        });

    [Fact]
    public Task A_desktop_reader_makes_a_parameters_card_reviewed_then_sent_once() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, new SimReader(SimReader.Z2));
        ShowFilters(window);
        var rows = Named<ItemsControl>(window, "CardRows");

        Named<StackPanel>(window, "CardEdit").IsEffectivelyVisible.ShouldBeTrue();
        Notices(window).IsVisible.ShouldBeFalse();
        Named<StackPanel>(window, "Edit").IsEffectivelyVisible.ShouldBeFalse();
        Named<Border>(window, "AutoCard").IsEffectivelyVisible.ShouldBeFalse();
        rows.GetVisualDescendants().OfType<ToggleSwitch>().Count().ShouldBe(FilterFields.OnCard.Length);
        Toggle(rows, "OTP 1").IsChecked.ShouldBe(true);
        CardBar(window, "Discard").IsVisible.ShouldBeFalse();
        Texts(Named<PendingBar>(window, "CardPending")).ShouldContain("Every filter at its factory setting.");
        Snapshot(window, "Light-English-filters-card");

        Toggle(rows, "OTP 1").IsChecked = false;
        Toggle(rows, "MF3").IsChecked = false;
        Dispatch();
        Texts(rows).ShouldContain("factory: On");
        Texts(Named<PendingBar>(window, "CardPending")).ShouldContain("Not at the factory setting: OTP 1, MF3.");
        Click(window, CardBar(window, "Review"));

        var review = Named<ReviewCard>(window, "CardReviewCard");
        review.IsEffectivelyVisible.ShouldBeTrue();
        Rows(window, "CardChanges").ShouldBe(["OTP 1", "On", "Off", "MF3", "On", "Off"]);
        Texts(Named<ChangeList>(window, "CardChanges")).ShouldContain("Not at the factory setting:");
        ports.Reader!.Commands.ShouldNotContain(Command.Z2FilterCode);
        Snapshot(window, "Light-English-filters-card-review");

        Click(window, Named<Button>(review, "Apply"));

        ports.Reader.Codes.ShouldBe("01 04 11 08 0D 13 19 17");
        Said(window, "CardHeadline").ShouldBe("The Z-2 is ready to write the card: its light turns yellow.");
        Named<ItemsControl>(window, "CardNext").IsEffectivelyVisible.ShouldBeTrue();
        Snapshot(window, "Light-English-filters-card-result");

        Click(window, Named<Button>(window, "CardDone"));
        Toggle(rows, "OTP 1").IsChecked.ShouldBe(false);
        ShowHistory(window);
        Texts(window).ShouldContain("Parameters card");
    });

    [Fact]
    public Task On_a_parameters_card_OTP_2_off_turns_OTP_2_Plus_off_and_locks_it() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, new SimReader(SimReader.Z2));
        ShowFilters(window);
        var rows = Named<ItemsControl>(window, "CardRows");

        Toggle(rows, "OTP 2").IsChecked = false;
        Dispatch();

        Toggle(rows, "OTP 2 Plus").IsChecked.ShouldBe(false);
        Toggle(rows, "OTP 2 Plus").IsEffectivelyEnabled.ShouldBeFalse();
        Click(window, CardBar(window, "Review"));
        Rows(window, "CardChanges").ShouldBe(["OTP 2", "On", "Off", "OTP 2 Plus", "On", "Off"]);

        SendCard(window);

        // OTP 2 Plus goes as the original sends it: a reader keeps it off without OTP 2 (hardware).
        ports.Reader!.Codes.ShouldBe("01 05 08 0D 13 19 17");
        Click(window, Named<Button>(window, "CardDone"));
        Toggle(rows, "OTP 2").IsChecked = true;
        Dispatch();
        Toggle(rows, "OTP 2 Plus").IsChecked.ShouldBe(true);
        Toggle(rows, "OTP 2 Plus").IsEffectivelyEnabled.ShouldBeTrue();

        // OTP 2 Plus off first, then OTP 2 off: the same review, so the same codes.
        Toggle(rows, "OTP 2 Plus").IsChecked = false;
        Toggle(rows, "OTP 2").IsChecked = false;
        Dispatch();
        ports.Reader.Written.Clear();
        Click(window, CardBar(window, "Review"));
        SendCard(window);
        ports.Reader.Codes.ShouldBe("01 05 08 0D 13 19 17");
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

        sim.Codes.ShouldBe("01 08 0D");
        Said(window, "CardHeadline").ShouldStartWith("The Z-2 accepted some codes, then refused one");
        Named<ItemsControl>(window, "CardNext").IsEffectivelyVisible.ShouldBeFalse();
        Marks(window, "CardHeadline").ShouldBeEmpty();
    });

    [Fact]
    public Task A_Z2_that_refuses_the_first_code_says_no_more_was_sent() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, new SimReader(SimReader.Z2) { CardStatus = 0x02 });
        ShowFilters(window);

        Click(window, CardBar(window, "Review"));
        SendCard(window);

        ports.Reader!.Codes.ShouldBe("01");
        Said(window, "CardHeadline").ShouldBe("The Z-2 refused the card's first code, so Gatesmith sent no more.");
        Named<ItemsControl>(window, "CardNext").IsEffectivelyVisible.ShouldBeFalse();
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

        sim.Codes.ShouldBe("01 08 0D");
        vm.Reader.IsStale.ShouldBeTrue();
        Named<Border>(window, "CardResult").IsEffectivelyVisible.ShouldBeTrue();
        Said(window, "CardHeadline").ShouldStartWith("The Z-2's answer was lost");
        Named<TextBlock>(window, "CardProblem").IsEffectivelyVisible.ShouldBeFalse();
    });

    [Fact]
    public Task A_Z2_unplugged_mid_card_keeps_its_result_until_another_reader_is_read() => Run(temp =>
    {
        var sim = new SimReader(SimReader.Z2) { UnplugAfterCodes = 1 };
        var (window, vm, _) = Connect(temp, sim);
        ShowFilters(window);

        Click(window, CardBar(window, "Review"));
        SendCard(window);

        sim.Codes.ShouldBe("01");
        vm.Reader.Port.ShouldBeNull();
        vm.Reader.Last.ShouldBeNull();
        Named<Border>(window, "CardResult").IsEffectivelyVisible.ShouldBeTrue();
        Said(window, "CardHeadline").ShouldStartWith("The Z-2's answer was lost");
        Named<ItemsControl>(window, "CardNext").IsEffectivelyVisible.ShouldBeFalse();

        // The same Z-2 plugged in again: the result stays, as it says what to do.
        sim.Unplugged = false;
        ShowReader(window);
        Click(window, Named<Button>(window, "Connect"));
        ShowFilters(window);
        Named<Border>(window, "CardResult").IsEffectivelyVisible.ShouldBeTrue();

        sim.Identity = "05 06 00 0B";
        Click(window, Named<Button>(window, "PART_Refresh"));
        Named<Border>(window, "CardResult").IsEffectivelyVisible.ShouldBeFalse();
    });

    [WindowsFact]
    public Task A_record_that_stops_between_card_codes_says_so_instead_of_a_lost_answer() => Run(temp =>
    {
        var sim = new SimReader(SimReader.Z2);
        var (window, _, _) = Connect(temp, sim);
        using var traffic = FileLock.Later(temp.TrafficFile());
        sim.AfterWrite = _ => traffic.Take();
        ShowFilters(window);

        Click(window, CardBar(window, "Review"));
        SendCard(window);

        sim.Codes.ShouldBe("01");
        Said(window, "CardHeadline")
            .ShouldStartWith("Some codes went out, then the session record or its log stopped");

        // The headline says the record stopped: the note does not say it again.
        Named<TextBlock>(window, "CardNote").IsEffectivelyVisible.ShouldBeFalse();
    });

    [Fact]
    public Task A_card_sent_whole_as_the_record_stopped_says_it_is_ready_and_unrecorded() => Run(temp =>
    {
        var sim = new SimReader(SimReader.Z2);
        var (window, _, _) = Connect(temp, sim);
        using var steps = ReadOnlyFile.Later(temp.StepsFile());
        sim.AfterWrite = _ => steps.Take();
        ShowFilters(window);

        Click(window, CardBar(window, "Review"));
        SendCard(window);

        Said(window, "CardHeadline").ShouldBe("The Z-2 is ready to write the card: its light turns yellow.");
        var note = Named<TextBlock>(window, "CardNote");
        (note.IsEffectivelyVisible, note.Text).ShouldBe(
            (true, "The session record or its log stopped during the change, so the record of it is incomplete."));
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

        Named<ReviewCard>(window, "CardReviewCard").IsEffectivelyVisible.ShouldBeFalse();
        Toggle(rows, "MF3").IsChecked.ShouldBe(false);
        sim.Codes.ShouldBe(string.Empty);

        sim.Identity = SimReader.Z2;
        Click(window, Named<Button>(window, "PART_Refresh"));
        Click(window, CardBar(window, "Review"));
        SendCard(window);
        Click(window, Named<Button>(window, "PART_Refresh"));

        Named<Border>(window, "CardResult").IsEffectivelyVisible.ShouldBeTrue();
        Named<ItemsControl>(window, "CardNext").IsEffectivelyVisible.ShouldBeTrue();
    });

    [Fact]
    public Task A_Z2_that_has_not_seen_its_Object_card_says_so_and_takes_no_more_codes() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, new SimReader(SimReader.Z2) { CardStatus = 0x20 });
        ShowFilters(window);

        Click(window, CardBar(window, "Review"));
        var review = Texts(Named<ReviewCard>(window, "CardReviewCard"));
        review.ShouldContain("Every filter at its factory setting.");
        review.ShouldNotContain("Not at the factory setting:");
        Named<ChangeList>(window, "CardChanges").Items.ShouldBeEmpty();
        SendCard(window);

        ports.Reader!.Codes.ShouldBe("01");
        Said(window, "CardHeadline").ShouldStartWith("The Z-2 has not seen the Object card");
        Named<ItemsControl>(window, "CardNext").IsEffectivelyVisible.ShouldBeFalse();
        Marks(window, "CardHeadline").ShouldBeEmpty();
    });

    /// <summary>
    /// Switches not read cannot be edited, and the note says why: out of protected mode they are not asked for; in
    /// it, a reply too short to hold them, or without their header, asks to read again. A refusal asks for master mode
    /// (<see cref="FiltersWaitTests"/>).
    /// </summary>
    [Theory]
    [InlineData(SimReader.NfcParamsUnprotected, null, NotRead)]
    [InlineData(SimReader.NfcParams, "AA 55 01", Unreadable)]
    [InlineData(SimReader.NfcParams, Headerless, Unreadable)]
    public Task Switches_not_read_cannot_be_edited(string parameters, string? filters, string says) => Run(temp =>
    {
        var (window, _, _) = Connect(temp, new SimReader(SimReader.Nfc, parameters) { Filters = filters });
        ShowFilters(window);

        Named<NoticeCard>(window, "ReadNote").Text.ShouldStartWith(says);
        Named<StackPanel>(window, "Edit").IsEffectivelyVisible.ShouldBeFalse();
        Named<Border>(window, "FiltersMissingCard").IsEffectivelyVisible.ShouldBeFalse();
    });

    /// <summary>
    /// After a refusal, reading again in master mode shows the switches; until then they cannot be edited, as the
    /// original asks for master mode (B §1).
    /// </summary>
    [Fact]
    public Task After_a_refusal_reading_again_in_master_mode_shows_the_switches() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, new SimReader(SimReader.Nfc, SimReader.NfcParams));
        ShowFilters(window);
        var refused = Named<StackPanel>(window, "Edit").IsEffectivelyVisible;

        ports.Reader!.Filters = CounterOn;
        Click(window, Named<Button>(window, "MasterModeReadAgain"));

        refused.ShouldBeFalse();
        ports.Reader.Commands.Count(c => c == Command.ReadFilters).ShouldBe(2);
        Named<NoticeCard>(window, "MasterMode").IsEffectivelyVisible.ShouldBeFalse();
        Notices(window).IsVisible.ShouldBeFalse();
        Named<StackPanel>(window, "Edit").IsEffectivelyVisible.ShouldBeTrue();
        Toggle(window, "Counter").IsChecked.ShouldBe(true);
    });

    /// <summary>
    /// A CP-Z-2 NFC or Matrix-II MF-K sets its filters only automatically and is never asked for them: no note, nothing
    /// said missing, automatic setup offered blind.
    /// </summary>
    [Theory]
    [InlineData(SimReader.Cpz2Nfc)]
    [InlineData(SimReader.Matrix2Mfk)]
    public Task A_reader_whose_filters_are_never_read_is_offered_automatic_setup(string identity) => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, new SimReader(identity, SimReader.NfcParams));
        ShowFilters(window);

        Notices(window).IsVisible.ShouldBeFalse();
        Named<Border>(window, "FiltersMissingCard").IsEffectivelyVisible.ShouldBeFalse();
        Named<Border>(window, "AutoCard").IsEffectivelyVisible.ShouldBeTrue();
        Named<TextBlock>(window, "AutoIntro").Text.ShouldNotBeNull().ShouldContain("may not show");
        ports.Reader!.Commands.ShouldNotContain(Command.ReadFilters);
    });

    [Fact]
    public Task A_switch_change_is_reviewed_then_sent_once_and_read_back() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, SimReader.NfcWithFilters());
        ShowFilters(window);
        Snapshot(window, "Light-English-filters-edit");

        Toggle(window, "Counter").IsChecked = true;
        Dispatch();
        Texts(Named<ItemsControl>(window, "Rows")).ShouldContain("was Off");
        Click(window, Named<Button>(window, "Review"));

        var review = Named<ReviewCard>(window, "ReviewCard");
        review.IsEffectivelyVisible.ShouldBeTrue();
        Rows(window, "Changes").ShouldBe(["Counter", "Off", "On"]);

        // Back first, the action last, at the row's right end.
        var (back, apply) = (Named<Button>(review, "Back"), Named<Button>(review, "Apply"));
        back.Bounds.Right.ShouldBeLessThan(apply.Bounds.Left);
        apply.Bounds.Right.ShouldBe(apply.GetVisualParent().ShouldNotBeNull().Bounds.Width, 0.5);
        ports.Reader!.Commands.ShouldNotContain((byte)0x2C);
        Snapshot(window, "Light-English-filters-review");

        Click(window, Named<Button>(window, "Apply"));

        Said(window, "Headline").ShouldBe("The reader holds the new filters.");
        ports.Reader.Commands.Where(c => c == 0x2C).ShouldHaveSingleItem();
        Hex.Parse(ports.Reader.Filters!)[0x10].ShouldBe((byte)0x31);
        Click(window, Named<Button>(window, "Done"));
        Toggle(window, "Counter").IsChecked.ShouldBe(true);
        Named<Button>(window, "Discard").IsEnabled.ShouldBeFalse();
    });

    [Fact]
    public Task A_preset_sets_every_switch_and_is_picked_while_they_match_it() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp, SimReader.NfcWithFilters());
        ShowFilters(window);
        var presets = Named<ChoiceList>(window, "Presets");
        Preset(presets, "Factory settings").IsChecked.ShouldBe(true);
        Preset(presets, "All off").IsChecked.ShouldBe(false);
        Texts(presets).ShouldContain("Zero, OTP 1, OTP 2, OTP 2 Plus, MF3, SMK, SMK Plus on, the rest off.");

        Click(window, Preset(presets, "All off"));

        Preset(presets, "All off").IsChecked.ShouldBe(true);
        Preset(presets, "Factory settings").IsChecked.ShouldBe(false);
        Named<ItemsControl>(window, "Rows").GetVisualDescendants().OfType<ToggleSwitch>()
            .ShouldAllBe(t => t.IsChecked == false);
        Radio(window, "Filter 1").IsChecked.ShouldBe(true);
        Named<PendingBar>(window, "Pending").IsPending.ShouldBeTrue();
        ports.Reader!.Commands.ShouldNotContain((byte)0x2C);
        foreach (var theme in EachTheme(window, vm))
        {
            Snapshot(window, $"{theme}-English-filters-all-off");
        }

        Click(window, Preset(presets, "Factory settings"));

        Preset(presets, "Factory settings").IsChecked.ShouldBe(true);
        Toggle(window, "SMK Plus").IsChecked.ShouldBe(true);
        Named<Button>(window, "Review").IsEnabled.ShouldBeFalse();
    });

    /// <summary>
    /// All off turns off what the filter mode lets change: what Filter 2 locks stays as it is, and the help says so.
    /// </summary>
    [Fact]
    public Task All_off_leaves_what_filter_2_locks() => Run(temp =>
    {
        var (window, _, _) = Connect(temp, SimReader.NfcWithFilters());
        ShowFilters(window);
        var presets = Named<ChoiceList>(window, "Presets");
        Click(window, Radio(window, "Filter 2"));

        Click(window, Preset(presets, "All off"));

        Radio(window, "Filter 2").IsChecked.ShouldBe(true);
        Toggle(window, "Zero").IsChecked.ShouldBe(true);
        Toggle(window, "SMK").IsChecked.ShouldBe(false);
        Preset(presets, "All off").IsChecked.ShouldBe(true);
        AutomationProperties.GetHelpText(Preset(presets, "All off"))
            .ShouldBe("Every filter off that Filter 2 lets change; the ones it locks stay as they are.");
    });

    [Fact]
    public Task A_parameters_card_takes_a_preset() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp, new SimReader(SimReader.Z2));
        ShowFilters(window);
        var presets = Named<ChoiceList>(window, "CardPresets");
        var rows = Named<ItemsControl>(window, "CardRows");
        Preset(presets, "Factory settings").IsChecked.ShouldBe(true);

        Click(window, Preset(presets, "All off"));

        rows.GetVisualDescendants().OfType<ToggleSwitch>().ShouldAllBe(t => t.IsChecked == false);
        Preset(presets, "All off").IsChecked.ShouldBe(true);
        var pending = Texts(Named<PendingBar>(window, "CardPending"));
        pending.ShouldContain(t => t != null && t.StartsWith("Not at the factory setting: ", StringComparison.Ordinal)
            && t.Contains("OTP 2 Plus", StringComparison.Ordinal) && t.Contains("SMK Plus", StringComparison.Ordinal));
        foreach (var theme in EachTheme(window, vm))
        {
            Snapshot(window, $"{theme}-English-filters-card-all-off");
        }

        Click(window, Preset(presets, "Factory settings"));

        Toggle(rows, "OTP 1").IsChecked.ShouldBe(true);
        Texts(Named<PendingBar>(window, "CardPending")).ShouldContain("Every filter at its factory setting.");
    });

    [Fact]
    public Task Filter_2_turns_off_what_it_excludes_and_offers_its_exception() => Run(temp =>
    {
        var (window, _, _) = Connect(temp, SimReader.NfcWithFilters());
        ShowFilters(window);
        Toggle(window, "Filter 2 exception").IsEffectivelyEnabled.ShouldBeFalse();
        Toggle(window, "Counter: create").IsEffectivelyEnabled.ShouldBeFalse();

        Click(window, Radio(window, "Filter 2"));

        Toggle(window, "Filter 2 exception").IsEffectivelyEnabled.ShouldBeTrue();
        Toggle(window, "Zero").IsEffectivelyEnabled.ShouldBeFalse();
        Toggle(window, "OTP 2 Plus").IsEffectivelyEnabled.ShouldBeFalse();
        Toggle(window, "SMK").IsEffectivelyEnabled.ShouldBeTrue();
        Named<Button>(window, "Review").IsEnabled.ShouldBeTrue();

        Click(window, Radio(window, "Filter 1"));

        Toggle(window, "Zero").IsEffectivelyEnabled.ShouldBeTrue();
        Named<Button>(window, "Review").IsEnabled.ShouldBeFalse();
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

        Toggle(window, "Counter").IsChecked.ShouldBe(false);
        Named<Button>(window, "Review").IsEnabled.ShouldBeFalse();
    });

    /// <summary>
    /// A CP-Z-2 whose firmware refuses its filters is never told to read again and offered no automatic setup, which
    /// that firmware refuses too (TESTPLAN L6): Start sends no 2C. With no firmware to install, the text alone shows.
    /// </summary>
    [Fact]
    public Task A_CP_Z_2_whose_firmware_refuses_its_filters_is_offered_no_automatic_setup() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp, new SimReader(SimReader.Cpz2Old));
        ShowFilters(window);

        Named<TextBlock>(window, "FiltersMissing").Text.ShouldStartWith(
            "This reader's firmware does not give its filters");
        Named<Button>(window, "ToFirmware").IsEffectivelyVisible.ShouldBeFalse();
        Named<Button>(window, "MissingReadAgain").IsEffectivelyVisible.ShouldBeFalse();
        Named<Border>(window, "FiltersNow").IsEffectivelyVisible.ShouldBeFalse();
        Named<Border>(window, "AutoCard").IsEffectivelyVisible.ShouldBeFalse();
        ((FiltersPageViewModel)vm.FiltersNav.Page).StartCommand.Execute(null);
        Dispatch();

        ports.Reader!.Commands.Where(c => c == Command.ReadFilters).ShouldHaveSingleItem();
        ports.Reader.Commands.ShouldNotContain((byte)0x2C);
    });

    /// <summary>
    /// A CP-Z-2 whose reply cannot be used is told to read again, not offered firmware, and offered automatic setup,
    /// which says that what it changes may not show.
    /// </summary>
    [Fact]
    public Task A_CP_Z_2_whose_reply_cannot_be_used_is_told_to_read_again() => Run(temp =>
    {
        var (window, _, _) =
            Connect(temp, new SimReader(SimReader.Cpz2) { Filters = "AA 55 01" }, flasher: new FakeFlasher());
        ShowFilters(window);

        Named<TextBlock>(window, "FiltersMissing").Text.ShouldStartWith(
            "The reader did not give its filters this time");
        Named<Button>(window, "ToFirmware").IsEffectivelyVisible.ShouldBeFalse();
        Named<Button>(window, "MissingReadAgain").IsEffectivelyVisible.ShouldBeTrue();
        Named<TextBlock>(window, "AutoIntro").Text.ShouldNotBeNull().ShouldContain("may not show");
        Named<TextBlock>(window, "AutoWarning").Text.ShouldBe(
            "This cannot be undone on this reader. History records that it was sent.");
        Named<Button>(window, "Start").IsEffectivelyEnabled.ShouldBeTrue();
    });

    /// <summary>Each read decides: refusing firmware hides automatic setup, and newer firmware shows it.</summary>
    [Fact]
    public Task Automatic_setup_follows_each_read() => Run(temp =>
    {
        var sim = SimReader.Cpz2AutoSetting(SimReader.AutoSetFilters);
        var (window, _, _) = Connect(temp, sim);
        ShowFilters(window);
        Named<Border>(window, "AutoCard").IsEffectivelyVisible.ShouldBeTrue();

        (sim.Identity, sim.Filters) = (SimReader.Cpz2Old, null);
        Click(window, Named<Button>(window, "PART_Refresh"));
        Named<Border>(window, "AutoCard").IsEffectivelyVisible.ShouldBeFalse();

        (sim.Identity, sim.Filters) = (SimReader.Cpz2, SimReader.DefaultFilters);
        Click(window, Named<Button>(window, "PART_Refresh"));
        Named<Border>(window, "FiltersMissingCard").IsEffectivelyVisible.ShouldBeFalse();
        Named<Border>(window, "AutoCard").IsEffectivelyVisible.ShouldBeTrue();
    });

    [Fact]
    public Task Update_firmware_opens_the_firmware_page() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp, new SimReader(SimReader.Cpz2Old), flasher: new FakeFlasher());
        ShowFilters(window);

        Click(window, Named<Button>(window, "ToFirmware"));

        vm.Current.ShouldBeSameAs(vm.FirmwareNav.Page);
    });

    /// <summary>Reading again after a broken reply shows the filters once they come, and the card goes.</summary>
    [Fact]
    public Task Read_again_shows_the_filters_once_they_come() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, new SimReader(SimReader.Cpz2) { Filters = "AA 55 01" });
        ShowFilters(window);

        ports.Reader!.Filters = SimReader.DefaultFilters;
        Click(window, Named<Button>(window, "MissingReadAgain"));

        ports.Reader.Commands.Count(c => c == Command.ReadFilters).ShouldBe(2);
        Named<Border>(window, "FiltersMissingCard").IsEffectivelyVisible.ShouldBeFalse();
        Named<Border>(window, "FiltersNow").IsEffectivelyVisible.ShouldBeTrue();
    });

    /// <summary>
    /// The page for a CP-Z-2 on firmware 1.6.5, which refuses its filters (SPEC §8 row 23), at the desktop's and a
    /// phone's width in every language: its snapshots are where a revisit of this page starts.
    /// </summary>
    [Fact]
    public Task A_CP_Z_2_on_firmware_1_6_5_shows_why_its_filters_are_missing_everywhere() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp, new SimReader(SimReader.Cpz2Old));
        foreach (var language in EachLanguage(window, vm))
        {
            foreach (var (size, width) in new[] { ("desktop", 1180.0), ("phone", 400.0) })
            {
                Resize(window, width);
                ShowFilters(window);
                Snapshot(window, $"Filters-refused-{language}-{size}");

                Named<TextBlock>(window, "FiltersMissing").Text.ShouldNotBeNull().ShouldContain(
                    "1.6.13");
                Named<Border>(window, "AutoCard").IsEffectivelyVisible.ShouldBeFalse();
            }
        }
    });

    /// <summary>Out of protected mode the CP-Z-2 is not asked for its filters: those read before go.</summary>
    [Fact]
    public Task Filters_read_before_go_when_the_reader_leaves_protected_mode() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, SimReader.Cpz2AutoSetting(CounterOn));
        ShowFilters(window);
        Named<Border>(window, "FiltersNow").IsEffectivelyVisible.ShouldBeTrue();

        ports.Reader!.Store("00 00 00 00 A7");
        Click(window, Named<Button>(window, "PART_Refresh"));

        Named<Border>(window, "FiltersNow").IsEffectivelyVisible.ShouldBeFalse();
        Named<TextBlock>(window, "FiltersMissing").Text.ShouldBeNull();
        Notices(window).IsVisible.ShouldBeFalse();
        Named<Border>(window, "AutoCard").IsEffectivelyVisible.ShouldBeTrue();
        ports.Reader.Commands.Where(c => c == Command.ReadFilters).ShouldHaveSingleItem();
    });

    /// <summary>A parameters card changes the filters without the app: the header's icon reads them again.</summary>
    [Fact]
    public Task The_refresh_icon_shows_filters_changed_on_the_reader() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp, SimReader.Cpz2AutoSetting(CounterOn));
        ShowFilters(window);
        Texts(Named<ItemsControl>(window, "On")).ShouldNotContain("Counter");

        ports.Reader!.Filters = CounterOn;
        Click(window, Named<Button>(window, "PART_Refresh"));

        Texts(Named<ItemsControl>(window, "On")).ShouldContain("Counter");
        vm.Reader.Reads.ShouldBe(2);
        ports.Reader.Commands.ShouldNotContain(c => c == 0x2C || c == 0x2D);
    });

    [Fact]
    public Task Automatic_setup_runs_once_per_start_and_shows_what_it_changed() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp, SimReader.Cpz2AutoSetting(CounterOn));
        ShowFilters(window);
        Named<Border>(window, "FiltersNow").IsEffectivelyVisible.ShouldBeTrue();
        Named<TextBlock>(window, "FiltersUnsure").IsEffectivelyVisible.ShouldBeTrue();
        Named<TextBlock>(window, "ParamsCard").Text.ShouldStartWith(
            "To switch these filters one by one");
        Named<StackPanel>(window, "Edit").IsEffectivelyVisible.ShouldBeFalse();
        Named<Border>(window, "ResultCard").IsEffectivelyVisible.ShouldBeFalse();
        Snapshot(window, "Light-English-filters-auto");

        Click(window, Named<Button>(window, "Start"));

        Said(window, "Headline").ShouldBe("Done: the reader accepted automatic setup.");
        Rows(window, "AutoChanges").ShouldBe(["Counter", "Off", "On"]);
        Texts(Named<Border>(window, "ResultCard")).ShouldContain(
            "On this reader model, Gatesmith cannot yet confirm what every filter means.");
        ports.Reader!.Commands.Where(c => c == 0x2C).ShouldHaveSingleItem();
        Named<Button>(window, "Start").IsEffectivelyVisible.ShouldBeFalse();
        Snapshot(window, "Light-English-filters-auto-done");

        // A second Enter, as a key held down, sends nothing: Done comes first.
        Press(window, Key.Enter, PhysicalKey.Enter);
        ports.Reader.Commands.Where(c => c == 0x2C).ShouldHaveSingleItem();
        Click(window, Named<Button>(window, "Done"));
        Named<Button>(window, "Start").IsEffectivelyEnabled.ShouldBeTrue();
        Named<Border>(window, "ResultCard").IsEffectivelyVisible.ShouldBeFalse();
    });

    [Fact]
    public Task Automatic_setup_left_unconfirmed_is_sent_once_and_claims_nothing() => Run(temp =>
    {
        var reader = SimReader.Cpz2AutoSetting(CounterOn);
        reader.GarbleFilterWrites = true;
        var (window, vm, _) = Connect(temp, reader);
        ShowFilters(window);

        Click(window, Named<Button>(window, "Start"));

        Said(window, "Headline").ShouldBe("The reader did not confirm the change.");
        Named<ChangeList>(window, "AutoChanges").IsEffectivelyVisible.ShouldBeFalse();
        ((FiltersPageViewModel)vm.FiltersNav.Page).AutoEffect.ShouldBeNull();
        Press(window, Key.Enter, PhysicalKey.Enter);
        reader.Commands.Where(c => c == 0x2C).ShouldHaveSingleItem();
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

        Said(window, "Headline").ShouldBe("The reader did not confirm the change.");
        reader.Commands.Where(c => c == 0x2C).ShouldHaveSingleItem();
        Click(window, Named<Button>(window, "Done"));
        Named<Button>(window, "Review").IsEnabled.ShouldBeFalse();
        Toggle(window, "Counter").IsChecked.ShouldBe((Hex.Parse(reader.Filters!)[0x10] & 0x01) != 0);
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
        Named<Button>(window, "Start").IsEffectivelyEnabled.ShouldBeFalse();
        Press(window, Key.Enter, PhysicalKey.Enter);
        Click(window, Named<Button>(window, "Start"));
        gate.SetResult();
        Dispatch();

        reader.Commands.Where(c => c == 0x2C).ShouldHaveSingleItem();
        Said(window, "Headline").ShouldBe("Done: the reader accepted automatic setup.");
    });

    [Fact]
    public Task Automatic_setup_that_changes_no_switch_says_so_and_shows_bytes_only_when_asked() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp, SimReader.Cpz2AutoSetting(SimReader.AutoSetFilters));
        ShowFilters(window);

        Press(window, Key.Enter, PhysicalKey.Enter);

        Named<TextBlock>(window, "AutoEffect").Text.ShouldStartWith("No filter shown here changed");
        Named<SelectableTextBlock>(window, "AutoBytes").IsVisible.ShouldBeFalse();

        vm.Preferences.SetTechnical(true);
        Dispatch();

        Named<SelectableTextBlock>(window, "AutoBytes").Text.ShouldBe("Bytes changed: 0x11 35 → 75");
    });

    [Fact]
    public Task Automatic_setup_that_changes_nothing_says_so() => Run(temp =>
    {
        var (window, _, _) = Connect(temp, SimReader.Cpz2AutoSetting(SimReader.DefaultFilters));
        ShowFilters(window);

        Press(window, Key.Enter, PhysicalKey.Enter);

        Named<TextBlock>(window, "AutoEffect").Text.ShouldBe("Nothing in the reader's filters changed.");
    });

    [Fact]
    public Task Automatic_setup_the_reader_refuses_says_to_try_master_mode_again() => Run(temp =>
    {
        var reader = SimReader.Cpz2AutoSetting(SimReader.AutoSetFilters);
        reader.FilterWriteStatus = 0x02;
        var (window, _, _) = Connect(temp, reader);
        ShowFilters(window);

        Click(window, Named<Button>(window, "Start"));

        Said(window, "Headline").ShouldBe(
            "The reader did not accept it, and nothing changed. It was probably not in master mode, or the 15 seconds "
            + "ran out: press Done, put it into master mode again and press Start.");
        reader.Commands.Where(c => c == 0x2C).ShouldHaveSingleItem();
        reader.Filters.ShouldBe(SimReader.DefaultFilters);
        Click(window, Named<Button>(window, "Done"));
        Named<Button>(window, "Start").IsEffectivelyEnabled.ShouldBeTrue();
    });

    /// <summary>
    /// When automatic setup is refused and the read after it finds firmware that refuses its filters, the headline
    /// blames that firmware, not master mode, and after Done no automatic setup is offered.
    /// </summary>
    [Fact]
    public Task Automatic_setup_refused_by_firmware_that_gives_no_filters_says_so() => Run(temp =>
    {
        var sim = new SimReader(SimReader.Cpz2Old) { Filters = "AA 55 01", FilterWriteStatus = 0x02 };
        var (window, _, _) = Connect(temp, sim);
        ShowFilters(window);

        sim.Filters = null;
        Click(window, Named<Button>(window, "Start"));

        Said(window, "Headline").ShouldBe(
            "The reader did not accept it, and nothing changed: its firmware refuses automatic setup.");
        sim.Commands.Where(c => c == 0x2C).ShouldHaveSingleItem();
        Click(window, Named<Button>(window, "Done"));
        Named<Border>(window, "AutoCard").IsEffectivelyVisible.ShouldBeFalse();
    });

    /// <summary>The preset a screen reader names <paramref name="label"/>.</summary>
    private static PresetButton Preset(Visual presets, string label) => Spoken<PresetButton>(presets, label);
}
