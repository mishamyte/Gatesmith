namespace Gatesmith.App.Tests;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gatesmith.App.Controls;
using Gatesmith.App.ViewModels;
using Gatesmith.Protocol;

/// <summary>
/// The settings page in a headless window with a simulated Matrix-II: nothing goes out before Apply, the review lists
/// every field the write sets, a change goes out once, and undo is a new change to review.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class SettingsPageTests(UiSession ui) : UiTest(ui)
{
    [Fact]
    public Task Without_a_reader_it_leads_to_the_reader_page() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowSettings(window);

        Named<NoticeCard>(window, "NotConnected").IsEffectivelyVisible.ShouldBeTrue();
        Click(window, Named<Button>(window, "GoToReader"));

        vm.Current.ShouldBeSameAs(vm.ReaderNav.Page);
    });

    [Fact]
    public Task It_offers_the_settings_of_the_model_and_firmware() => Run(temp =>
    {
        var (window, _) = Connected(temp);

        var captions = Texts(Named<ItemsControl>(window, "Rows"));

        captions.ShouldContain("Protocol");
        captions.ShouldContain("Interface");
        captions.ShouldContain("Wiegand without parity");
        captions.ShouldNotContain("Lock");
        Named<TextBlock>(window, "PART_Subtitle").Text.ShouldBe("Matrix-II MF-I · Firmware 0.0.15");
        Named<TextBlock>(window, "PART_Note").Text.ShouldBe("Mode now: Protected mode.");
    });

    /// <summary>
    /// A Matrix-III NFC's lock settings each say what they do, as its manual does, and the open time shows its unit.
    /// </summary>
    [Fact]
    public Task The_lock_settings_say_what_they_do_and_the_open_time_its_unit() => Run(temp =>
    {
        var (window, _, _) = Connect(temp, new SimReader(SimReader.Nfc, SimReader.NfcParams));
        ShowSettings(window);

        var texts = Texts(Named<ItemsControl>(window, "Rows"));

        texts.ShouldContain("Lock");
        texts.ShouldContain(
            "In protected mode, a card that passes opens the lock through the DATA1 wire; DATA0 then sends the code "
            + "as TM.");
        texts.ShouldContain("How long DATA1 holds the lock open, in steps of 100 ms.");
        texts.ShouldContain("Sends the code's bytes in reverse order: 123 goes out as 321.");
        Texts(Number(window, "Open time")).ShouldContain("ms");
        Misfits(window).ShouldBeEmpty();
    });

    [Fact]
    public Task A_change_is_reviewed_then_sent_once_and_read_back() => Run(temp =>
    {
        var (window, ports) = Connected(temp);

        Named<PendingBar>(window, "Pending").Text.ShouldBe("Nothing is sent until you review the change and apply it.");
        Pick(window, "Protocol", "Wiegand 26");
        Texts(Named<ItemsControl>(window, "Rows")).ShouldContain("was Factory settings");
        Named<PendingBar>(window, "Pending").Text.ShouldBe("Not sent yet: Protocol.");
        Click(window, Named<Button>(window, "Review"));

        Rows(window, "Asked").ShouldBe(["Protocol", "Factory settings", "Wiegand 26"]);
        ports.Reader.Commands.ShouldNotContain(Command.WriteParams);

        Click(window, Named<Button>(window, "Apply"));

        Said(window, "Headline").ShouldBe("The reader holds the new settings.");
        Texts(Named<ItemsControl>(window, "Steps")).ShouldBe(
            ["Save the current settings", "Done", "Check the reader still holds them", "Done",
                "Send the change, once", "Done", "Read it back", "Done"]);
        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
        Named<Button>(window, "Undo").IsEffectivelyVisible.ShouldBeTrue();
        Marks(window, "Headline").ShouldBe(["ok"]);
    });

    [Fact]
    public Task The_review_and_the_result_render() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Toggle(window, "Restrict TM"));
        Snapshot(window, "Light-English-settings-edit");
        Resize(window, 360);
        Snapshot(window, "Light-English-360-settings-edit");
        Clipped(window).ShouldBeEmpty();
        Resize(window, 1180, 780);

        Click(window, Named<Button>(window, "Review"));
        Snapshot(window, "Light-English-settings-review");

        ports.Reader.GarbleWrites = true;
        Click(window, Named<Button>(window, "Apply"));
        Snapshot(window, "Light-English-settings-unconfirmed");
    });

    [Fact]
    public Task Undo_is_a_new_change_to_review() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));
        Click(window, Named<Button>(window, "Apply"));

        Click(window, Named<Button>(window, "Undo"));

        Texts(Named<ReviewCard>(window, "ReviewCard")).ShouldContain("Review the undo");
        Rows(window, "Asked").ShouldBe(["Protocol", "Wiegand 26", "Factory settings"]);
        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();

        Click(window, Named<Button>(window, "Apply"));

        Said(window, "Headline").ShouldBe("The reader holds the new settings.");
        ports.Reader.Commands.Count(c => c == Command.WriteParams).ShouldBe(2);
        Click(window, Named<Button>(window, "Done"));
        Selected(window, "Protocol").ShouldBe("Factory settings");
    });

    [Fact]
    public Task An_undo_that_was_not_sent_stays_to_review_again() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));
        Click(window, Named<Button>(window, "Apply"));
        Click(window, Named<Button>(window, "Undo"));
        ports.Reader.Store("01 02 00 00 A4");

        Click(window, Named<Button>(window, "Apply"));
        Click(window, Named<Button>(window, "Done"));

        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
        Selected(window, "Protocol").ShouldBe("Factory settings");
        Named<Button>(window, "Review").IsEffectivelyEnabled.ShouldBeTrue();
    });

    [Fact]
    public Task Setting_a_value_back_leaves_nothing_to_review() => Run(temp =>
    {
        var (window, _) = Connected(temp);

        Click(window, Toggle(window, "Restrict TM"));
        Named<Button>(window, "Review").IsEffectivelyEnabled.ShouldBeTrue();
        Click(window, Toggle(window, "Restrict TM"));

        Named<Button>(window, "Review").IsEffectivelyEnabled.ShouldBeFalse();
        Texts(Named<ItemsControl>(window, "Rows")).ShouldNotContain(t => t != null && t.StartsWith("was "));
    });

    [Fact]
    public Task An_unconfirmed_change_says_so_and_is_not_sent_again() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        ports.Reader.GarbleWrites = true;
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));

        Click(window, Named<Button>(window, "Apply"));

        Said(window, "Headline").ShouldBe("The reader did not confirm the change.");
        Texts(Named<ItemsControl>(window, "Steps")).ShouldContain("No answer");
        Marks(window, "Headline").ShouldBeEmpty();
        var noAnswer = Named<ItemsControl>(window, "Steps").GetVisualDescendants().OfType<StepLine>()
            .Single(s => s.Detail == "No answer");
        noAnswer.Classes.ShouldContain("unknown");
        noAnswer.Classes.ShouldNotContain("failed");
        Named<TextBlock>(window, "ResultProblem").Text.ShouldStartWith(
            "The reader did not confirm the change, so");
        Named<TextBlock>(window, "ResultProblem").Classes.ShouldContain("warn");
        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
        Named<Button>(window, "Undo").IsEffectivelyVisible.ShouldBeTrue();
    });

    [Fact]
    public Task Applying_locks_the_review_until_the_write_ends() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));
        var gate = new TaskCompletionSource();
        ports.Reader.Gate = gate.Task;

        Click(window, Named<Button>(window, "Apply"));
        Dispatch();

        Named<Button>(window, "Apply").IsEffectivelyEnabled.ShouldBeFalse();
        Named<Button>(window, "Back").IsEffectivelyEnabled.ShouldBeFalse();
        var apply = Named<ReviewCard>(window, "ReviewCard").GetVisualDescendants().OfType<BusyLabel>().Single();
        apply.Shown.ShouldBe("Applying…");
        gate.SetResult();
        Dispatch();

        Said(window, "Headline").ShouldBe("The reader holds the new settings.");
        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
    });

    [Fact]
    public Task A_reader_changed_since_the_review_gets_nothing() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));
        ports.Reader.Store("01 02 00 00 A4");

        Click(window, Named<Button>(window, "Apply"));

        Said(window, "Headline").ShouldBe("Nothing was sent.");
        Named<TextBlock>(window, "ResultProblem").Text.ShouldBe(
            "The reader's settings changed since they were read. Review the change again.");
        ports.Reader.Commands.ShouldNotContain(Command.WriteParams);
        Named<Button>(window, "Undo").IsEffectivelyVisible.ShouldBeFalse();
    });

    [Fact]
    public Task Reading_again_during_a_review_goes_back_to_editing() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));

        ports.Reader.Store("01 02 00 00 A4");
        ShowReader(window);
        Click(window, Named<Button>(window, "ReadAgain"));
        ShowSettings(window);

        Named<ReviewCard>(window, "ReviewCard").IsEffectivelyVisible.ShouldBeFalse();
        Texts(Named<ItemsControl>(window, "Rows")).ShouldContain("was Wiegand 34");
    });

    [Fact]
    public Task Discard_drops_every_edit() => Run(temp =>
    {
        var (window, _) = Connected(temp);
        Pick(window, "Protocol", "Wiegand 26");

        Click(window, Named<Button>(window, "Discard"));

        Named<Button>(window, "Review").IsEffectivelyEnabled.ShouldBeFalse();
        Selected(window, "Protocol").ShouldBe("Factory settings");
    });

    /// <summary>Selected digits in the open time stay readable: the selection is the accent, as is the text.</summary>
    [Fact]
    public Task Selected_digits_in_the_open_time_take_the_accents_text_colour() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp, new SimReader("01 00 01 0F", "01 00 02 00 00 0A 00 00 00"));
        ShowSettings(window);
        foreach (var variant in EachTheme(window, vm))
        {
            var text = Named<TextPresenter>(Number(window, "Open time"), "PART_TextPresenter");
            ColorOf(text.SelectionForegroundBrush).ShouldBe(Token(window, "Gs.OnAccent", variant));
        }
    });

    /// <summary>
    /// A drop-down with keyboard focus shows the focus ring, which Fluent does not give it, and keeps its text on its
    /// own background instead of Fluent's tint, which would fade it.
    /// </summary>
    [Fact]
    public Task A_drop_down_with_keyboard_focus_shows_the_ring_and_keeps_its_text_clear() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp);
        ShowSettings(window);
        var box = Box(window, "Protocol");
        TabFocus(box);
        foreach (var variant in EachTheme(window, vm))
        {
            ColorOf(Named<Border>(box, "HighlightBackground").Background).ShouldBe(Colors.Transparent);
            AssertFocusRing(box, variant);
        }
    });

    /// <summary>A number field with keyboard focus has no ring: Fluent's 2 px accent border marks its focus.</summary>
    [Fact]
    public Task A_number_field_with_keyboard_focus_shows_the_accent_border() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp, new SimReader(SimReader.Nfc, "01 00 02 00 00 0A 00 00 00"));
        ShowSettings(window);
        var text = Named<TextBox>(Number(window, "Open time"), "PART_TextBox");
        TabFocus(text);
        text.Classes.Contains(":focus-visible").ShouldBeTrue();
        FocusRings(text).ShouldBeEmpty();
        var border = Named<Border>(text, "PART_BorderElement");
        border.BorderThickness.ShouldBe(new Thickness(2));
        foreach (var variant in EachTheme(window, vm))
        {
            ColorOf(border.BorderBrush).ShouldBe(Token(window, "Gs.Accent", variant));
        }
    });

    /// <summary>
    /// A drop-down's picked option is drawn as an accent button, its text in the accent's text colour: Fluent's tint
    /// would fade it. Its focus ring shows on that fill.
    /// </summary>
    [Fact]
    public Task A_drop_downs_picked_option_takes_the_accent_and_its_text_colour() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp);
        ShowSettings(window);

        // The pointer goes off the list: an option under it would take its pointed-at colours.
        window.MouseMove(new Point(1, 1));
        var box = Box(window, "Protocol");
        box.IsDropDownOpen = true;
        Dispatch();

        // The list opens with the picked option focused but no ring. Down, then Up, comes back to it by arrow key:
        // that moves focus without picking, and draws the ring.
        Press(window, Key.Down, PhysicalKey.ArrowDown);
        Press(window, Key.Up, PhysicalKey.ArrowUp);
        var item = box.ContainerFromIndex(box.SelectedIndex).ShouldBeOfType<ComboBoxItem>();
        item.IsSelected.ShouldBeTrue();
        foreach (var variant in EachTheme(window, vm))
        {
            var face = Named<ContentPresenter>(item, "PART_ContentPresenter");
            ColorOf(face.Background).ShouldBe(Token(window, "Gs.Accent", variant));
            ColorOf(face.Foreground).ShouldBe(Token(window, "Gs.OnAccent", variant));
            AssertFocusRing(item, variant);
            Snapshot(window, $"{variant}-English-settings-drop-down");
        }
    });

    /// <summary>A Matrix-III NFC with HID analysis on, which it does not show: every write turns it off.</summary>
    [Fact]
    public Task The_open_time_takes_steps_of_100_ms_and_the_review_shows_what_every_write_sets() => Run(temp =>
    {
        var reader = new SimReader("01 00 01 0F", "01 00 02 00 00 0A 00 00 00");
        var (window, _) = Connected(temp, reader);
        var time = Number(window, "Open time");

        foreach (var refused in new[] { 1550m, 0m })
        {
            time.Value = refused;
            Dispatcher.UIThread.RunJobs();
            Texts(Named<ItemsControl>(window, "Rows")).ShouldContain("Use 100 to 6553500 ms, in steps of 100.");
            Named<Button>(window, "Review").IsEffectivelyEnabled.ShouldBeFalse();
        }

        time.Value = 1500;
        Dispatcher.UIThread.RunJobs();
        Click(window, Named<Button>(window, "Review"));

        Rows(window, "Asked").ShouldBe(["Open time", "1000 ms", "1500 ms"]);
        Rows(window, "Also").ShouldBe(["HID size analysis", "On", "Off"]);

        // The fields asked for stand out; those the write sets besides are muted.
        var (asked, also) = (RowBlocks(window, "Asked"), RowBlocks(window, "Also"));
        new[] { asked[0], asked[2] }.ShouldAllBe(t => t.FontWeight == FontWeight.SemiBold);
        also.ShouldAllBe(t => Equals(t.Foreground, also[1].Foreground));
        also.ShouldAllBe(t => t.FontWeight == FontWeight.Normal);
        also[0].Foreground.ShouldNotBe(asked[0].Foreground);
        Click(window, Named<Button>(window, "Apply"));
        Said(window, "Headline").ShouldBe("The reader holds the new settings.");
    });

    [Fact]
    public Task A_desktop_reader_offers_nothing_to_change() => Run(temp =>
    {
        var (window, _, _) = Connect(temp, new SimReader("01 00 01 0A"));
        ShowSettings(window);

        Named<NoticeCard>(window, "Unsupported").IsEffectivelyVisible.ShouldBeTrue();
        Named<StackPanel>(window, "Edit").IsEffectivelyVisible.ShouldBeFalse();
    });

    [Fact]
    public Task A_refused_parameter_read_says_so_and_offers_another_read() => Run(temp =>
    {
        var (window, ports) = Connected(temp, new SimReader { ReadStatus = 0x02 });

        Named<NoticeCard>(window, "ReadNote").IsEffectivelyVisible.ShouldBeTrue();
        Texts(Named<NoticeCard>(window, "ReadNote"))[0].ShouldStartWith(
            "The reader refused to give its settings.");
        Named<NoticeCard>(window, "Unsupported").IsEffectivelyVisible.ShouldBeFalse();

        ports.Reader.ReadStatus = 0x55;
        Click(window, Named<Button>(window, "ReadNoteAgain"));

        Named<NoticeCard>(window, "ReadNote").IsEffectivelyVisible.ShouldBeFalse();
        Named<StackPanel>(window, "Edit").IsEffectivelyVisible.ShouldBeTrue();
    });

    [Fact]
    public Task Another_reader_on_the_converter_drops_the_edits_and_the_undo() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));
        Click(window, Named<Button>(window, "Apply"));
        Named<Button>(window, "Undo").IsEffectivelyVisible.ShouldBeTrue();

        ports.Reader.Identity = "0E 00 00 01";
        ReadAgain(window);

        Named<Border>(window, "ResultCard").IsEffectivelyVisible.ShouldBeFalse();
        Named<Button>(window, "Review").IsEffectivelyEnabled.ShouldBeFalse();
        Named<TextBlock>(window, "PART_Subtitle").Text.ShouldBe("Matrix-II MF-I · Firmware 0.0.14");
    });

    [Fact]
    public Task Reading_the_same_reader_again_keeps_the_edits() => Run(temp =>
    {
        var (window, _) = Connected(temp);
        Pick(window, "Protocol", "Wiegand 26");

        ReadAgain(window);

        Selected(window, "Protocol").ShouldBe("Wiegand 26");
        Named<Button>(window, "Review").IsEffectivelyEnabled.ShouldBeTrue();
    });

    [Fact]
    public Task A_failed_read_after_a_change_asks_for_another_read_before_undo() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        ports.Reader.AfterWrite = r => r.GarbleReads = true;
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));

        Click(window, Named<Button>(window, "Apply"));

        Said(window, "Headline").ShouldBe(
            "The reader accepted the change, but reading it back failed, so it is not confirmed.");
        Marks(window, "Headline").ShouldBeEmpty();
        Named<NoticeCard>(window, "Stale").IsEffectivelyVisible.ShouldBeTrue();
        Named<Button>(window, "Undo").IsEffectivelyVisible.ShouldBeFalse();

        ports.Reader.GarbleReads = false;
        Click(window, Named<Button>(window, "ReadAgain"));

        Named<NoticeCard>(window, "Stale").IsEffectivelyVisible.ShouldBeFalse();
        Named<Button>(window, "Undo").IsEffectivelyVisible.ShouldBeTrue();
        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
    });

    /// <summary>The button theme's states: Review greyed until a change, then signal yellow.</summary>
    [Fact]
    public Task Review_looks_off_until_something_changes_then_turns_yellow() => Run(temp =>
    {
        var (window, _) = Connected(temp);
        var review = Named<Button>(window, "Review");

        review.IsEffectivelyEnabled.ShouldBeFalse();
        ColorOf(review.Background).ShouldBe(Token(window, "Gs.Border", ThemeVariant.Light));
        ColorOf(review.Foreground).ShouldBe(Token(window, "Gs.Muted", ThemeVariant.Light));
        Pick(window, "Protocol", "Wiegand 26");

        review.IsEffectivelyEnabled.ShouldBeTrue();
        ColorOf(review.Background).ShouldBe(Token(window, "Gs.Signal", ThemeVariant.Light));
        ColorOf(review.Foreground).ShouldBe(Token(window, "Gs.OnSignal", ThemeVariant.Light));
    });

    [Fact]
    public Task A_read_back_that_differs_lists_the_fields() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        ports.Reader.StoresInstead = "01 0A 00 00 9C";
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));

        Click(window, Named<Button>(window, "Apply"));

        Said(window, "Headline").ShouldStartWith("The reader took the change, but");
        Marks(window, "Headline").ShouldBe(["bad"]);
        var differs = Rows(window, "Differs");
        differs.Take(3).ShouldBe(["Protocol", "Wiegand 26", "Wiegand 34"]);
        differs.ShouldContain("Interface");
    });

    [Fact]
    public Task Apply_while_another_operation_runs_sends_nothing_and_says_so() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);
        ShowSettings(window);
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));
        var gate = new TaskCompletionSource();
        ports.Reader.Gate = gate.Task;
        var reading = vm.Reader.ReadAsync();

        ((SettingsPageViewModel)vm.SettingsNav.Page).ApplyCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Named<TextBlock>(window, "SettingsNotice").Text.ShouldBe(
            "Another operation was running, so nothing was sent. Try again when it finishes.");
        gate.SetResult();
        Dispatcher.UIThread.RunJobs();
        reading.IsCompleted.ShouldBeTrue();
        ports.Reader.Commands.ShouldNotContain(Command.WriteParams);

        // The read found the reader as reviewed, so the review is still there to apply, and trying again works.
        ports.Reader.Gate = null;
        Click(window, Named<Button>(window, "Apply"));

        Said(window, "Headline").ShouldBe("The reader holds the new settings.");
        Named<TextBlock>(window, "SettingsNotice").Text.ShouldBeNull();
        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
    });

    [Fact]
    public Task An_undo_review_dropped_by_a_new_read_leaves_no_edits_behind() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));
        Click(window, Named<Button>(window, "Apply"));
        Click(window, Named<Button>(window, "Undo"));

        ports.Reader.Store("01 02 00 00 A4");
        ReadAgain(window);

        Named<ReviewCard>(window, "ReviewCard").IsEffectivelyVisible.ShouldBeFalse();
        Click(window, Named<Button>(window, "Done"));
        Named<Button>(window, "Review").IsEffectivelyEnabled.ShouldBeFalse();
        Selected(window, "Protocol").ShouldBe("Wiegand 34");
    });

    /// <summary>The reader held an open time of 0, which the compatible write cannot send: undo skips it.</summary>
    [Fact]
    public Task Undo_sets_back_what_it_can_and_says_what_stays() => Run(temp =>
    {
        var (window, ports) = Connected(temp, new SimReader("01 00 01 0F", "01 00 00 00 00 00 00 00 00"));
        Pick(window, "Protocol", "Wiegand 26");
        var time = Number(window, "Open time");
        time.Value = 1500;
        Dispatcher.UIThread.RunJobs();
        Click(window, Named<Button>(window, "Review"));
        Click(window, Named<Button>(window, "Apply"));

        Click(window, Named<Button>(window, "Undo"));

        Named<ReviewCard>(window, "ReviewCard").IsEffectivelyVisible.ShouldBeTrue();
        Rows(window, "Asked").ShouldBe(["Protocol", "Wiegand 26", "Factory settings"]);
        Named<TextBlock>(window, "SettingsNotice").Text.ShouldStartWith(
            "Undo cannot set everything back");

        Click(window, Named<Button>(window, "Apply"));

        Said(window, "Headline").ShouldBe("The reader holds the new settings.");
        Named<TextBlock>(window, "SettingsNotice").Text.ShouldBeNull();
        ports.Reader.Commands.Count(c => c == Command.WriteParams).ShouldBe(2);
        Click(window, Named<Button>(window, "Done"));
        Selected(window, "Protocol").ShouldBe("Factory settings");
        Number(window, "Open time").Value.ShouldBe(1500m);
    });

    [Fact]
    public Task Edits_made_for_one_reader_are_dropped_when_another_is_read() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        Pick(window, "Protocol", "Wiegand 26");

        ports.Reader.Identity = "0E 00 00 01";
        ReadAgain(window);

        Named<Button>(window, "Review").IsEffectivelyEnabled.ShouldBeFalse();
        Selected(window, "Protocol").ShouldBe("Factory settings");
    });

    /// <summary>The read after the refused change comes while it is applied: it must still drop the edits.</summary>
    [Fact]
    public Task A_reader_swapped_between_review_and_apply_gets_nothing_and_keeps_no_edits() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));
        ports.Reader.Identity = "0E 00 00 01";

        Click(window, Named<Button>(window, "Apply"));

        Said(window, "Headline").ShouldBe("Nothing was sent.");
        ports.Reader.Commands.ShouldNotContain(Command.WriteParams);
        Click(window, Named<Button>(window, "Done"));
        Named<Button>(window, "Review").IsEffectivelyEnabled.ShouldBeFalse();
        Selected(window, "Protocol").ShouldBe("Factory settings");
    });

    [Theory]
    [InlineData(0, "The reader refused the change and holds what it held before.", false, false)]
    [InlineData(1, "The reader refused the change, yet its settings changed. Check them.", true, true)]
    [InlineData(2, "The reader refused the change, and reading it back failed.", false, false)]
    public Task A_refused_change_says_how_and_offers_undo_only_when_something_changed(
        int how, string headline, bool undo, bool bad) => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        ports.Reader.WriteStatus = 0x02;
        ports.Reader.StoresWrites = how == 1;
        if (how == 2)
        {
            ports.Reader.AfterWrite = r => r.ReadStatus = 0x02;
        }

        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));
        Click(window, Named<Button>(window, "Apply"));

        Said(window, "Headline").ShouldStartWith(headline);
        Marks(window, "Headline").ShouldBe(bad ? ["bad"] : []);
        Named<Button>(window, "Undo").IsEffectivelyVisible.ShouldBe(undo);
        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
    });

    [Fact]
    public Task Undo_after_a_change_that_did_not_take_has_nothing_to_undo() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        ports.Reader.StoresInstead = "01 00 00 00 A6";
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));
        Click(window, Named<Button>(window, "Apply"));

        Click(window, Named<Button>(window, "Undo"));

        Named<TextBlock>(window, "SettingsNotice").Text.ShouldStartWith("Nothing to undo");
        Named<ReviewCard>(window, "ReviewCard").IsEffectivelyVisible.ShouldBeFalse();
        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
    });

    /// <summary>The reader kept its protocol but set a bit no setting uses: undo cannot clear it.</summary>
    [Fact]
    public Task A_bit_no_setting_uses_is_hidden_from_the_result_and_cannot_be_undone() => Run(temp =>
    {
        var (window, ports) = Connected(temp);
        ports.Reader.StoresInstead = "01 00 00 08 9E";
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));
        Click(window, Named<Button>(window, "Apply"));

        Rows(window, "Differs").ShouldBe(["Protocol", "Wiegand 26", "Factory settings"]);
        Texts(Named<Border>(window, "ResultCard")).ShouldContain(
            "Some bits no setting uses read back differently; technical details list them.");
        Click(window, Named<Button>(window, "Undo"));

        Named<TextBlock>(window, "SettingsNotice").Text.ShouldStartWith(
            "Undo cannot bring the earlier settings back");
        Named<ReviewCard>(window, "ReviewCard").IsEffectivelyVisible.ShouldBeFalse();
    });

    /// <summary>The compatible write sends an open time of 0 as 100 ms, so undo cannot go back to 0.</summary>
    [Fact]
    public Task Undo_never_stages_an_open_time_of_0() => Run(temp =>
    {
        var (window, ports) = Connected(temp, new SimReader("01 00 01 0F", "01 00 00 00 00 00 00 00 00"));
        var time = Number(window, "Open time");
        time.Value = 1500;
        Dispatcher.UIThread.RunJobs();
        Click(window, Named<Button>(window, "Review"));
        Click(window, Named<Button>(window, "Apply"));

        Click(window, Named<Button>(window, "Undo"));

        Named<TextBlock>(window, "SettingsNotice").Text.ShouldStartWith(
            "Undo cannot bring the earlier settings back");
        Named<ReviewCard>(window, "ReviewCard").IsEffectivelyVisible.ShouldBeFalse();
        ports.Reader.Commands.Where(c => c == Command.WriteParams).ShouldHaveSingleItem();
    });

    /// <summary>The option a list setting shows.</summary>
    private static string? Selected(Window window, string caption) =>
        (Box(window, caption).SelectedItem as Choice)?.Label;

    /// <summary>Reads the reader again from the reader page, then comes back.</summary>
    private static void ReadAgain(Window window)
    {
        ShowReader(window);
        Click(window, Named<Button>(window, "ReadAgain"));
        ShowSettings(window);
    }

    /// <summary>The app with a simulated reader connected (a Matrix-II unless given), on the settings page.</summary>
    private (Window Window, FakeReaderPorts Ports) Connected(TempFolder temp, SimReader? reader = null)
    {
        var (window, _, ports) = Connect(temp, reader);
        ShowSettings(window);
        return (window, ports);
    }
}
