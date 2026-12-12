namespace Gatesmith.App.Tests;

using System.Collections;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gatesmith.App.Controls;
using Gatesmith.App.Localization;
using Gatesmith.App.Preferences;
using Gatesmith.App.Readers;
using Gatesmith.App.ViewModels;
using Gatesmith.App.Views;
using Gatesmith.Device;

/// <summary>
/// The shell in a headless window, driven by mouse and keyboard: navigation, live language and theme changes, saving
/// the choices, the startup path. Each test starts with English and light saved, unless it says otherwise.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class ShellTests(UiSession ui) : UiTest(ui)
{
    private static readonly string[] PageButtons =
        ["ReaderButton", "SettingsButton", "FiltersButton", "FirmwareButton", "HistoryButton", "PreferencesButton"];

    [Fact]
    public Task The_app_opens_on_the_reader_page() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        Assert.Same(vm.ReaderNav.Page, vm.Current);
        Assert.Equal(["ReaderButton"], Checked(window));
        Assert.Equal("Reader", Title(window));
    });

    [Fact]
    public Task The_cross_goes_back_to_the_page_before_Preferences_however_Preferences_opened() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        // Opened from the wide sidebar, then the window narrows: the cross still knows the page before.
        Click(window, Named<RadioButton>(window, "FiltersButton"));
        Click(window, Named<RadioButton>(window, "PreferencesButton"));
        Resize(window, 400);
        Click(window, Named<Button>(window, "ClosePreferences"));

        Assert.Same(vm.FiltersNav.Page, vm.Current);
        Assert.True(Named<Button>(window, "PreferencesGear").IsEffectivelyVisible);
    });

    [Fact]
    public Task A_narrow_window_trades_the_sidebar_for_tabs_and_a_preferences_button() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        // A phone's size: the desktop window itself never gets this narrow.
        Resize(window, 400);

        Assert.False(Named<Border>(window, "Sidebar").IsEffectivelyVisible);
        Assert.True(Named<Border>(window, "TabBar").IsEffectivelyVisible);
        Assert.True(Named<RadioButton>(window, "ReaderTab").IsChecked);
        Snapshot(window, "Light-English-compact-reader");

        Click(window, Named<RadioButton>(window, "SettingsTab"));
        Assert.Same(vm.SettingsNav.Page, vm.Current);
        Assert.Equal(["SettingsButton"], Checked(window));

        Click(window, Named<RadioButton>(window, "FiltersTab"));
        Assert.Same(vm.FiltersNav.Page, vm.Current);

        // The top bar's gear opens Preferences; its cross goes back to the page it was opened from.
        Click(window, Named<Button>(window, "PreferencesGear"));
        Assert.Same(vm.Preferences, vm.Current);
        Assert.False(Named<RadioButton>(window, "FiltersTab").IsChecked);
        Assert.False(Named<Button>(window, "PreferencesGear").IsEffectivelyVisible);
        Click(window, Named<Button>(window, "ClosePreferences"));
        Assert.Same(vm.FiltersNav.Page, vm.Current);
        Click(window, Named<Button>(window, "PreferencesGear"));
        Assert.Same(vm.Preferences, vm.Current);

        // Stacked cards keep their own heights: the theme card is shorter than the language card.
        var pair = window.GetVisualDescendants().OfType<PairPanel>().Single(p => p.IsEffectivelyVisible);
        var (language, theme) = (pair.Children[0].Bounds, pair.Children[1].Bounds);
        Assert.True(pair.Stacked);
        Assert.True(theme.Height < language.Height);
        Assert.True(theme.Top > language.Bottom);

        window.Width = 1180;
        Dispatcher.UIThread.RunJobs();
        Assert.True(Named<Border>(window, "Sidebar").IsEffectivelyVisible);
        Assert.False(Named<Border>(window, "TabBar").IsEffectivelyVisible);

        // Side by side, a pair is as tall as its taller card.
        (language, theme) = (pair.Children[0].Bounds, pair.Children[1].Bounds);
        Assert.False(pair.Stacked);
        Assert.Equal(language.Height, theme.Height);
        Assert.Equal(language.Top, theme.Top);
    });

    /// <summary>A small phone, 360 wide: each tab's label fits its tab in every language.</summary>
    [Fact]
    public Task The_tab_labels_fit_a_small_phone_in_every_language() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        Resize(window, 360, 780);
        foreach (var language in EachLanguage(window, vm))
        {
            foreach (var tab in Named<Border>(window, "TabBar").GetVisualDescendants().OfType<RadioButton>())
            {
                var label = tab.GetVisualDescendants().OfType<TextBlock>().Single();
                var whole = new TextBlock
                {
                    Text = label.Text, FontSize = label.FontSize, FontFamily = label.FontFamily,
                    FontWeight = label.FontWeight,
                };
                whole.Measure(Size.Infinity);
                Assert.True(
                    whole.DesiredSize.Width <= tab.Bounds.Width - tab.Padding.Left - tab.Padding.Right,
                    $"{language} {label.Text}: {whole.DesiredSize.Width:0} wide in a tab {tab.Bounds.Width:0} wide");
            }
        }
    });

    /// <summary>The Reader page before a connection, with a converter and without, on a small phone.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task The_reader_page_before_a_connection_fits_a_phone_in_every_language(bool converter) => Run(temp =>
    {
        var (window, vm) = Open(temp, ports: converter ? new FakeReaderPorts(FakeReaderPorts.Z397) : null);
        Resize(window, 360);

        var wrong = new List<string>();
        foreach (var language in EachLanguage(window, vm))
        {
            vm.Show(vm.ReaderNav);
            Dispatch();
            Assert.Equal(converter, Named<Border>(window, "ConnectCard").IsEffectivelyVisible);
            Snapshot(window, $"Light-{language}-360-ReaderBefore-{(converter ? "port" : "none")}");
            wrong.AddRange(Misfits(window).Select(t => $"{language}: {t}"));
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    });

    /// <summary>
    /// Every page, with a reader connected and a change made, at a small phone's width, the widest compact one and
    /// the narrowest wide one, in every language: no card squeezed into a column too narrow to read, no text cut off.
    /// </summary>
    [Theory]
    [InlineData(360)]
    [InlineData(MainView.CompactWidth - 1)]
    [InlineData(MainView.CompactWidth)]
    public Task Every_page_fits_its_width_in_every_language(double width) => Run(temp =>
    {
        var (window, vm, _) = Connect(temp);
        ChangeProtocol(window);
        Resize(window, width);
        Assert.Equal(width < MainView.CompactWidth, Named<Border>(window, "TabBar").IsEffectivelyVisible);

        var wrong = new List<string>();
        foreach (var language in EachLanguage(window, vm))
        {
            foreach (var nav in vm.Items)
            {
                vm.Show(nav);
                var page = nav.Page.GetType().Name.Replace("ViewModel", string.Empty);
                Snapshot(window, $"Light-{language}-{width}-{page}");

                wrong.AddRange(Misfits(window).Select(t => $"{language} {page}: {t}"));
            }
        }

        Assert.True(wrong.Count == 0, $"{width} wide:\n" + string.Join("\n", wrong));
    });

    [Fact]
    public Task The_back_button_leaves_Preferences_for_the_page_shown_before_and_else_is_the_platforms() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowFilters(window);
        ShowPreferences(window);

        Assert.True(PressBack(window));
        Dispatch();
        Assert.Same(vm.FiltersNav.Page, vm.Current);
        Assert.False(PressBack(window));
        Dispatch();
        Assert.Same(vm.FiltersNav.Page, vm.Current);
    });

    /// <summary>
    /// A parameters card on a small phone and at the narrowest wide width, in every language: its switches, its review
    /// and its result fit.
    /// </summary>
    [Theory]
    [InlineData(360)]
    [InlineData(MainView.CompactWidth)]
    public Task A_parameters_card_fits_its_width_in_every_language(double width) => Run(temp =>
    {
        var (window, vm, _) = Connect(temp, new SimReader(SimReader.Z2));
        Resize(window, width);

        var wrong = new List<string>();
        foreach (var language in EachLanguage(window, vm))
        {
            vm.Show(vm.FiltersNav);
            Dispatch();
            wrong.AddRange(Misfits(window).Select(t => $"{language} switches: {t}"));
            Click(window, FiltersPageTests.CardBar(window, "Review"));
            wrong.AddRange(Misfits(window).Select(t => $"{language} review: {t}"));
            FiltersPageTests.SendCard(window);
            wrong.AddRange(Misfits(window).Select(t => $"{language} result: {t}"));
            Snapshot(window, $"Light-{language}-{width}-card-result");
            Click(window, Named<Button>(window, "CardDone"));
        }

        Assert.True(wrong.Count == 0, $"{width} wide:\n" + string.Join("\n", wrong));
    });

    /// <summary>
    /// In the background the app stops looking at the ports (a converter plugged in then is not connected, however
    /// long it waits), and when it comes back it looks at once. Waits past one 2 s watch.
    /// </summary>
    [Fact]
    public Task In_the_background_the_ports_are_not_watched_and_coming_back_looks_at_once() => Run(temp =>
    {
        var ports = new FakeReaderPorts();
        var (_, vm) = Open(temp, ports: ports);
        using var watch = new PortWatch(vm);
        Pump(TimeSpan.FromMilliseconds(200));

        watch.Leave();
        ports.Ports.Add(FakeReaderPorts.Z397);
        Pump(TimeSpan.FromSeconds(2.5));
        var whileAway = ports.Opened.ToList();
        watch.Return();
        watch.Return();
        Pump(TimeSpan.FromSeconds(1), () => vm.Reader.Port is not null);

        Assert.Empty(whileAway);
        Assert.Equal(["COM11"], ports.Opened);
    });

    /// <summary>The control for the test above: in front, a converter plugged in is connected by a watch.</summary>
    [Fact]
    public Task In_front_a_converter_plugged_in_is_connected_by_the_next_watch() => Run(temp =>
    {
        var ports = new FakeReaderPorts();
        var (_, vm) = Open(temp, ports: ports);
        using var watch = new PortWatch(vm);
        Pump(TimeSpan.FromMilliseconds(200));

        ports.Ports.Add(FakeReaderPorts.Z397);
        Pump(TimeSpan.FromSeconds(3), () => vm.Reader.Port is not null);

        Assert.Equal(["COM11"], ports.Opened);
    });

    [Fact]
    public Task Each_item_opens_the_page_it_names_and_back() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        foreach (var name in PageButtons.Append("ReaderButton"))
        {
            var button = Named<RadioButton>(window, name);
            Click(window, button);

            Assert.Equal(Label(button), Title(window));
            Assert.Equal([name], Checked(window));
            Assert.Equal(vm.Current.Title, Title(window));
        }
    });

    [Fact]
    public Task Showing_a_page_from_code_moves_the_selection() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        vm.Show(vm.HistoryNav);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["HistoryButton"], Checked(window));
        Assert.Equal("History", Title(window));

        vm.Show(vm.ReaderNav);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["ReaderButton"], Checked(window));
        Assert.Equal([vm.ReaderNav], vm.Items.Where(i => i.IsSelected));
    });

    [Fact]
    public Task Tab_goes_through_the_navigation_from_top_to_bottom() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        Named<RadioButton>(window, "ReaderButton").Focus(NavigationMethod.Tab);
        var order = new List<string?>();
        for (var i = 0; i < PageButtons.Length; i++)
        {
            order.Add((window.FocusManager?.GetFocusedElement() as Control)?.Name);
            Press(window, Key.Tab, PhysicalKey.Tab);
        }

        Assert.Equal(PageButtons, order);

        Named<RadioButton>(window, "SettingsButton").Focus(NavigationMethod.Tab);
        Press(window, Key.Space, PhysicalKey.Space, " ");
        Assert.Same(vm.SettingsNav.Page, vm.Current);
        Assert.Equal(["SettingsButton"], Checked(window));
    });

    [Theory]
    [InlineData("SettingsButton")]
    [InlineData("FiltersButton")]
    [InlineData("FirmwareButton")]
    public Task A_reader_page_reads_again_from_its_header_only_while_connected(string page) => Run(temp =>
    {
        var (window, vm, _) = Connect(temp);
        Click(window, Named<RadioButton>(window, page));
        var refresh = Named<Button>(window, "PART_Refresh");

        Click(window, refresh);

        Assert.Equal(2, vm.Reader.Reads);
        Assert.Equal("Read again", AutomationProperties.GetName(refresh));
        vm.Reader.DisconnectAsync().GetAwaiter().GetResult();
        Dispatch();
        Assert.False(refresh.IsEffectivelyVisible);
    });

    [Fact]
    public Task Each_language_button_applies_its_language_at_once_and_saves_it() => Run(temp =>
    {
        var (window, _) = Open(temp);
        ShowPreferences(window);

        foreach (var (label, choice, reader) in new[]
        {
            ("Русский", LanguageChoice.Russian, "Считыватель"),
            ("Українська", LanguageChoice.Ukrainian, "Зчитувач"),
            ("English", LanguageChoice.English, "Reader"),
        })
        {
            Click(window, Radio(window, label));

            Assert.Contains(reader, Texts(window));
            Assert.Equal([label], CheckedRadios(window, "language"));
            Assert.Equal(choice, Store(temp).Load().Preferences.Language);
        }

        var system = Localizer.Instance.Format(
            "Prefs_LanguageSystem", Languages.NativeName(LanguageChoice.System));
        Click(window, Radio(window, system));

        Assert.Equal(LanguageChoice.System, Store(temp).Load().Preferences.Language);
        Assert.Equal(Languages.Resolve(LanguageChoice.System).Name, Localizer.Instance.Culture.Name);
    });

    [Fact]
    public Task Each_theme_button_applies_its_theme_at_once_and_saves_it() => Run(temp =>
    {
        var (window, _) = Open(temp);
        ShowPreferences(window);

        Click(window, Radio(window, "Dark"));

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Equal(Color.Parse("#0F1418"), Token(window, "Gs.Bg", window.ActualThemeVariant));
        Assert.Equal(ThemeChoice.Dark, Store(temp).Load().Preferences.Theme);
        Assert.Equal(["Dark"], CheckedRadios(window, "theme"));

        Click(window, Radio(window, "Light"));

        Assert.Equal(ThemeVariant.Light, window.ActualThemeVariant);
        Assert.Equal(Color.Parse("#E9EDF0"), Token(window, "Gs.Bg", window.ActualThemeVariant));
        Assert.Equal(ThemeChoice.Light, Store(temp).Load().Preferences.Theme);
        Assert.Equal(["Light"], CheckedRadios(window, "theme"));

        Click(window, Radio(window, "Same as the system"));

        Assert.Equal(ThemeVariant.Default, Application.Current!.RequestedThemeVariant);
        Assert.Equal(ThemeChoice.System, Store(temp).Load().Preferences.Theme);
        Assert.Equal(["Same as the system"], CheckedRadios(window, "theme"));
    });

    [Fact]
    public Task A_choice_made_from_code_moves_its_radio_button() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowPreferences(window);

        vm.Preferences.ThemeChoices[2].Pick();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["Dark"], CheckedRadios(window, "theme"));

        vm.Preferences.LanguageChoices[3].Pick();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["Русский"], CheckedRadios(window, "language"));
        Assert.Equal(["Тёмная"], CheckedRadios(window, "theme"));

        // Back to earlier options: the radio group unchecks the later one, and that must not pick it again.
        vm.Preferences.ThemeChoices[1].Pick();
        vm.Preferences.LanguageChoices[1].Pick();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new AppPreferences(LanguageChoice.English, ThemeChoice.Light, false), vm.Preferences.Current);
        Assert.Equal(["Light"], CheckedRadios(window, "theme"));
        Assert.Equal(["English"], CheckedRadios(window, "language"));
    });

    [Fact]
    public Task The_technical_details_switch_goes_on_and_off_and_is_saved() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowPreferences(window);
        var toggle = Technical(window);

        Click(window, toggle);

        Assert.True(toggle.IsChecked);
        Assert.True(vm.Preferences.ShowTechnical);
        Assert.True(Store(temp).Load().Preferences.ShowTechnical);

        Click(window, toggle);

        Assert.False(toggle.IsChecked);
        Assert.False(Store(temp).Load().Preferences.ShowTechnical);
    });

    [Fact]
    public Task Dragging_the_switch_knob_turns_technical_details_on() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowPreferences(window);
        var toggle = Technical(window);
        var knob = toggle.GetVisualDescendants().OfType<Control>().First(c => c.Name == "PART_MovingKnobs");
        var start = knob.TranslatePoint(new Point(knob.Bounds.Width / 2, knob.Bounds.Height / 2), window)!.Value;

        window.MouseDown(start, MouseButton.Left);
        for (var dx = 5; dx <= 40; dx += 5)
        {
            window.MouseMove(start + new Point(dx, 0));
        }

        window.MouseUp(start + new Point(40, 0), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.True(toggle.IsChecked);
        Assert.True(vm.Preferences.ShowTechnical);
        Assert.True(Store(temp).Load().Preferences.ShowTechnical);
    });

    [Fact]
    public Task A_screen_reader_can_choose_a_theme_a_page_and_technical_details() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowPreferences(window);

        Provider<ISelectionItemProvider>(Radio(window, "Dark")).Select();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Equal(ThemeChoice.Dark, Store(temp).Load().Preferences.Theme);

        Provider<IToggleProvider>(Technical(window)).Toggle();
        Dispatcher.UIThread.RunJobs();

        Assert.True(Store(temp).Load().Preferences.ShowTechnical);

        Provider<ISelectionItemProvider>(Named<RadioButton>(window, "HistoryButton")).Select();
        Dispatcher.UIThread.RunJobs();

        Assert.Same(vm.HistoryNav.Page, vm.Current);
        Assert.Equal(["HistoryButton"], Checked(window));
    });

    /// <summary>
    /// A fault in applying a choice (here a path no file can have) is not caught where the binding or a screen reader
    /// would hide it: it leaves the dispatcher, as it would reach the crash handler in the app.
    /// </summary>
    [Fact]
    public Task An_error_in_a_choice_is_not_swallowed() => Run(temp =>
    {
        var store = new PreferencesStore(temp.File("bad\0name.json"));
        var english = new AppPreferences(LanguageChoice.English, ThemeChoice.Light, false);
        var prefs = new PreferencesViewModel(
            store, new LoadedPreferences(english, null), temp.File("sessions"), new FakePlatform());
        var reader = new ReaderService(new SessionStore(temp.Path), new NoReaderPorts(), "test");
        var window = Show(new MainViewModel(prefs, reader, new FakePlatform()));
        ShowPreferences(window);

        Assert.Throws<ArgumentException>(() => Click(window, Radio(window, "Dark")));
        Assert.Throws<ArgumentException>(() =>
        {
            Provider<ISelectionItemProvider>(Radio(window, "Same as the system")).Select();
            Dispatcher.UIThread.RunJobs();
        });
        Assert.Throws<ArgumentException>(
            () => Click(window, Technical(window)));
    });

    /// <summary>Only the disk's errors show as "could not be opened"; anything else is a bug and crashes.</summary>
    [Fact]
    public Task An_unexpected_error_opening_the_folder_is_not_shown_as_a_problem() => Run(temp =>
    {
        var (window, _) = Open(temp, platform: new FakePlatform(_ => throw new InvalidOperationException("bug")));
        ShowPreferences(window);
        var seen = new List<Exception>();
        void Catch(object? s, DispatcherUnhandledExceptionEventArgs e)
        {
            seen.Add(e.Exception);
            e.Handled = true;
        }

        Dispatcher.UIThread.UnhandledException += Catch;
        try
        {
            if (Record.Exception(() => Click(window, Named<Button>(window, "OpenFolder"))) is { } thrown)
            {
                seen.Add(thrown);
            }

            Dispatcher.UIThread.RunJobs();
        }
        finally
        {
            Dispatcher.UIThread.UnhandledException -= Catch;
        }

        Assert.Contains(seen, e => e is InvalidOperationException { Message: "bug" });
        Assert.False(Named<TextBlock>(window, "FolderProblem").IsVisible);
    });

    [Fact]
    public Task Picking_what_already_applies_saves_nothing() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowPreferences(window);
        Directory.CreateDirectory(Store(temp).TemporaryPath);

        vm.Preferences.ThemeChoices[1].Pick();
        vm.Preferences.LanguageChoices[1].Pick();
        vm.Preferences.SetTechnical(false);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(vm.Preferences.SaveProblem);
        Assert.False(Named<TextBlock>(window, "SaveProblem").IsVisible);
    });

    [Fact]
    public Task A_choice_that_cannot_be_saved_still_applies_and_says_so_until_a_save_works() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowPreferences(window);
        Assert.False(Named<TextBlock>(window, "SaveProblem").IsVisible);
        var blocker = Store(temp).TemporaryPath;
        Directory.CreateDirectory(blocker);

        Click(window, Radio(window, "Dark"));

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Equal("Your choice could not be saved. It applies until the app closes.", vm.Preferences.SaveProblem);
        Assert.True(Named<TextBlock>(window, "SaveProblem").IsVisible);
        Assert.Equal(ThemeChoice.Light, Store(temp).Load().Preferences.Theme);

        Directory.Delete(blocker);
        Click(window, Radio(window, "Light"));

        Assert.Null(vm.Preferences.SaveProblem);
        Assert.False(Named<TextBlock>(window, "SaveProblem").IsVisible);
        Assert.Equal(ThemeChoice.Light, Store(temp).Load().Preferences.Theme);
    });

    [Fact]
    public Task The_saved_choices_apply_when_the_app_opens_and_the_page_shows_them_without_saving() => Run(temp =>
    {
        Store(temp).Save(new AppPreferences(LanguageChoice.Russian, ThemeChoice.Dark, true));
        var saved = File.ReadAllText(Store(temp).Path);

        var (window, vm) = Open(temp, keepSaved: true);

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Equal("Считыватель", Title(window));
        Assert.Null(vm.Preferences.ReadProblem);

        ShowPreferences(window);

        Assert.Equal(["Русский"], CheckedRadios(window, "language"));
        Assert.Equal(["Тёмная"], CheckedRadios(window, "theme"));
        Assert.True(Technical(window).IsChecked);
        Assert.Equal(saved, File.ReadAllText(Store(temp).Path));
    });

    [Fact]
    public Task A_damaged_preferences_file_says_the_defaults_apply_and_why_with_technical_details() => Run(temp =>
    {
        File.WriteAllText(Store(temp).Path, "{ not json");

        var (window, vm) = Open(temp, keepSaved: true);
        ShowPreferences(window);

        // The defaults follow the system's language, so the expected text comes from the tables.
        var notRead = Localizer.Instance["Prefs_NotRead"];
        Assert.Equal(AppPreferences.Default, vm.Preferences.Current);
        Assert.Equal(notRead, Named<TextBlock>(window, "ReadProblem").Text);
        Assert.True(Named<TextBlock>(window, "ReadProblem").IsVisible);

        Click(window, Technical(window));

        var shown = Named<TextBlock>(window, "ReadProblem").Text;
        Assert.StartsWith(notRead + " (", shown);
        Assert.True(shown!.Length > notRead.Length + 3);
    });

    /// <summary>The notice shows on every page but Preferences, which says so itself, until dismissed.</summary>
    [Fact]
    public Task A_damaged_preferences_file_is_noticed_outside_Preferences_until_dismissed() => Run(temp =>
    {
        File.WriteAllText(Store(temp).Path, "{ not json");
        var (window, vm) = Open(temp, keepSaved: true);
        var notice = Named<NoticeCard>(window, "NoticeBar");

        Assert.True(notice.IsVisible);
        Assert.Equal(Localizer.Instance["Prefs_NotRead"], notice.Text);
        Snapshot(window, "Light-English-notice");
        Click(window, Named<Button>(window, "OpenPreferences"));
        Assert.Same(vm.PreferencesNav.Page, vm.Current);
        Assert.False(notice.IsVisible);

        Click(window, Named<RadioButton>(window, "SettingsButton"));
        Assert.True(notice.IsVisible);
        Click(window, Named<Button>(window, "DismissNotice"));

        Assert.False(notice.IsVisible);
        ShowReader(window);
        Assert.False(notice.IsVisible);
    });

    [Fact]
    public Task The_notice_bar_has_its_buttons_beside_its_text_and_under_it_on_a_phone() => Run(temp =>
    {
        File.WriteAllText(Store(temp).Path, "{ not json");
        var (window, _) = Open(temp, keepSaved: true);
        var bar = Named<NoticeCard>(window, "NoticeBar");
        var text = Named<TextBlock>(bar, "PART_Text");
        var action = Named<ContentPresenter>(bar, "PART_Action");

        Assert.True(action.Bounds.Left >= text.Bounds.Right, $"action at {action.Bounds}, text at {text.Bounds}");
        Resize(window, 360);

        Assert.True(action.Bounds.Top >= text.Bounds.Bottom, $"action at {action.Bounds}, text at {text.Bounds}");
        Assert.Empty(Misfits(window));
    });

    [Fact]
    public Task Readable_preferences_show_no_notice() => Run(temp =>
    {
        var (window, _) = Open(temp);

        Assert.False(Named<NoticeCard>(window, "NoticeBar").IsVisible);
    });

    [Fact]
    public Task Where_no_folder_can_be_shown_Preferences_point_to_the_export() => Run(temp =>
    {
        var platform = new FakePlatform { CanOpenFolders = false };
        var (window, _) = Open(temp, platform: platform);
        ShowPreferences(window);

        Assert.False(Named<Button>(window, "OpenFolder").IsEffectivelyVisible);
        Assert.False(Named<SelectableTextBlock>(window, "LogFolder").IsEffectivelyVisible);
        Assert.StartsWith("To send it, disconnect the reader", Named<TextBlock>(window, "LogExport").Text);
    });

    [Fact]
    public Task Opening_the_log_folder_says_when_it_fails_and_why_with_technical_details() => Run(temp =>
    {
        var answers = new Queue<Func<Task<bool>>>(
        [
            () => Task.FromResult(false),
            () => Task.FromResult(true),
            () => throw new IOException("disk gone"),
        ]);
        var platform = new FakePlatform(_ => answers.Dequeue()());
        var (window, _) = Open(temp, platform: platform);
        ShowPreferences(window);
        var sessions = Path.Combine(temp.Path, "sessions");
        var problem = Named<TextBlock>(window, "FolderProblem");

        Click(window, Named<Button>(window, "OpenFolder"));

        Assert.Equal([sessions], platform.Opened);
        Assert.Equal(sessions, Named<SelectableTextBlock>(window, "LogFolder").Text);
        Assert.True(problem.IsVisible);
        Assert.Equal("The folder could not be opened.", problem.Text);

        // The platform gave no cause, so technical details add none.
        Click(window, Technical(window));
        Assert.Equal("The folder could not be opened.", problem.Text);

        Click(window, Named<Button>(window, "OpenFolder"));
        Assert.False(problem.IsVisible);

        Click(window, Named<Button>(window, "OpenFolder"));
        Assert.Equal("The folder could not be opened. (disk gone)", problem.Text);
        Assert.False(Named<TextBlock>(window, "SaveProblem").IsVisible);
        Assert.Equal(3, platform.Opened.Count);

        Click(window, Technical(window));
        Assert.Equal("The folder could not be opened.", problem.Text);
    });

    [Fact]
    public Task Every_text_shown_in_Ukrainian_comes_from_the_Ukrainian_table() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowPreferences(window);
        Click(window, Radio(window, "Українська"));

        foreach (var name in PageButtons)
        {
            Click(window, Named<RadioButton>(window, name));
            AssertAllUkrainian(window, vm, name);
        }
    });

    [Fact]
    public Task Every_problem_shown_in_Ukrainian_comes_from_the_Ukrainian_table() => Run(temp =>
    {
        File.WriteAllText(Store(temp).Path, "{ not json");
        var (window, vm) = Open(temp, keepSaved: true, platform: new FakePlatform(_ => Task.FromResult(false)));
        ShowPreferences(window);
        Click(window, Radio(window, "Українська"));
        Directory.CreateDirectory(Store(temp).TemporaryPath);
        Click(window, Radio(window, "Темна"));
        Click(window, Named<Button>(window, "OpenFolder"));

        foreach (var name in new[] { "ReadProblem", "SaveProblem", "FolderProblem" })
        {
            Assert.True(Named<TextBlock>(window, name).IsVisible, name);
        }

        AssertAllUkrainian(window, vm, "Preferences");
    });

    [Fact]
    public Task Fluent_controls_take_the_same_colours_as_the_tokens() => Run(_ =>
    {
        var app = Application.Current!;
        var fluent = app.Styles.OfType<FluentTheme>().Single();
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            var palette = Assert.IsType<ColorPaletteResources>(fluent.Palettes[variant]);
            Assert.Equal(Token(app, "Gs.Accent", variant), palette.Accent);
            Assert.Equal(Token(app, "Gs.Bg", variant), palette.RegionColor);
            Assert.Equal(Token(app, "Gs.Text", variant), palette.BaseHigh);
        }
    });

    /// <summary>
    /// Renders every page in both themes, in English and Ukrainian, with a reader connected, and the reader page
    /// before it connects. Writes PNG files for a look by eye when the variable GATESMITH_SNAPSHOTS names a folder.
    /// </summary>
    [Fact]
    public Task Every_page_renders() => Run(temp =>
    {
        var (window, vm) = Open(temp, ports: new FakeReaderPorts(FakeReaderPorts.Other, FakeReaderPorts.Z397));
        var prefs = vm.Preferences;

        Snapshot(window, "Light-English-connect");
        Click(window, Named<Button>(window, "Connect"));
        foreach (var (theme, themeName) in new[] { (1, "Light"), (2, "Dark") })
        {
            foreach (var (language, languageName) in new[] { (1, "English"), (2, "Ukrainian") })
            {
                prefs.ThemeChoices[theme].Pick();
                prefs.LanguageChoices[language].Pick();
                for (var index = 0; index < vm.Items.Count; index++)
                {
                    vm.Show(vm.Items[index]);
                    Snapshot(window, $"{themeName}-{languageName}-{index}");
                }
            }
        }
    });

    /// <summary>Runs the UI thread's loop, timers too, for up to <paramref name="span"/>, or until done.</summary>
    private static void Pump(TimeSpan span, Func<bool>? done = null)
    {
        using var stop = new CancellationTokenSource(span);
        using var check = DispatcherTimer.Run(
            () =>
            {
                if (done?.Invoke() == true)
                {
                    stop.Cancel();
                }

                return true;
            },
            TimeSpan.FromMilliseconds(20));
        Dispatcher.UIThread.MainLoop(stop.Token);
    }
}
