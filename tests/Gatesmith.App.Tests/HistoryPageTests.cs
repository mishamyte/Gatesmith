namespace Gatesmith.App.Tests;

using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Gatesmith.App.Controls;
using Gatesmith.App.Localization;
using Gatesmith.App.ViewModels;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The history page in a headless window: this session's changes as they were recorded, earlier sessions in the
/// archive, one opened as a timeline and exported as a zip file, in the language of the moment.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class HistoryPageTests(UiSession ui) : UiTest(ui)
{
    [Fact]
    public Task Before_any_reader_both_tabs_say_there_is_nothing_yet() => Run(temp =>
    {
        var (window, _) = Open(temp);
        ShowHistory(window);

        Named<TextBlock>(window, "Started").Text.ShouldBe("No reader was connected yet.");
        Named<TextBlock>(window, "NoChanges").IsEffectivelyVisible.ShouldBeTrue();

        Click(window, Radio(window, "Archive"));

        Named<TextBlock>(window, "NoSessions").IsEffectivelyVisible.ShouldBeTrue();
        Named<StackPanel>(window, "ThisSession").IsEffectivelyVisible.ShouldBeFalse();
    });

    [Fact]
    public Task A_change_shows_in_this_session_with_its_reader_and_how_it_ended() => Run(temp =>
    {
        var (window, _, _) = Connect(temp);
        ChangeProtocol(window);
        ShowHistory(window);

        var changes = Texts(Named<ItemsControl>(window, "Changes"));
        changes.ShouldContain("Settings changed");
        changes.ShouldContain("Verified");
        changes.ShouldContain(t => t!.StartsWith("Matrix-II", StringComparison.Ordinal));
        changes.ShouldContain(t => t!.StartsWith("Protocol: ", StringComparison.Ordinal));
        changes.ShouldNotContain(t => t!.Contains("reply 55", StringComparison.Ordinal));
        Named<TextBlock>(window, "NoChanges").IsEffectivelyVisible.ShouldBeFalse();
        Named<TextBlock>(window, "Started").Text.ShouldStartWith("Started at ");
        Snapshot(window, "Light-English-history-session");

        Click(window, Radio(window, "Archive"));
        Named<TextBlock>(window, "NoSessions").IsEffectivelyVisible.ShouldBeTrue();
    });

    /// <summary>
    /// A session this run ended is in the archive at once, so it can be exported without restarting the app (on a
    /// phone, rarely); the open one is not.
    /// </summary>
    [Fact]
    public Task A_session_this_run_ended_is_in_the_archive_and_the_open_one_is_not() => Run(temp =>
    {
        var (window, _, _) = Connect(temp);
        ChangeProtocol(window);
        ShowHistory(window);
        Click(window, Radio(window, "Archive"));
        Named<TextBlock>(window, "NoSessions").IsEffectivelyVisible.ShouldBeTrue();

        ShowReader(window);
        Click(window, Named<Button>(window, "Disconnect"));
        ShowHistory(window);
        Click(window, Radio(window, "Archive"));

        Texts(Named<ItemsControl>(window, "Sessions")).ShouldContain("Changes: 1");
        OpenOnlySession(window);
        Named<Button>(window, "Export").IsEffectivelyVisible.ShouldBeTrue();
    });

    [Fact]
    public Task Recorded_changes_read_in_the_language_of_the_moment() => Run(temp =>
    {
        var (window, _, _) = Connect(temp);
        ChangeProtocol(window);
        ShowPreferences(window);
        Click(window, Radio(window, "Українська"));
        ShowHistory(window);

        var changes = Texts(Named<ItemsControl>(window, "Changes"));
        changes.ShouldContain(Localizer.Instance["Write_Params"]);
        var protocol = Localizer.Instance["Field_Protocol"] + ": ";
        changes.ShouldContain(t => t!.StartsWith(protocol, StringComparison.Ordinal));
    });

    [Fact]
    public Task An_earlier_session_opens_as_a_timeline_and_exports_as_one_file() => Run(temp =>
    {
        var (first, _, _) = Connect(temp);
        ChangeProtocol(first);
        Click(first, Named<RadioButton>(first, "ReaderButton"));
        Click(first, Named<Button>(first, "Disconnect"));
        first.Close();

        var platform = new FakePlatform { SaveTo = temp.File("session.zip") };
        var (window, vm) = Open(temp, keepSaved: true, platform: platform);
        ShowHistory(window);
        Named<TextBlock>(window, "NoChanges").IsEffectivelyVisible.ShouldBeTrue();
        Click(window, Radio(window, "Archive"));

        var sessions = Texts(Named<ItemsControl>(window, "Sessions"));
        sessions.ShouldContain("Changes: 1");
        sessions.ShouldContain("Verified");
        sessions.ShouldContain("Matrix-II MF-I");
        Snapshot(window, "Light-English-history-archive");

        OpenOnlySession(window);

        var history = (HistoryPageViewModel)vm.HistoryNav.Page;
        history.Timeline.Select(r => r.Title).ShouldBe(
            ["Session started", "Reader read", "Settings saved before a change", "Settings changed", "Reader read",
                "Session ended"]);
        var timeline = Texts(Named<ItemsControl>(window, "Timeline"));
        timeline.ShouldContain("Verified");
        timeline.ShouldNotContain(t => t!.StartsWith("1C", StringComparison.Ordinal));

        vm.Preferences.SetTechnical(true);
        Dispatch();
        Texts(Named<ItemsControl>(window, "Timeline")).ShouldContain(
            t => t!.Contains("reply 55", StringComparison.Ordinal));
        Snapshot(window, "Light-English-history-opened");

        Click(window, Named<Button>(window, "Export"));

        Named<TextBlock>(window, "Exported").Text.ShouldBe($"Saved: {platform.SaveTo}");
        using (var zip = ZipFile.OpenRead(platform.SaveTo!))
        {
            zip.Entries.ShouldContain(e => e.Name == SessionFiles.Steps);
            zip.Entries.ShouldContain(e => e.Name == "traffic.jsonl");
        }

        Click(window, Named<Button>(window, "Back"));
        Named<StackPanel>(window, "Archive").IsEffectivelyVisible.ShouldBeTrue();
    });

    [Fact]
    public Task Export_replaces_a_file_the_user_chose_to_replace_and_does_nothing_when_cancelled() => Run(temp =>
    {
        var target = temp.File("old.zip");
        File.WriteAllText(target, "not a zip");
        var platform = new FakePlatform();
        var window = OpenArchivedSession(temp, platform);

        Click(window, Named<Button>(window, "Export"));

        platform.Suggested.Where(n => n.StartsWith("gatesmith-", StringComparison.Ordinal)).ShouldHaveSingleItem();
        Named<TextBlock>(window, "Exported").IsVisible.ShouldBeFalse();

        platform.SaveTo = target;
        Click(window, Named<Button>(window, "Export"));

        using var zip = ZipFile.OpenRead(target);
        zip.Entries.ShouldContain(e => e.Name == SessionFiles.Steps);
        Directory.GetFiles(temp.Path, "*.zip").ShouldHaveSingleItem();
    });

    [Fact]
    public Task Restore_stages_the_change_back_on_the_settings_page_for_review() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);
        ChangeProtocol(window);
        ShowHistory(window);

        Click(window, RestoreButton(window, "Changes"));

        vm.Current.ShouldBeSameAs(vm.SettingsNav.Page);
        var review = Texts(Named<ReviewCard>(window, "ReviewCard"));
        review.ShouldContain("Review going back to the earlier settings");
        Texts(Named<ItemsControl>(window, "Asked")).ShouldBe(["Protocol", "Wiegand 26", "Factory settings"]);
        ports.Reader!.Commands.Where(c => c == 0x1C).ShouldHaveSingleItem();

        Click(window, Named<Button>(window, "Apply"));
        ShowHistory(window);

        var history = (HistoryPageViewModel)vm.HistoryNav.Page;
        history.Changes.Select(r => r.Title).ShouldBe(["Settings restored", "Settings changed"]);
        ports.Reader.Commands.Count(c => c == 0x1C).ShouldBe(2);
        Protocol.Hex.Format(vm.Reader.Last!.Params!.Raw).ShouldBe("01 00 00 00 A6");
    });

    [Fact]
    public Task Restore_asks_first_when_the_reader_holds_something_else() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);
        ChangeProtocol(window);
        ports.Reader!.Store("01 02 00 00 A4");
        ShowReader(window);
        Click(window, Named<Button>(window, "ReadAgain"));
        ShowHistory(window);

        Click(window, RestoreButton(window, "Changes"));

        vm.Current.ShouldBeSameAs(vm.HistoryNav.Page);
        Named<NoticeCard>(window, "Confirm").IsEffectivelyVisible.ShouldBeTrue();
        Click(window, Named<Button>(window, "Cancel"));
        Named<NoticeCard>(window, "Confirm").IsEffectivelyVisible.ShouldBeFalse();

        Click(window, RestoreButton(window, "Changes"));
        Click(window, Named<Button>(window, "GoOn"));

        vm.Current.ShouldBeSameAs(vm.SettingsNav.Page);
        Named<ReviewCard>(window, "ReviewCard").IsEffectivelyVisible.ShouldBeTrue();
    });

    [Fact]
    public Task Restore_needs_the_reader_the_settings_were_saved_from() => Run(temp =>
    {
        var (first, _, _) = Connect(temp);
        ChangeProtocol(first);
        Click(first, Named<RadioButton>(first, "ReaderButton"));
        Click(first, Named<Button>(first, "Disconnect"));
        first.Close();

        var ports = new FakeReaderPorts(FakeReaderPorts.Z397) { Reader = new SimReader(SimReader.Cpz2) };
        var (window, vm) = Open(temp, keepSaved: true, ports: ports);
        ShowHistory(window);
        Click(window, Radio(window, "Archive"));
        OpenOnlySession(window);

        Click(window, RestoreButton(window, "Timeline"));
        Named<TextBlock>(window, "HistoryNotice").Text.ShouldStartWith(
            "Connect and read the reader first");

        ShowReader(window);
        Click(window, Named<Button>(window, "Connect"));
        ShowHistory(window);
        Click(window, RestoreButton(window, "Timeline"));

        Named<TextBlock>(window, "HistoryNotice").Text.ShouldStartWith(
            "The connected reader is not the model");
        vm.Current.ShouldBeSameAs(vm.HistoryNav.Page);
        ports.Reader!.Commands.ShouldNotContain((byte)0x1C);
    });

    [Fact]
    public Task The_folders_an_older_gatesmith_kept_are_copied_in_once_and_left_in_place() => Run(temp =>
    {
        var old = Directory.CreateDirectory(Path.Combine(temp.Path, "backups")).FullName;
        var device = DeviceInfo.TryDecode(Hex.Parse("0F 00 00 01"))!;
        var backup = Backup.Create(
            device, new ParamBlock(Hex.Parse("01 00 00 00 A6")), "older", DateTimeOffset.Now.AddDays(-1));
        var file = Path.Combine(old, "20261201-100000-model1.json");
        File.WriteAllText(file, backup.ToJson());

        var (window, _) = Open(temp);
        ShowHistory(window);
        Click(window, Radio(window, "Archive"));

        Named<TextBlock>(window, "Imported").Text.ShouldStartWith(
            "Copied in from the folders an older Gatesmith kept: sessions 1, saved settings 1.");
        Texts(Named<ItemsControl>(window, "Sessions")).ShouldContain("Copied in");
        File.Exists(file).ShouldBeTrue();

        ShowReader(window);
        ShowHistory(window);
        Named<ItemsControl>(window, "Sessions").GetVisualDescendants().OfType<Button>().ShouldHaveSingleItem();
    });

    [Fact]
    public Task Nothing_is_copied_in_while_an_old_file_cannot_be_read() => Run(temp =>
    {
        var old = Directory.CreateDirectory(Path.Combine(temp.Path, "backups")).FullName;
        var file = Path.Combine(old, "locked.json");
        File.WriteAllText(file, "{}");
        var (window, _) = Open(temp);

        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            ShowHistory(window);
            Click(window, Radio(window, "Archive"));
        }

        Named<TextBlock>(window, "ImportSkipped").Text.ShouldStartWith(
            "Some files an older Gatesmith kept");
        Named<SelectableTextBlock>(window, "SkippedFiles").Text.ShouldStartWith("backups/locked.json");
        Named<TextBlock>(window, "NoSessions").IsEffectivelyVisible.ShouldBeTrue();
        File.Exists(file).ShouldBeTrue();
    });

    [Fact]
    public Task Going_on_checks_the_reader_again_and_a_new_visit_asks_afresh() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);
        ChangeProtocol(window);
        ports.Reader!.Store("01 02 00 00 A4");
        ShowReader(window);
        Click(window, Named<Button>(window, "ReadAgain"));
        ShowHistory(window);
        Click(window, RestoreButton(window, "Changes"));
        Named<NoticeCard>(window, "Confirm").IsEffectivelyVisible.ShouldBeTrue();

        // Another firmware is read while the question is open: going on stages nothing.
        ports.Reader.Identity = "10 00 00 01";
        _ = vm.Reader.ReadAsync();
        Dispatch();
        Click(window, Named<Button>(window, "GoOn"));

        vm.Current.ShouldBeSameAs(vm.HistoryNav.Page);
        Named<TextBlock>(window, "HistoryNotice").Text.ShouldStartWith(
            "The connected reader is not the model");
        Named<NoticeCard>(window, "Confirm").IsEffectivelyVisible.ShouldBeFalse();

        // A question left open is dropped when the page is shown again.
        ports.Reader.Identity = "0F 00 00 01";
        ShowReader(window);
        Click(window, Named<Button>(window, "ReadAgain"));
        ShowHistory(window);
        Click(window, RestoreButton(window, "Changes"));
        ShowReader(window);
        ShowHistory(window);

        Named<NoticeCard>(window, "Confirm").IsEffectivelyVisible.ShouldBeFalse();
        ((SettingsPageViewModel)vm.SettingsNav.Page).IsReviewing.ShouldBeFalse();
        ports.Reader.Commands.Where(c => c == 0x1C).ShouldHaveSingleItem();
    });

    [Fact]
    public Task A_change_left_unconfirmed_warns_and_restore_asks_first() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);
        ports.Reader!.GarbleWrites = true;
        ChangeProtocol(window);
        ShowHistory(window);

        var row = ((HistoryPageViewModel)vm.HistoryNav.Page).Changes.ShouldHaveSingleItem();
        row.Badge.ShouldBe("Not confirmed");
        row.Tone.ShouldBe(Tone.Warn);
        Click(window, RestoreButton(window, "Changes"));

        // The reader holds what was sent, but the record cannot say so: no read-back.
        Named<NoticeCard>(window, "Confirm").IsEffectivelyVisible.ShouldBeTrue();
        Named<NoticeCard>(window, "Confirm").Text.ShouldStartWith("The record does not say");
    });

    [Fact]
    public Task A_write_still_running_is_not_called_unfinished_and_shows_once_it_ends() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);
        Click(window, Named<RadioButton>(window, "SettingsButton"));
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));
        var gate = new TaskCompletionSource();
        ports.Reader!.Gate = gate.Task;
        Click(window, Named<Button>(window, "Apply"));
        ShowHistory(window);

        var history = (HistoryPageViewModel)vm.HistoryNav.Page;
        history.Changes.ShouldBeEmpty();
        gate.SetResult();
        Dispatch();

        history.Changes.ShouldHaveSingleItem().Title.ShouldBe("Settings changed");
        Texts(Named<ItemsControl>(window, "Changes")).ShouldContain("Verified");
    });

    [Fact]
    public Task A_session_that_closed_after_its_backup_sent_nothing() => Run(temp =>
    {
        var store = new SessionStore(temp.Path);
        var cli = store.Start("write", "COM11");
        cli.SaveBackup(Backup.Create(
            DeviceInfo.TryDecode(Hex.Parse("0F 00 00 01"))!,
            new ParamBlock(Hex.Parse("01 00 00 00 A6")),
            "cli",
            DateTimeOffset.Now));
        cli.Closed(130, null);
        var (window, vm) = Open(temp);
        ShowHistory(window);
        Click(window, Radio(window, "Archive"));

        Texts(Named<ItemsControl>(window, "Sessions")).ShouldNotContain("Unfinished");
        OpenOnlySession(window);
        ((HistoryPageViewModel)vm.HistoryNav.Page).Timeline.ShouldNotContain(r => r.IsWrite);
    });

    [Fact]
    public Task An_open_sessions_problem_stays_with_it_and_not_on_other_tabs() => Run(temp =>
    {
        var (first, _, _) = Connect(temp);
        Click(first, Named<Button>(first, "Disconnect"));
        first.Close();
        var steps = temp.StepsFile();
        File.AppendAllText(steps, "{ not json\n");
        var (window, _) = Open(temp, keepSaved: true);
        ShowHistory(window);
        Click(window, Radio(window, "Archive"));
        OpenOnlySession(window);

        const string Unreadable = "Some steps of the record could not be read, so they are left out here.";
        Named<TextBlock>(window, "Problem").Text.ShouldBe(Unreadable);
        ShowReader(window);
        ShowHistory(window);
        Named<TextBlock>(window, "Problem").Text.ShouldBe(Unreadable);

        Click(window, Named<Button>(window, "Back"));
        Named<TextBlock>(window, "Problem").Text.ShouldBeNull();
        Click(window, Radio(window, "This session"));
        Named<TextBlock>(window, "Problem").Text.ShouldBeNull();
    });

    [Fact]
    public Task A_write_the_record_stopped_before_noting_still_shows_with_its_backup() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);
        using var steps = ReadOnlyFile.Later(temp.StepsFile());
        ports.Reader!.AfterWrite = _ => steps.Take();
        ChangeProtocol(window);
        ShowHistory(window);

        var row = ((HistoryPageViewModel)vm.HistoryNav.Page).Changes.ShouldHaveSingleItem();
        row.Title.ShouldBe("A change that may not have finished");
        row.Badge.ShouldBe("Unfinished");
        Click(window, RestoreButton(window, "Changes"));
        Named<NoticeCard>(window, "Confirm").IsEffectivelyVisible.ShouldBeTrue();
        Click(window, Named<Button>(window, "GoOn"));
        vm.Current.ShouldBeSameAs(vm.SettingsNav.Page);
    });

    [Fact]
    public Task Export_to_a_document_with_no_local_path_writes_the_zip_into_it() => Run(temp =>
    {
        using var document = new MemoryStream();
        var platform = new FakePlatform { Document = () => document };
        var window = OpenArchivedSession(temp, platform);

        Click(window, Named<Button>(window, "Export"));

        Named<TextBlock>(window, "Exported").Text.ShouldBe($"Saved: {platform.Suggested.Single()}");
        using (var zip = new ZipArchive(new MemoryStream(document.ToArray())))
        {
            zip.Entries.ShouldContain(e => e.Name == SessionFiles.Steps);
        }

        platform.Discarded.ShouldBeFalse();
    });

    /// <summary>
    /// A failed export into a document says so and discards the document, opened only once the zip is whole (so a
    /// session that cannot be read leaves a file the user chose to replace as it was); a document that cannot be
    /// removed is named as left.
    /// </summary>
    [Theory]
    [InlineData("open", false)]
    [InlineData("zip", false)]
    [InlineData("copy", true)]
    public Task Export_into_a_document_that_fails_says_so_and_discards_it(string fails, bool opened) => Run(temp =>
    {
        var platform = new FakePlatform
        {
            Document = () => fails == "copy" ? new BrokenStream() : new MemoryStream(),
            DocumentFails = fails == "open" ? new IOException("grant lost") : null,
        };
        var window = OpenArchivedSession(temp, platform);
        if (fails == "zip")
        {
            Directory.Delete(Directory.GetDirectories(Path.Combine(temp.Path, "sessions")).Single(), recursive: true);
        }

        Click(window, Named<Button>(window, "Export"));

        Named<TextBlock>(window, "Problem").Text.ShouldBe("The session could not be exported.");
        Named<TextBlock>(window, "Exported").IsVisible.ShouldBeFalse();
        platform.Discarded.ShouldBeTrue();
        platform.Opens.ShouldBe(opened ? 1 : 0);

        platform.DiscardFails = true;
        Click(window, Named<Button>(window, "Export"));
        Named<TextBlock>(window, "Problem").Text.ShouldStartWith(
            "The session could not be exported, and the unfinished file");
    });

    [Fact]
    public Task Export_that_cannot_go_where_chosen_says_so_and_keeps_the_old_file() => Run(temp =>
    {
        var target = temp.File("old.zip");
        File.WriteAllText(target, "not a zip");
        var platform = new FakePlatform { NotLocal = true };
        var window = OpenArchivedSession(temp, platform);

        Click(window, Named<Button>(window, "Export"));
        Named<TextBlock>(window, "Problem").Text.ShouldStartWith(
            "Gatesmith cannot save to that place.");

        (platform.NotLocal, platform.SaveTo) = (false, target);
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Click(window, Named<Button>(window, "Export"));
        }

        Named<TextBlock>(window, "Problem").Text.ShouldBe("The session could not be exported.");
        Named<TextBlock>(window, "Exported").IsVisible.ShouldBeFalse();
        File.ReadAllText(target).ShouldBe("not a zip");
        Directory.GetFiles(temp.Path, "*.zip").ShouldBe([target]);
    });

    /// <summary>On a phone the lists are small cards: no table heads, and the words get the width.</summary>
    [Fact]
    public Task A_change_read_back_otherwise_is_red_here_and_on_the_reader_page() => Run(temp =>
    {
        var (window, _, ports) = Connect(temp);
        ports.Reader.StoresInstead = "01 0A 00 00 9C";
        ChangeProtocol(window);
        Marks(window, "Headline").ShouldBe(["bad"]);

        ShowHistory(window);
        Tones(Named<ItemsControl>(window, "Changes")).ShouldBe(["bad"]);
        ShowReader(window);
        Tones(Named<ItemsControl>(window, "RecentChanges")).ShouldBe(["bad"]);
    });

    [Fact]
    public Task On_a_phone_a_change_card_shows_its_fields_and_restores_them() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp);
        ChangeProtocol(window);
        Resize(window, 400);
        Click(window, Named<RadioButton>(window, "HistoryTab"));

        Texts(Named<ItemsControl>(window, "Changes")).ShouldContain("Protocol: Factory settings → Wiegand 26");
        Click(window, RestoreButton(window, "Changes"));

        vm.Current.ShouldBeSameAs(vm.SettingsNav.Page);
        Named<ReviewCard>(window, "ReviewCard").IsEffectivelyVisible.ShouldBeTrue();
    });

    [Fact]
    public Task On_a_phone_changes_sessions_and_the_timeline_are_cards() => Run(temp =>
    {
        var (first, _, _) = Connect(temp);
        ChangeProtocol(first);
        Resize(first, 400);
        Click(first, Named<RadioButton>(first, "HistoryTab"));
        AssertCard(first, "Changes", "Settings changed");
        Snapshot(first, "Light-English-compact-history-session");
        Click(first, Named<RadioButton>(first, "ReaderTab"));
        Click(first, Named<Button>(first, "Disconnect"));
        first.Close();

        var (window, _) = Open(temp, keepSaved: true);
        Resize(window, 400);
        Click(window, Named<RadioButton>(window, "HistoryTab"));
        Click(window, Radio(window, "Archive"));
        AssertCard(window, "Sessions", "Changes: 1");
        Snapshot(window, "Light-English-compact-history-archive");

        Named<TextBlock>(window, "Kept").Bounds.Height.ShouldBeGreaterThan(20, "the kept note wraps");

        OpenOnlySession(window);
        AssertCard(window, "Timeline", "Settings changed");
        var title = Named<TextBlock>(window, "OpenedTitle");
        title.Bounds.Width.ShouldBeGreaterThan(300, $"the date is {title.Bounds.Width} wide");
        Snapshot(window, "Light-English-compact-history-opened");
    });

    /// <summary>
    /// Reads in a row that found the same (the connect's, a wait for master mode's ten) are one line of the timeline,
    /// saying how many; the read that found the filters, which differs, has its own. The record keeps every read.
    /// </summary>
    [Fact]
    public Task Reads_in_a_row_that_found_the_same_are_one_line() => Run(temp =>
    {
        var (first, firstVm, ports) = Connect(temp, new SimReader());
        ShowFilters(first);
        Click(first, Named<Button>(first, "Wait"));
        for (var i = 0; i < FiltersPageViewModel.WaitSeconds; i++)
        {
            Until(firstVm.FiltersPage.WaitTickAsync());
        }

        ports.Reader.Filters = SimReader.DefaultFilters;
        Until(firstVm.Reader.ReadAsync());
        Until(firstVm.Reader.DisconnectAsync());
        first.Close();

        var (window, vm) = Open(temp, keepSaved: true);
        ShowHistory(window);
        Click(window, Radio(window, "Archive"));
        OpenOnlySession(window);

        var timeline = ((HistoryPageViewModel)vm.HistoryNav.Page).Timeline;
        var recorded = File.ReadLines(temp.StepsFile())
            .Count(l => l.Contains("\"kind\":\"reader\"", StringComparison.Ordinal));
        timeline.Select(r => r.Title).ShouldBe(["Session started", "Reader read", "Reader read", "Session ended"]);
        recorded.ShouldBeGreaterThan(2);
        timeline[1].Reads.ShouldBe(recorded - 1);
        timeline[1].Detail.ShouldNotBeNull().ShouldStartWith("Matrix-II MF-I");
        timeline[1].Detail.ShouldNotBeNull().ShouldContain($", {recorded - 1} times in a row (the last at ");
        timeline[2].Reads.ShouldBe(1);
        timeline[2].Detail.ShouldNotBeNull().ShouldNotContain("in a row");
        Snapshot(window, "Light-English-history-folded");
        Resize(window, 360);
        Snapshot(window, "Light-English-360-history-folded");
        Misfits(window).ShouldBeEmpty();
    });

    /// <summary>The tones of the badges shown in <paramref name="list"/>.</summary>
    /// <summary>
    /// Only reads next to each other that found the same fold: a refusal, a write (an update that put back the same
    /// firmware) or a read that found other settings keeps the reads on each side apart, and A, B, A stays three
    /// lines. A folded line is at its first read's time and names its last one's.
    /// </summary>
    [Fact]
    public Task Reads_fold_only_next_to_each_other() => Run(temp =>
    {
        const string Same = "28 0F 00 00 01; 2A 01 00 00 00 A6";
        const string OtherParams = "28 0F 00 00 01; 2A 01 02 00 00 A4";
        var t0 = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        SessionStep At(
            int s, StepKind kind, string technical = "", WriteKind? write = null, WriteOutcome? outcome = null) =>
            new(
                t0.AddSeconds(s),
                kind,
                string.Empty,
                kind == StepKind.ReaderRead ? "x" : string.Empty,
                write,
                [],
                outcome,
                null,
                string.Empty,
                technical);
        SessionStep[] steps =
        [
            At(0, StepKind.Opened),
            At(1, StepKind.ReaderRead, Same),
            At(4, StepKind.ReaderRead, Same),
            At(7, StepKind.ReaderRead, Same),
            At(8, StepKind.Refused),
            At(9, StepKind.ReaderRead, Same),
            At(10, StepKind.Sent, write: WriteKind.Firmware),
            At(11, StepKind.Result, write: WriteKind.Firmware, outcome: WriteOutcome.Applied),
            At(12, StepKind.ReaderRead, Same),
            At(13, StepKind.ReaderRead, OtherParams),
            At(14, StepKind.ReaderRead, Same),
            At(15, StepKind.Closed),
        ];
        var summary = new SessionSummary(
            "s",
            temp.Path,
            t0,
            t0.AddSeconds(15),
            "app",
            [],
            1,
            WriteKind.Firmware,
            WriteOutcome.Applied,
            false,
            0,
            false,
            0,
            string.Empty);

        var rows = HistoryRow.Of(new SessionRecord(summary, steps), false, () => false);

        rows.Select(r => r.Title).ShouldBe(
            ["Session started", "Reader read", "Not sent", "Reader read", "Firmware update", "Reader read",
                "Reader read", "Reader read", "Session ended"]);
        rows.Select(r => r.Reads).ShouldBe([1, 3, 1, 1, 1, 1, 1, 1, 1]);
        rows[1].Time.ShouldBe(t0.AddSeconds(1));
        var last = t0.AddSeconds(7).ToLocalTime().ToString("T", Localizer.Instance.Culture);
        rows[1].Detail.ShouldNotBeNull().ShouldEndWith($", 3 times in a row (the last at {last})");
        rows[3].Detail.ShouldNotBeNull().ShouldNotContain("in a row");
    });

    private static string[] Tones(Visual list) =>
        [.. list.GetVisualDescendants().OfType<Badge>().Where(b => b.IsEffectivelyVisible)
            .SelectMany(b => b.Classes.Where(c => c is "ok" or "warn" or "bad"))];

    /// <summary>The one Restore button shown in the list named <paramref name="list"/>.</summary>
    private static Button RestoreButton(Window window, string list) =>
        Named<ItemsControl>(window, list).GetVisualDescendants().OfType<Button>()
            .Single(b => b.IsEffectivelyVisible && b.Content is TextBlock { Text: "Restore settings before this" });

    /// <summary>The row of <paramref name="list"/> showing <paramref name="text"/> has room; no table head.</summary>
    private static void AssertCard(Window window, string list, string text)
    {
        var shown = Named<ItemsControl>(window, list).GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.IsEffectivelyVisible && t.Text == text);
        shown.Bounds.Width.ShouldBeGreaterThan(150, $"{text} is {shown.Bounds.Width} wide");
        window.GetVisualDescendants().OfType<Grid>().ShouldNotContain(
            g => g.Classes.Contains("head") && g.IsEffectivelyVisible);
    }

    /// <summary>Opens the one session the archive lists.</summary>
    private static void OpenOnlySession(Window window) =>
        Click(window, Named<ItemsControl>(window, "Sessions").GetVisualDescendants().OfType<Button>().Single());

    /// <summary>Leaves one session in the archive and opens it in a new run with <paramref name="platform"/>.</summary>
    private Window OpenArchivedSession(TempFolder temp, FakePlatform platform)
    {
        var (first, _, _) = Connect(temp);
        Click(first, Named<Button>(first, "Disconnect"));
        first.Close();
        var (window, _) = Open(temp, keepSaved: true, platform: platform);
        ShowHistory(window);
        Click(window, Radio(window, "Archive"));
        OpenOnlySession(window);
        return window;
    }
}
