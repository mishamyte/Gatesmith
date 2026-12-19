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

        vm.Current.ShouldBeSameAs(vm.ReaderNav.Page);
        Checked(window).ShouldBe(["ReaderButton"]);
        Title(window).ShouldBe("Reader");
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

        vm.Current.ShouldBeSameAs(vm.FiltersNav.Page);
        Named<Button>(window, "PreferencesGear").IsEffectivelyVisible.ShouldBeTrue();
    });

    [Fact]
    public Task A_narrow_window_trades_the_sidebar_for_tabs_and_a_preferences_button() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        // A phone's size: the desktop window itself never gets this narrow.
        Resize(window, 400);

        Named<Border>(window, "Sidebar").IsEffectivelyVisible.ShouldBeFalse();
        Named<Border>(window, "TabBar").IsEffectivelyVisible.ShouldBeTrue();
        Named<RadioButton>(window, "ReaderTab").IsChecked.ShouldBe(true);
        Snapshot(window, "Light-English-compact-reader");

        Click(window, Named<RadioButton>(window, "SettingsTab"));
        vm.Current.ShouldBeSameAs(vm.SettingsNav.Page);
        Checked(window).ShouldBe(["SettingsButton"]);

        Click(window, Named<RadioButton>(window, "FiltersTab"));
        vm.Current.ShouldBeSameAs(vm.FiltersNav.Page);

        // The top bar's gear opens Preferences; its cross goes back to the page it was opened from.
        Click(window, Named<Button>(window, "PreferencesGear"));
        vm.Current.ShouldBeSameAs(vm.Preferences);
        Named<RadioButton>(window, "FiltersTab").IsChecked.ShouldBe(false);
        Named<Button>(window, "PreferencesGear").IsEffectivelyVisible.ShouldBeFalse();
        Click(window, Named<Button>(window, "ClosePreferences"));
        vm.Current.ShouldBeSameAs(vm.FiltersNav.Page);
        Click(window, Named<Button>(window, "PreferencesGear"));
        vm.Current.ShouldBeSameAs(vm.Preferences);

        // Stacked cards keep their own heights: the theme card is shorter than the language card.
        var pair = window.GetVisualDescendants().OfType<PairPanel>().Single(p => p.IsEffectivelyVisible);
        var (language, theme) = (pair.Children[0].Bounds, pair.Children[1].Bounds);
        pair.Stacked.ShouldBeTrue();
        theme.Height.ShouldBeLessThan(language.Height);
        theme.Top.ShouldBeGreaterThan(language.Bottom);

        window.Width = 1180;
        Dispatcher.UIThread.RunJobs();
        Named<Border>(window, "Sidebar").IsEffectivelyVisible.ShouldBeTrue();
        Named<Border>(window, "TabBar").IsEffectivelyVisible.ShouldBeFalse();

        // Side by side, a pair is as tall as its taller card.
        (language, theme) = (pair.Children[0].Bounds, pair.Children[1].Bounds);
        pair.Stacked.ShouldBeFalse();
        theme.Height.ShouldBe(language.Height);
        theme.Top.ShouldBe(language.Top);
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
                whole.DesiredSize.Width.ShouldBeLessThanOrEqualTo(
                    tab.Bounds.Width - tab.Padding.Left - tab.Padding.Right,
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
            Named<Border>(window, "ConnectCard").IsEffectivelyVisible.ShouldBe(converter);
            Snapshot(window, $"Light-{language}-360-ReaderBefore-{(converter ? "port" : "none")}");
            wrong.AddRange(Misfits(window).Select(t => $"{language}: {t}"));
        }

        wrong.ShouldBeEmpty(string.Join("\n", wrong));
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
        Named<Border>(window, "TabBar").IsEffectivelyVisible.ShouldBe(width < MainView.CompactWidth);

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

        wrong.ShouldBeEmpty($"{width} wide:\n" + string.Join("\n", wrong));
    });

    [Fact]
    public Task The_back_button_leaves_Preferences_for_the_page_shown_before_and_else_is_the_platforms() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowFilters(window);
        ShowPreferences(window);

        PressBack(window).ShouldBeTrue();
        Dispatch();
        vm.Current.ShouldBeSameAs(vm.FiltersNav.Page);
        PressBack(window).ShouldBeFalse();
        Dispatch();
        vm.Current.ShouldBeSameAs(vm.FiltersNav.Page);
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
            Click(window, CardBar(window, "Review"));
            wrong.AddRange(Misfits(window).Select(t => $"{language} review: {t}"));
            SendCard(window);
            wrong.AddRange(Misfits(window).Select(t => $"{language} result: {t}"));
            Snapshot(window, $"Light-{language}-{width}-card-result");
            Click(window, Named<Button>(window, "CardDone"));
        }

        wrong.ShouldBeEmpty($"{width} wide:\n" + string.Join("\n", wrong));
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

        whileAway.ShouldBeEmpty();
        ports.Opened.ShouldBe(["COM11"]);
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

        ports.Opened.ShouldBe(["COM11"]);
    });

    [Fact]
    public Task Each_item_opens_the_page_it_names_and_back() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        foreach (var name in PageButtons.Append("ReaderButton"))
        {
            var button = Named<RadioButton>(window, name);
            Click(window, button);

            Title(window).ShouldBe(Label(button));
            Checked(window).ShouldBe([name]);
            Title(window).ShouldBe(vm.Current.Title);
        }
    });

    [Fact]
    public Task Showing_a_page_from_code_moves_the_selection() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        vm.Show(vm.HistoryNav);
        Dispatcher.UIThread.RunJobs();
        Checked(window).ShouldBe(["HistoryButton"]);
        Title(window).ShouldBe("History");

        vm.Show(vm.ReaderNav);
        Dispatcher.UIThread.RunJobs();
        Checked(window).ShouldBe(["ReaderButton"]);
        vm.Items.Where(i => i.IsSelected).ShouldBe([vm.ReaderNav]);
    });

    [Fact]
    public Task Tab_goes_through_the_navigation_from_top_to_bottom() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        TabFocus(Named<RadioButton>(window, "ReaderButton"));
        var order = new List<string?>();
        for (var i = 0; i < PageButtons.Length; i++)
        {
            var focused = window.FocusManager.ShouldNotBeNull().GetFocusedElement().ShouldNotBeNull();
            order.Add(focused.ShouldBeAssignableTo<Control>()!.Name);
            AssertFocusRing((Control)focused, ThemeVariant.Light);
            Press(window, Key.Tab, PhysicalKey.Tab);
        }

        order.ShouldBe(PageButtons);

        Named<RadioButton>(window, "SettingsButton").Focus(NavigationMethod.Tab);
        Press(window, Key.Space, PhysicalKey.Space, " ");
        vm.Current.ShouldBeSameAs(vm.SettingsNav.Page);
        Checked(window).ShouldBe(["SettingsButton"]);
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

        vm.Reader.Reads.ShouldBe(2);
        AutomationProperties.GetName(refresh).ShouldBe("Read again");
        vm.Reader.DisconnectAsync().GetAwaiter().GetResult();
        Dispatch();
        refresh.IsEffectivelyVisible.ShouldBeFalse();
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

            Texts(window).ShouldContain(reader);
            CheckedRadios(window, "language").ShouldBe([label]);
            Store(temp).Load().Preferences.Language.ShouldBe(choice);
        }

        var system = Localizer.Instance.Format(
            "Prefs_LanguageSystem", Languages.NativeName(LanguageChoice.System));
        Click(window, Radio(window, system));

        Store(temp).Load().Preferences.Language.ShouldBe(LanguageChoice.System);
        Localizer.Instance.Culture.Name.ShouldBe(Languages.Resolve(LanguageChoice.System).Name);
    });

    [Fact]
    public Task Each_theme_button_applies_its_theme_at_once_and_saves_it() => Run(temp =>
    {
        var (window, _) = Open(temp);
        ShowPreferences(window);

        Click(window, Radio(window, "Dark"));

        window.ActualThemeVariant.ShouldBe(ThemeVariant.Dark);
        Token(window, "Gs.Bg", window.ActualThemeVariant).ShouldBe(Color.Parse("#0F1418"));
        Store(temp).Load().Preferences.Theme.ShouldBe(ThemeChoice.Dark);
        CheckedRadios(window, "theme").ShouldBe(["Dark"]);

        Click(window, Radio(window, "Light"));

        window.ActualThemeVariant.ShouldBe(ThemeVariant.Light);
        Token(window, "Gs.Bg", window.ActualThemeVariant).ShouldBe(Color.Parse("#E9EDF0"));
        Store(temp).Load().Preferences.Theme.ShouldBe(ThemeChoice.Light);
        CheckedRadios(window, "theme").ShouldBe(["Light"]);

        Click(window, Radio(window, "Same as the system"));

        Application.Current!.RequestedThemeVariant.ShouldBe(ThemeVariant.Default);
        Store(temp).Load().Preferences.Theme.ShouldBe(ThemeChoice.System);
        CheckedRadios(window, "theme").ShouldBe(["Same as the system"]);
    });

    [Fact]
    public Task A_choice_made_from_code_moves_its_radio_button() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowPreferences(window);

        vm.Preferences.ThemeChoices[2].Pick();
        Dispatcher.UIThread.RunJobs();

        CheckedRadios(window, "theme").ShouldBe(["Dark"]);

        vm.Preferences.LanguageChoices[3].Pick();
        Dispatcher.UIThread.RunJobs();

        CheckedRadios(window, "language").ShouldBe(["Русский"]);
        CheckedRadios(window, "theme").ShouldBe(["Тёмная"]);

        // Back to earlier options: the radio group unchecks the later one, and that must not pick it again.
        vm.Preferences.ThemeChoices[1].Pick();
        vm.Preferences.LanguageChoices[1].Pick();
        Dispatcher.UIThread.RunJobs();

        vm.Preferences.Current.ShouldBe(new AppPreferences(LanguageChoice.English, ThemeChoice.Light, false));
        CheckedRadios(window, "theme").ShouldBe(["Light"]);
        CheckedRadios(window, "language").ShouldBe(["English"]);
    });

    [Fact]
    public Task The_technical_details_switch_goes_on_and_off_and_is_saved() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowPreferences(window);
        var toggle = Technical(window);

        Click(window, toggle);

        toggle.IsChecked.ShouldBe(true);
        vm.Preferences.ShowTechnical.ShouldBeTrue();
        Store(temp).Load().Preferences.ShowTechnical.ShouldBeTrue();

        Click(window, toggle);

        toggle.IsChecked.ShouldBe(false);
        Store(temp).Load().Preferences.ShowTechnical.ShouldBeFalse();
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

        toggle.IsChecked.ShouldBe(true);
        vm.Preferences.ShowTechnical.ShouldBeTrue();
        Store(temp).Load().Preferences.ShowTechnical.ShouldBeTrue();
    });

    [Fact]
    public Task A_screen_reader_can_choose_a_theme_a_page_and_technical_details() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowPreferences(window);

        Provider<ISelectionItemProvider>(Radio(window, "Dark")).Select();
        Dispatcher.UIThread.RunJobs();

        window.ActualThemeVariant.ShouldBe(ThemeVariant.Dark);
        Store(temp).Load().Preferences.Theme.ShouldBe(ThemeChoice.Dark);

        Provider<IToggleProvider>(Technical(window)).Toggle();
        Dispatcher.UIThread.RunJobs();

        Store(temp).Load().Preferences.ShowTechnical.ShouldBeTrue();

        Provider<ISelectionItemProvider>(Named<RadioButton>(window, "HistoryButton")).Select();
        Dispatcher.UIThread.RunJobs();

        vm.Current.ShouldBeSameAs(vm.HistoryNav.Page);
        Checked(window).ShouldBe(["HistoryButton"]);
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

        Should.Throw<ArgumentException>(() => Click(window, Radio(window, "Dark")));
        Should.Throw<ArgumentException>(() =>
        {
            Provider<ISelectionItemProvider>(Radio(window, "Same as the system")).Select();
            Dispatcher.UIThread.RunJobs();
        });
        Should.Throw<ArgumentException>(() => Click(window, Technical(window)));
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

        seen.ShouldContain(e => e is InvalidOperationException && e.Message == "bug");
        Named<TextBlock>(window, "FolderProblem").IsVisible.ShouldBeFalse();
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

        vm.Preferences.SaveProblem.ShouldBeNull();
        Named<TextBlock>(window, "SaveProblem").IsVisible.ShouldBeFalse();
    });

    [Fact]
    public Task A_choice_that_cannot_be_saved_still_applies_and_says_so_until_a_save_works() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowPreferences(window);
        Named<TextBlock>(window, "SaveProblem").IsVisible.ShouldBeFalse();
        var blocker = Store(temp).TemporaryPath;
        Directory.CreateDirectory(blocker);

        Click(window, Radio(window, "Dark"));

        window.ActualThemeVariant.ShouldBe(ThemeVariant.Dark);
        vm.Preferences.SaveProblem.ShouldBe("Your choice could not be saved. It applies until the app closes.");
        Named<TextBlock>(window, "SaveProblem").IsVisible.ShouldBeTrue();
        Store(temp).Load().Preferences.Theme.ShouldBe(ThemeChoice.Light);

        Directory.Delete(blocker);
        Click(window, Radio(window, "Light"));

        vm.Preferences.SaveProblem.ShouldBeNull();
        Named<TextBlock>(window, "SaveProblem").IsVisible.ShouldBeFalse();
        Store(temp).Load().Preferences.Theme.ShouldBe(ThemeChoice.Light);
    });

    [Fact]
    public Task The_saved_choices_apply_when_the_app_opens_and_the_page_shows_them_without_saving() => Run(temp =>
    {
        Store(temp).Save(new AppPreferences(LanguageChoice.Russian, ThemeChoice.Dark, true));
        var saved = File.ReadAllText(Store(temp).Path);

        var (window, vm) = Open(temp, keepSaved: true);

        window.ActualThemeVariant.ShouldBe(ThemeVariant.Dark);
        Title(window).ShouldBe("Считыватель");
        vm.Preferences.ReadProblem.ShouldBeNull();

        ShowPreferences(window);

        CheckedRadios(window, "language").ShouldBe(["Русский"]);
        CheckedRadios(window, "theme").ShouldBe(["Тёмная"]);
        Technical(window).IsChecked.ShouldBe(true);
        File.ReadAllText(Store(temp).Path).ShouldBe(saved);
    });

    [Fact]
    public Task A_damaged_preferences_file_says_the_defaults_apply_and_why_with_technical_details() => Run(temp =>
    {
        File.WriteAllText(Store(temp).Path, "{ not json");

        var (window, vm) = Open(temp, keepSaved: true);
        ShowPreferences(window);

        // The defaults follow the system's language, so the expected text comes from the tables.
        var notRead = Localizer.Instance["Prefs_NotRead"];
        vm.Preferences.Current.ShouldBe(AppPreferences.Default);
        Named<TextBlock>(window, "ReadProblem").Text.ShouldBe(notRead);
        Named<TextBlock>(window, "ReadProblem").IsVisible.ShouldBeTrue();

        Click(window, Technical(window));

        var shown = Named<TextBlock>(window, "ReadProblem").Text;
        shown.ShouldStartWith(notRead + " (");
        shown!.Length.ShouldBeGreaterThan(notRead.Length + 3);
    });

    /// <summary>The notice shows on every page but Preferences, which says so itself, until dismissed.</summary>
    [Fact]
    public Task A_damaged_preferences_file_is_noticed_outside_Preferences_until_dismissed() => Run(temp =>
    {
        File.WriteAllText(Store(temp).Path, "{ not json");
        var (window, vm) = Open(temp, keepSaved: true);
        var notice = Named<NoticeCard>(window, "NoticeBar");

        notice.IsVisible.ShouldBeTrue();
        notice.Text.ShouldBe(Localizer.Instance["Prefs_NotRead"]);
        Snapshot(window, "Light-English-notice");
        Click(window, Named<Button>(window, "OpenPreferences"));
        vm.Current.ShouldBeSameAs(vm.PreferencesNav.Page);
        notice.IsVisible.ShouldBeFalse();

        Click(window, Named<RadioButton>(window, "SettingsButton"));
        notice.IsVisible.ShouldBeTrue();
        Click(window, Named<Button>(window, "DismissNotice"));

        notice.IsVisible.ShouldBeFalse();
        ShowReader(window);
        notice.IsVisible.ShouldBeFalse();
    });

    [Fact]
    public Task The_notice_bar_has_its_buttons_beside_its_text_and_under_it_on_a_phone() => Run(temp =>
    {
        File.WriteAllText(Store(temp).Path, "{ not json");
        var (window, _) = Open(temp, keepSaved: true);
        var bar = Named<NoticeCard>(window, "NoticeBar");
        var text = Named<TextBlock>(bar, "PART_Text");
        var action = Named<ContentPresenter>(bar, "PART_Action");

        action.Bounds.Left.ShouldBeGreaterThanOrEqualTo(
            text.Bounds.Right, $"action at {action.Bounds}, text at {text.Bounds}");
        Resize(window, 360);

        action.Bounds.Top.ShouldBeGreaterThanOrEqualTo(
            text.Bounds.Bottom, $"action at {action.Bounds}, text at {text.Bounds}");
        Misfits(window).ShouldBeEmpty();
    });

    [Fact]
    public Task Readable_preferences_show_no_notice() => Run(temp =>
    {
        var (window, _) = Open(temp);

        Named<NoticeCard>(window, "NoticeBar").IsVisible.ShouldBeFalse();
    });

    [Fact]
    public Task Preferences_show_the_apps_version_to_copy() => Run(temp =>
    {
        var (window, _) = Open(temp);
        ShowPreferences(window);

        var version = Named<SelectableTextBlock>(window, "Version");
        version.IsEffectivelyVisible.ShouldBeTrue();
        version.Text.ShouldBe(AppVersion.Shown);
    });

    [Fact]
    public Task Where_no_folder_can_be_shown_Preferences_point_to_the_export() => Run(temp =>
    {
        var platform = new FakePlatform { CanOpenFolders = false };
        var (window, _) = Open(temp, platform: platform);
        ShowPreferences(window);

        Named<Button>(window, "OpenFolder").IsEffectivelyVisible.ShouldBeFalse();
        Named<SelectableTextBlock>(window, "LogFolder").IsEffectivelyVisible.ShouldBeFalse();
        Named<TextBlock>(window, "LogExport").Text.ShouldStartWith("To send it, disconnect the reader");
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

        platform.Opened.ShouldBe([sessions]);
        Named<SelectableTextBlock>(window, "LogFolder").Text.ShouldBe(sessions);
        problem.IsVisible.ShouldBeTrue();
        problem.Text.ShouldBe("The folder could not be opened.");

        // The platform gave no cause, so technical details add none.
        Click(window, Technical(window));
        problem.Text.ShouldBe("The folder could not be opened.");

        Click(window, Named<Button>(window, "OpenFolder"));
        problem.IsVisible.ShouldBeFalse();

        Click(window, Named<Button>(window, "OpenFolder"));
        problem.Text.ShouldBe("The folder could not be opened. (disk gone)");
        Named<TextBlock>(window, "SaveProblem").IsVisible.ShouldBeFalse();
        platform.Opened.Count.ShouldBe(3);

        Click(window, Technical(window));
        problem.Text.ShouldBe("The folder could not be opened.");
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
            Named<TextBlock>(window, name).IsVisible.ShouldBeTrue(name);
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
            var palette = fluent.Palettes[variant].ShouldBeOfType<ColorPaletteResources>();
            palette.Accent.ShouldBe(Token(app, "Gs.Accent", variant));
            palette.RegionColor.ShouldBe(Token(app, "Gs.Bg", variant));
            palette.BaseHigh.ShouldBe(Token(app, "Gs.Text", variant));
            palette.ChromeWhite.ShouldBe(Token(app, "Gs.OnAccent", variant));
        }
    });

    [Fact]
    public Task In_the_dark_theme_marks_and_selected_text_on_the_accent_take_its_text_colour() => Run(temp =>
    {
        var (window, _) = Open(temp);
        ShowPreferences(window);
        var dark = Radio(window, "Dark");
        Click(window, dark);
        var toggle = Technical(window);
        Click(window, toggle);
        window.MouseMove(new Point(1, 1));
        Dispatch();

        // Fluent's knob and dot are white, as Gs.OnAccent is in the light theme, so the dark theme checks them.
        window.ActualThemeVariant.ShouldBe(ThemeVariant.Dark);
        toggle.IsChecked.ShouldBe(true);
        var onAccent = Token(window, "Gs.OnAccent", ThemeVariant.Dark);
        var accent = Token(window, "Gs.Accent", ThemeVariant.Dark);
        ColorOf(Named<Border>(toggle, "SwitchKnobBounds").Background).ShouldBe(accent);
        ColorOf(Named<Avalonia.Controls.Shapes.Ellipse>(toggle, "SwitchKnobOn").Fill).ShouldBe(onAccent);
        ColorOf(Named<Avalonia.Controls.Shapes.Ellipse>(dark, "CheckGlyph").Fill).ShouldBe(onAccent);
        ColorOf(Named<SelectableTextBlock>(window, "LogFolder").SelectionForegroundBrush).ShouldBe(onAccent);
    });

    /// <summary>A switch with keyboard focus shows the app's ring, which Fluent draws around a part of it.</summary>
    [Fact]
    public Task A_switch_with_keyboard_focus_shows_the_ring() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        ShowPreferences(window);
        var toggle = Technical(window);
        TabFocus(toggle);
        foreach (var variant in EachTheme(window, vm))
        {
            AssertFocusRing(toggle, variant);
        }
    });

    /// <summary>
    /// One of the focus ring's two bands stands out from every fill a focused control may sit on, by WCAG's 3:1 for
    /// what a control shows: Fluent's ring was the accent alone, the colour of an accent button and of the light
    /// faceplate.
    /// </summary>
    [Fact]
    public Task The_focus_ring_stands_out_on_every_fill() => Run(_ =>
    {
        string[] fills =
        [
            "Gs.Bg", "Gs.Side", "Gs.Hover", "Gs.Border", "Gs.Surface", "Gs.Surface2", "Gs.Surface3", "Gs.Accent",
            "Gs.AccentHover", "Gs.Signal", "Gs.SignalHover", "Gs.OkSoft", "Gs.WarnSoft", "Gs.DangerSoft", "Gs.Changed",
            "Gs.Plate", "Gs.PlateTile", "Gs.PlateLine",
        ];
        var app = Application.Current.ShouldNotBeNull();
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            var (outer, inner) = (Token(app, "Gs.Accent", variant), Token(app, "Gs.OnAccent", variant));
            foreach (var fill in fills)
            {
                var under = Token(app, fill, variant);
                Math.Max(Contrast(outer, under), Contrast(inner, under))
                    .ShouldBeGreaterThanOrEqualTo(3, $"{variant} {fill}");
            }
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
        foreach (var theme in EachTheme(window, vm))
        {
            foreach (var (language, languageName) in new[] { (1, "English"), (2, "Ukrainian") })
            {
                prefs.LanguageChoices[language].Pick();
                for (var index = 0; index < vm.Items.Count; index++)
                {
                    vm.Show(vm.Items[index]);
                    Snapshot(window, $"{theme}-{languageName}-{index}");
                }
            }
        }
    });

    /// <summary>Runs the UI thread's loop, timers too, for up to <paramref name="span"/>, or until done.</summary>
    /// <summary>WCAG's contrast ratio of two opaque colours, from 1 to 21.</summary>
    private static double Contrast(Color a, Color b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);

        static double Luminance(Color c) => (0.2126 * Linear(c.R)) + (0.7152 * Linear(c.G)) + (0.0722 * Linear(c.B));

        static double Linear(byte channel) =>
            channel / 255.0 is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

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
