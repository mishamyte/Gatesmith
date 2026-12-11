namespace Gatesmith.App.Tests;

using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.VisualTree;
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

        Assert.Equal("No reader was connected yet.", Named<TextBlock>(window, "Started").Text);
        Assert.True(Named<TextBlock>(window, "NoChanges").IsEffectivelyVisible);

        Click(window, Radio(window, "Archive"));

        Assert.True(Named<TextBlock>(window, "NoSessions").IsEffectivelyVisible);
        Assert.False(Named<StackPanel>(window, "ThisSession").IsEffectivelyVisible);
    });

    [Fact]
    public Task A_change_shows_in_this_session_with_its_reader_and_how_it_ended() => Run(temp =>
    {
        var (window, _, _) = Connect(temp);
        ChangeProtocol(window);
        ShowHistory(window);

        var changes = Texts(Named<ItemsControl>(window, "Changes"));
        Assert.Contains("Settings changed", changes);
        Assert.Contains("Verified", changes);
        Assert.Contains(changes, t => t!.StartsWith("Matrix-II", StringComparison.Ordinal));
        Assert.Contains(changes, t => t!.StartsWith("Protocol: ", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, t => t!.Contains("reply 55", StringComparison.Ordinal));
        Assert.False(Named<TextBlock>(window, "NoChanges").IsEffectivelyVisible);
        Assert.StartsWith("Started at ", Named<TextBlock>(window, "Started").Text);
        Snapshot(window, "Light-English-history-session");

        Click(window, Radio(window, "Archive"));
        Assert.True(Named<TextBlock>(window, "NoSessions").IsEffectivelyVisible);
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
        Assert.True(Named<TextBlock>(window, "NoSessions").IsEffectivelyVisible);

        Click(window, Named<RadioButton>(window, "ReaderButton"));
        Click(window, Named<Button>(window, "Disconnect"));
        ShowHistory(window);
        Click(window, Radio(window, "Archive"));

        Assert.Contains("Changes: 1", Texts(Named<ItemsControl>(window, "Sessions")));
        OpenOnlySession(window);
        Assert.True(Named<Button>(window, "Export").IsEffectivelyVisible);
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
        Assert.Contains(Localizer.Instance["Write_Params"], changes);
        var protocol = Localizer.Instance["Field_Protocol"] + ": ";
        Assert.Contains(changes, t => t!.StartsWith(protocol, StringComparison.Ordinal));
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
        Assert.True(Named<TextBlock>(window, "NoChanges").IsEffectivelyVisible);
        Click(window, Radio(window, "Archive"));

        var sessions = Texts(Named<ItemsControl>(window, "Sessions"));
        Assert.Contains("Changes: 1", sessions);
        Assert.Contains("Verified", sessions);
        Assert.Contains("Matrix-II MF-I", sessions);
        Snapshot(window, "Light-English-history-archive");

        OpenOnlySession(window);

        var history = (HistoryPageViewModel)vm.HistoryNav.Page;
        Assert.Equal(
            ["Session started", "Reader read", "Settings saved before a change", "Settings changed", "Reader read",
                "Session ended"],
            history.Timeline.Select(r => r.Title));
        var timeline = Texts(Named<ItemsControl>(window, "Timeline"));
        Assert.Contains("Verified", timeline);
        Assert.DoesNotContain(timeline, t => t!.StartsWith("1C", StringComparison.Ordinal));

        vm.Preferences.SetTechnical(true);
        Dispatch();
        Assert.Contains(
            Texts(Named<ItemsControl>(window, "Timeline")), t => t!.Contains("reply 55", StringComparison.Ordinal));
        Snapshot(window, "Light-English-history-opened");

        Click(window, Named<Button>(window, "Export"));

        Assert.Equal($"Saved: {platform.SaveTo}", Named<TextBlock>(window, "Exported").Text);
        using (var zip = ZipFile.OpenRead(platform.SaveTo!))
        {
            Assert.Contains(zip.Entries, e => e.Name == SessionFiles.Steps);
            Assert.Contains(zip.Entries, e => e.Name == "traffic.jsonl");
        }

        Click(window, Named<Button>(window, "Back"));
        Assert.True(Named<StackPanel>(window, "Archive").IsEffectivelyVisible);
    });

    [Fact]
    public Task Export_replaces_a_file_the_user_chose_to_replace_and_does_nothing_when_cancelled() => Run(temp =>
    {
        var (first, _, _) = Connect(temp);
        Click(first, Named<Button>(first, "Disconnect"));
        first.Close();
        var target = temp.File("old.zip");
        File.WriteAllText(target, "not a zip");
        var platform = new FakePlatform();
        var (window, _) = Open(temp, keepSaved: true, platform: platform);
        ShowHistory(window);
        Click(window, Radio(window, "Archive"));
        OpenOnlySession(window);

        Click(window, Named<Button>(window, "Export"));

        Assert.Single(platform.Suggested, n => n.StartsWith("gatesmith-", StringComparison.Ordinal));
        Assert.False(Named<TextBlock>(window, "Exported").IsVisible);

        platform.SaveTo = target;
        Click(window, Named<Button>(window, "Export"));

        using var zip = ZipFile.OpenRead(target);
        Assert.Contains(zip.Entries, e => e.Name == SessionFiles.Steps);
        Assert.Single(Directory.GetFiles(temp.Path, "*.zip"));
    });

    [Fact]
    public Task Restore_stages_the_change_back_on_the_settings_page_for_review() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);
        ChangeProtocol(window);
        ShowHistory(window);

        Click(window, RestoreButton(window, "Changes"));

        Assert.Same(vm.SettingsNav.Page, vm.Current);
        var review = Texts(Named<Border>(window, "ReviewCard"));
        Assert.Contains("Review going back to the earlier settings", review);
        Assert.Equal(["Protocol", "Wiegand 26", "Factory settings"], Texts(Named<ItemsControl>(window, "Asked")));
        Assert.Single(ports.Reader!.Commands, c => c == 0x1C);

        Click(window, Named<Button>(window, "Apply"));
        ShowHistory(window);

        var history = (HistoryPageViewModel)vm.HistoryNav.Page;
        Assert.Equal(["Settings restored", "Settings changed"], history.Changes.Select(r => r.Title));
        Assert.Equal(2, ports.Reader.Commands.Count(c => c == 0x1C));
        Assert.Equal("01 00 00 00 A6", Protocol.Hex.Format(vm.Reader.Last!.Params!.Raw));
    });

    [Fact]
    public Task Restore_asks_first_when_the_reader_holds_something_else() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);
        ChangeProtocol(window);
        ports.Reader!.Store("01 02 00 00 A4");
        Click(window, Named<RadioButton>(window, "ReaderButton"));
        Click(window, Named<Button>(window, "ReadAgain"));
        ShowHistory(window);

        Click(window, RestoreButton(window, "Changes"));

        Assert.Same(vm.HistoryNav.Page, vm.Current);
        Assert.True(Named<Border>(window, "Confirm").IsEffectivelyVisible);
        Click(window, Named<Button>(window, "Cancel"));
        Assert.False(Named<Border>(window, "Confirm").IsEffectivelyVisible);

        Click(window, RestoreButton(window, "Changes"));
        Click(window, Named<Button>(window, "GoOn"));

        Assert.Same(vm.SettingsNav.Page, vm.Current);
        Assert.True(Named<Border>(window, "ReviewCard").IsEffectivelyVisible);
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
        Assert.StartsWith("Connect and read the reader first", Named<TextBlock>(window, "HistoryNotice").Text);

        Click(window, Named<RadioButton>(window, "ReaderButton"));
        Click(window, Named<Button>(window, "Connect"));
        ShowHistory(window);
        Click(window, RestoreButton(window, "Timeline"));

        Assert.StartsWith("The connected reader is not the model", Named<TextBlock>(window, "HistoryNotice").Text);
        Assert.Same(vm.HistoryNav.Page, vm.Current);
        Assert.DoesNotContain((byte)0x1C, ports.Reader!.Commands);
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

        Assert.StartsWith(
            "Copied in from the folders an older Gatesmith kept: sessions 1, saved settings 1.",
            Named<TextBlock>(window, "Imported").Text);
        Assert.Contains("Copied in", Texts(Named<ItemsControl>(window, "Sessions")));
        Assert.True(File.Exists(file));

        Click(window, Named<RadioButton>(window, "ReaderButton"));
        ShowHistory(window);
        Assert.Single(Named<ItemsControl>(window, "Sessions").GetVisualDescendants().OfType<Button>());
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

        Assert.StartsWith("Some files an older Gatesmith kept", Named<TextBlock>(window, "ImportSkipped").Text);
        Assert.StartsWith("backups/locked.json", Named<SelectableTextBlock>(window, "SkippedFiles").Text);
        Assert.True(Named<TextBlock>(window, "NoSessions").IsEffectivelyVisible);
        Assert.True(File.Exists(file));
    });

    [Fact]
    public Task Going_on_checks_the_reader_again_and_a_new_visit_asks_afresh() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);
        ChangeProtocol(window);
        ports.Reader!.Store("01 02 00 00 A4");
        Click(window, Named<RadioButton>(window, "ReaderButton"));
        Click(window, Named<Button>(window, "ReadAgain"));
        ShowHistory(window);
        Click(window, RestoreButton(window, "Changes"));
        Assert.True(Named<Border>(window, "Confirm").IsEffectivelyVisible);

        // Another firmware is read while the question is open: going on stages nothing.
        ports.Reader.Identity = "10 00 00 01";
        _ = vm.Reader.ReadAsync();
        Dispatch();
        Click(window, Named<Button>(window, "GoOn"));

        Assert.Same(vm.HistoryNav.Page, vm.Current);
        Assert.StartsWith("The connected reader is not the model", Named<TextBlock>(window, "HistoryNotice").Text);
        Assert.False(Named<Border>(window, "Confirm").IsEffectivelyVisible);

        // A question left open is dropped when the page is shown again.
        ports.Reader.Identity = "0F 00 00 01";
        Click(window, Named<RadioButton>(window, "ReaderButton"));
        Click(window, Named<Button>(window, "ReadAgain"));
        ShowHistory(window);
        Click(window, RestoreButton(window, "Changes"));
        Click(window, Named<RadioButton>(window, "ReaderButton"));
        ShowHistory(window);

        Assert.False(Named<Border>(window, "Confirm").IsEffectivelyVisible);
        Assert.False(((SettingsPageViewModel)vm.SettingsNav.Page).IsReviewing);
        Assert.Single(ports.Reader.Commands, c => c == 0x1C);
    });

    [Fact]
    public Task A_change_left_unconfirmed_warns_and_restore_asks_first() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);
        ports.Reader!.GarbleWrites = true;
        ChangeProtocol(window);
        ShowHistory(window);

        var row = Assert.Single(((HistoryPageViewModel)vm.HistoryNav.Page).Changes);
        Assert.Equal("Not confirmed", row.Badge);
        Assert.True(row.IsWarn);
        Click(window, RestoreButton(window, "Changes"));

        // The reader holds what was sent, but the record cannot say so: no read-back.
        Assert.True(Named<Border>(window, "Confirm").IsEffectivelyVisible);
        Assert.StartsWith("The record does not say", Named<TextBlock>(window, "ConfirmText").Text);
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
        Assert.Empty(history.Changes);
        gate.SetResult();
        Dispatch();

        Assert.Equal("Settings changed", Assert.Single(history.Changes).Title);
        Assert.Contains("Verified", Texts(Named<ItemsControl>(window, "Changes")));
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

        Assert.DoesNotContain("Unfinished", Texts(Named<ItemsControl>(window, "Sessions")));
        OpenOnlySession(window);
        Assert.DoesNotContain(
            ((HistoryPageViewModel)vm.HistoryNav.Page).Timeline, r => r.IsWrite);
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
        Assert.Equal(Unreadable, Named<TextBlock>(window, "Problem").Text);
        Click(window, Named<RadioButton>(window, "ReaderButton"));
        ShowHistory(window);
        Assert.Equal(Unreadable, Named<TextBlock>(window, "Problem").Text);

        Click(window, Named<Button>(window, "Back"));
        Assert.Null(Named<TextBlock>(window, "Problem").Text);
        Click(window, Radio(window, "This session"));
        Assert.Null(Named<TextBlock>(window, "Problem").Text);
    });

    [Fact]
    public Task A_write_the_record_stopped_before_noting_still_shows_with_its_backup() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);
        var steps = temp.StepsFile();
        ports.Reader!.AfterWrite = _ => File.SetAttributes(steps, FileAttributes.ReadOnly);
        try
        {
            ChangeProtocol(window);
            ShowHistory(window);

            var row = Assert.Single(((HistoryPageViewModel)vm.HistoryNav.Page).Changes);
            Assert.Equal("A change that may not have finished", row.Title);
            Assert.Equal("Unfinished", row.Badge);
            Click(window, RestoreButton(window, "Changes"));
            Assert.True(Named<Border>(window, "Confirm").IsEffectivelyVisible);
            Click(window, Named<Button>(window, "GoOn"));
            Assert.Same(vm.SettingsNav.Page, vm.Current);
        }
        finally
        {
            File.SetAttributes(steps, FileAttributes.Normal);
        }
    });

    [Fact]
    public Task Export_to_a_document_with_no_local_path_writes_the_zip_into_it() => Run(temp =>
    {
        using var document = new MemoryStream();
        var platform = new FakePlatform { Document = document };
        var window = OpenArchivedSession(temp, platform);
        var temps = ExportTemps();

        Click(window, Named<Button>(window, "Export"));

        Assert.Equal($"Saved: {platform.Suggested.Single()}", Named<TextBlock>(window, "Exported").Text);
        using (var zip = new ZipArchive(new MemoryStream(document.ToArray())))
        {
            Assert.Contains(zip.Entries, e => e.Name == SessionFiles.Steps);
        }

        Assert.Null(platform.DiscardedOpened);
        Assert.Equal(temps, ExportTemps());
    });

    /// <summary>
    /// A failed export into a document says so and discards the document, telling the platform whether it opened it
    /// (an untouched file the user chose to replace then stays); a document that cannot be removed is named as left.
    /// </summary>
    [Theory]
    [InlineData("open", false)]
    [InlineData("zip", false)]
    [InlineData("copy", true)]
    public Task Export_into_a_document_that_fails_says_so_and_discards_it(string fails, bool opened) => Run(temp =>
    {
        using var document = fails == "copy" ? new BrokenStream() : new MemoryStream();
        var platform = new FakePlatform
        {
            Document = document,
            DocumentFails = fails == "open" ? new IOException("grant lost") : null,
        };
        var window = OpenArchivedSession(temp, platform);
        if (fails == "zip")
        {
            Directory.Delete(Directory.GetDirectories(Path.Combine(temp.Path, "sessions")).Single(), recursive: true);
        }

        var temps = ExportTemps();

        Click(window, Named<Button>(window, "Export"));

        Assert.Equal("The session could not be exported.", Named<TextBlock>(window, "Problem").Text);
        Assert.False(Named<TextBlock>(window, "Exported").IsVisible);
        Assert.Equal(opened, platform.DiscardedOpened);
        Assert.Equal(temps, ExportTemps());

        platform.DiscardFails = true;
        Click(window, Named<Button>(window, "Export"));
        Assert.StartsWith(
            "The session could not be exported, and the unfinished file", Named<TextBlock>(window, "Problem").Text);
    });

    [Fact]
    public Task Export_that_cannot_go_where_chosen_says_so_and_keeps_the_old_file() => Run(temp =>
    {
        var (first, _, _) = Connect(temp);
        Click(first, Named<Button>(first, "Disconnect"));
        first.Close();
        var target = temp.File("old.zip");
        File.WriteAllText(target, "not a zip");
        var platform = new FakePlatform { NotLocal = true };
        var (window, _) = Open(temp, keepSaved: true, platform: platform);
        ShowHistory(window);
        Click(window, Radio(window, "Archive"));
        OpenOnlySession(window);

        Click(window, Named<Button>(window, "Export"));
        Assert.StartsWith("Gatesmith cannot save to that place.", Named<TextBlock>(window, "Problem").Text);

        (platform.NotLocal, platform.SaveTo) = (false, target);
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Click(window, Named<Button>(window, "Export"));
        }

        Assert.Equal("The session could not be exported.", Named<TextBlock>(window, "Problem").Text);
        Assert.False(Named<TextBlock>(window, "Exported").IsVisible);
        Assert.Equal("not a zip", File.ReadAllText(target));
        Assert.Equal([target], Directory.GetFiles(temp.Path, "*.zip"));
    });

    /// <summary>On a phone the lists are small cards: no table heads, and the words get the width.</summary>
    [Fact]
    public Task On_a_phone_changes_sessions_and_the_timeline_are_cards() => Run(temp =>
    {
        var (first, _, _) = Connect(temp);
        ChangeProtocol(first);
        Phone(first);
        Click(first, Named<RadioButton>(first, "HistoryTab"));
        AssertCard(first, "Changes", "Settings changed");
        Snapshot(first, "Light-English-compact-history-session");
        Click(first, Named<RadioButton>(first, "ReaderTab"));
        Click(first, Named<Button>(first, "Disconnect"));
        first.Close();

        var (window, _) = Open(temp, keepSaved: true);
        Phone(window);
        Click(window, Named<RadioButton>(window, "HistoryTab"));
        Click(window, Radio(window, "Archive"));
        AssertCard(window, "Sessions", "Changes: 1");
        Snapshot(window, "Light-English-compact-history-archive");

        Assert.True(Named<TextBlock>(window, "Kept").Bounds.Height > 20, "the kept note wraps");

        OpenOnlySession(window);
        AssertCard(window, "Timeline", "Settings changed");
        var title = Named<TextBlock>(window, "OpenedTitle");
        Assert.True(title.Bounds.Width > 300, $"the date is {title.Bounds.Width} wide");
        Snapshot(window, "Light-English-compact-history-opened");
    });

    /// <summary>The export zips in the temp folder now: other runs may have left some, so tests compare.</summary>
    private static string[] ExportTemps() =>
        [.. Directory.GetFiles(Path.GetTempPath(), "gatesmith-export-*.zip").Order(StringComparer.Ordinal)];

    /// <summary>The one Restore button shown in the list named <paramref name="list"/>.</summary>
    private static Button RestoreButton(Window window, string list) =>
        Named<ItemsControl>(window, list).GetVisualDescendants().OfType<Button>()
            .Single(b => b.IsEffectivelyVisible && b.Content is TextBlock { Text: "Restore settings before this" });

    /// <summary>Makes <paramref name="window"/> a phone's size, which the desktop window never gets.</summary>
    private static void Phone(Window window)
    {
        window.MinWidth = 0;
        window.Width = 400;
        window.Height = 840;
        Dispatch();
    }

    /// <summary>The row of <paramref name="list"/> showing <paramref name="text"/> has room; no table head.</summary>
    private static void AssertCard(Window window, string list, string text)
    {
        var shown = Named<ItemsControl>(window, list).GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.IsEffectivelyVisible && t.Text == text);
        Assert.True(shown.Bounds.Width > 150, $"{text} is {shown.Bounds.Width} wide");
        Assert.DoesNotContain(
            window.GetVisualDescendants().OfType<Grid>(), g => g.Classes.Contains("head") && g.IsEffectivelyVisible);
    }

    private static void ShowHistory(Window window) => Click(window, Named<RadioButton>(window, "HistoryButton"));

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
