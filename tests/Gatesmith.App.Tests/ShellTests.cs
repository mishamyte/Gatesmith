namespace Gatesmith.App.Tests;

using System.Collections;
using System.Globalization;
using System.Resources;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gatesmith.App.Localization;
using Gatesmith.App.Preferences;
using Gatesmith.App.ViewModels;
using Gatesmith.App.Views;

/// <summary>
/// The shell in a headless window, driven by mouse and keyboard: navigation, live language and theme changes, saving
/// the choices, the startup path. Each test starts with English and light saved, unless it says otherwise.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class ShellTests(UiSession ui)
{
    private static readonly string[] PageButtons =
        ["ReaderButton", "SettingsButton", "FiltersButton", "FirmwareButton", "HistoryButton", "PreferencesButton"];

    private readonly List<Window> windows = [];

    [Fact]
    public Task The_app_opens_on_the_reader_page() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        Assert.Same(vm.ReaderNav.Page, vm.Current);
        Assert.Equal(["ReaderButton"], Checked(window));
        Assert.Equal("Reader", Title(window));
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

    [Fact]
    public Task Each_language_button_applies_its_language_at_once_and_saves_it() => Run(temp =>
    {
        var (window, _) = Open(temp);
        Click(window, Named<RadioButton>(window, "PreferencesButton"));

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
            "Prefs_LanguageSystem", Languages.NativeName(Languages.Resolve(LanguageChoice.System)));
        Click(window, Radio(window, system));

        Assert.Equal(LanguageChoice.System, Store(temp).Load().Preferences.Language);
        Assert.Equal(Languages.Resolve(LanguageChoice.System).Name, Localizer.Instance.Culture.Name);
    });

    [Fact]
    public Task Each_theme_button_applies_its_theme_at_once_and_saves_it() => Run(temp =>
    {
        var (window, _) = Open(temp);
        Click(window, Named<RadioButton>(window, "PreferencesButton"));

        Click(window, Radio(window, "Dark"));

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Equal(Color.Parse("#111317"), Brush(window, "Gs.Bg"));
        Assert.Equal(ThemeChoice.Dark, Store(temp).Load().Preferences.Theme);
        Assert.Equal(["Dark"], CheckedRadios(window, "theme"));

        Click(window, Radio(window, "Light"));

        Assert.Equal(ThemeVariant.Light, window.ActualThemeVariant);
        Assert.Equal(Color.Parse("#F4F3F0"), Brush(window, "Gs.Bg"));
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
        Click(window, Named<RadioButton>(window, "PreferencesButton"));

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
        Click(window, Named<RadioButton>(window, "PreferencesButton"));
        var toggle = window.GetVisualDescendants().OfType<ToggleSwitch>().Single();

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
        Click(window, Named<RadioButton>(window, "PreferencesButton"));
        var toggle = window.GetVisualDescendants().OfType<ToggleSwitch>().Single();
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
        Click(window, Named<RadioButton>(window, "PreferencesButton"));

        Provider<ISelectionItemProvider>(Radio(window, "Dark")).Select();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Equal(ThemeChoice.Dark, Store(temp).Load().Preferences.Theme);

        Provider<IToggleProvider>(window.GetVisualDescendants().OfType<ToggleSwitch>().Single()).Toggle();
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
        var window = Show(new MainViewModel(prefs));
        Click(window, Named<RadioButton>(window, "PreferencesButton"));

        Assert.Throws<ArgumentException>(() => Click(window, Radio(window, "Dark")));
        Assert.Throws<ArgumentException>(() =>
        {
            Provider<ISelectionItemProvider>(Radio(window, "Same as the system")).Select();
            Dispatcher.UIThread.RunJobs();
        });
        Assert.Throws<ArgumentException>(
            () => Click(window, window.GetVisualDescendants().OfType<ToggleSwitch>().Single()));
    });

    /// <summary>Only the disk's errors show as "could not be opened"; anything else is a bug and crashes.</summary>
    [Fact]
    public Task An_unexpected_error_opening_the_folder_is_not_shown_as_a_problem() => Run(temp =>
    {
        var (window, _) = Open(temp, platform: new FakePlatform(_ => throw new InvalidOperationException("bug")));
        Click(window, Named<RadioButton>(window, "PreferencesButton"));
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
        Click(window, Named<RadioButton>(window, "PreferencesButton"));
        Directory.CreateDirectory(Store(temp).Path + ".tmp");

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
        Click(window, Named<RadioButton>(window, "PreferencesButton"));
        Assert.False(Named<TextBlock>(window, "SaveProblem").IsVisible);
        var blocker = Store(temp).Path + ".tmp";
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

        Click(window, Named<RadioButton>(window, "PreferencesButton"));

        Assert.Equal(["Русский"], CheckedRadios(window, "language"));
        Assert.Equal(["Тёмная"], CheckedRadios(window, "theme"));
        Assert.True(window.GetVisualDescendants().OfType<ToggleSwitch>().Single().IsChecked);
        Assert.Equal(saved, File.ReadAllText(Store(temp).Path));
    });

    [Fact]
    public Task A_damaged_preferences_file_says_the_defaults_apply_and_why_with_technical_details() => Run(temp =>
    {
        File.WriteAllText(Store(temp).Path, "{ not json");

        var (window, vm) = Open(temp, keepSaved: true);
        Click(window, Named<RadioButton>(window, "PreferencesButton"));

        // The defaults follow the system's language, so the expected text comes from the tables.
        var notRead = Localizer.Instance["Prefs_NotRead"];
        Assert.Equal(AppPreferences.Default, vm.Preferences.Current);
        Assert.Equal(notRead, Named<TextBlock>(window, "ReadProblem").Text);
        Assert.True(Named<TextBlock>(window, "ReadProblem").IsVisible);

        Click(window, window.GetVisualDescendants().OfType<ToggleSwitch>().Single());

        var shown = Named<TextBlock>(window, "ReadProblem").Text;
        Assert.StartsWith(notRead + " (", shown);
        Assert.True(shown!.Length > notRead.Length + 3);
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
        Click(window, Named<RadioButton>(window, "PreferencesButton"));
        var sessions = Path.Combine(temp.Path, "sessions");
        var problem = Named<TextBlock>(window, "FolderProblem");

        Click(window, Named<Button>(window, "OpenFolder"));

        Assert.Equal([sessions], platform.Opened);
        Assert.Equal(sessions, Named<SelectableTextBlock>(window, "LogFolder").Text);
        Assert.True(problem.IsVisible);
        Assert.Equal("The folder could not be opened.", problem.Text);

        // The platform gave no cause, so technical details add none.
        Click(window, window.GetVisualDescendants().OfType<ToggleSwitch>().Single());
        Assert.Equal("The folder could not be opened.", problem.Text);

        Click(window, Named<Button>(window, "OpenFolder"));
        Assert.False(problem.IsVisible);

        Click(window, Named<Button>(window, "OpenFolder"));
        Assert.Equal("The folder could not be opened. (disk gone)", problem.Text);
        Assert.False(Named<TextBlock>(window, "SaveProblem").IsVisible);
        Assert.Equal(3, platform.Opened.Count);

        Click(window, window.GetVisualDescendants().OfType<ToggleSwitch>().Single());
        Assert.Equal("The folder could not be opened.", problem.Text);
    });

    [Fact]
    public Task Every_text_shown_in_Ukrainian_comes_from_the_Ukrainian_table() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        Click(window, Named<RadioButton>(window, "PreferencesButton"));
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
        Click(window, Named<RadioButton>(window, "PreferencesButton"));
        Click(window, Radio(window, "Українська"));
        Directory.CreateDirectory(Store(temp).Path + ".tmp");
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
    /// Renders every page in both themes, in English and Ukrainian. Writes PNG files for a look by eye when the
    /// variable GATESMITH_SNAPSHOTS names a folder.
    /// </summary>
    [Fact]
    public Task Every_page_renders() => Run(temp =>
    {
        var folder = Environment.GetEnvironmentVariable("GATESMITH_SNAPSHOTS");
        var (window, vm) = Open(temp);
        var prefs = vm.Preferences;

        foreach (var (theme, themeName) in new[] { (1, "Light"), (2, "Dark") })
        {
            foreach (var (language, languageName) in new[] { (1, "English"), (2, "Ukrainian") })
            {
                prefs.ThemeChoices[theme].Pick();
                prefs.LanguageChoices[language].Pick();
                for (var index = 0; index < vm.Items.Count; index++)
                {
                    vm.Show(vm.Items[index]);
                    Dispatcher.UIThread.RunJobs();
                    var frame = window.CaptureRenderedFrame();

                    Assert.NotNull(frame);
                    if (!string.IsNullOrEmpty(folder))
                    {
                        Directory.CreateDirectory(folder);
                        var file = Path.Combine(folder, $"{themeName}-{languageName}-{index}.png");
                        frame.Save(file, PngBitmapEncoderOptions.Default);
                    }
                }
            }
        }
    });

    private static PreferencesStore Store(TempFolder temp) => new(temp.File("preferences.json"));

    /// <summary>Every text shown is a Ukrainian string, a name, a language's own name, or the log folder.</summary>
    private static void AssertAllUkrainian(Window window, MainViewModel vm, string where)
    {
        var allowed = new ResourceManager("Gatesmith.App.Localization.Strings", typeof(Localizer).Assembly)
            .GetResourceSet(CultureInfo.GetCultureInfo("uk"), true, false)!
            .Cast<DictionaryEntry>()
            .Select(e => (string)e.Value!)
            .Concat(
            [
                "Gatesmith", "English", "Українська", "Русский", vm.Preferences.LogFolder,
                Localizer.Instance.Format(
                    "Prefs_LanguageSystem", Languages.NativeName(Languages.Resolve(LanguageChoice.System))),
            ])
            .ToHashSet();

        foreach (var text in Texts(window).Where(t => !string.IsNullOrEmpty(t)))
        {
            Assert.True(allowed.Contains(text!), $"{where}: '{text}' is not in the Ukrainian table");
        }
    }

    private static void Click(Window window, Control control)
    {
        control.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException(control + " is not in the window");
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Window window, Key key, PhysicalKey physical, string? text = null)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, text);
        window.KeyRelease(key, RawInputModifiers.None, physical, text);
        Dispatcher.UIThread.RunJobs();
    }

    private static T Named<T>(Visual root, string name)
        where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static RadioButton Radio(Visual root, string label) =>
        root.GetVisualDescendants().OfType<RadioButton>().Single(b => b.Content as string == label);

    /// <summary>The names of the checked navigation buttons.</summary>
    private static List<string?> Checked(Visual root) =>
        root.GetVisualDescendants().OfType<RadioButton>()
            .Where(b => b.GroupName == "nav" && b.IsChecked == true)
            .Select(b => b.Name)
            .ToList();

    /// <summary>The labels of the checked radio buttons in a group.</summary>
    private static List<string?> CheckedRadios(Visual root, string group) =>
        root.GetVisualDescendants().OfType<RadioButton>()
            .Where(b => b.GroupName == group && b.IsChecked == true)
            .Select(b => b.Content as string)
            .ToList();

    /// <summary>A navigation button's text.</summary>
    private static string? Label(RadioButton button) =>
        button.GetVisualDescendants().OfType<TextBlock>().Single().Text;

    /// <summary>The shown page's title.</summary>
    private static string? Title(Visual root) => Named<TextBlock>(root, "Title").Text;

    private static List<string?> Texts(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();

    private static Color Brush(Window window, string key) =>
        window.TryFindResource(key, window.ActualThemeVariant, out var value) && value is ISolidColorBrush b
            ? b.Color
            : throw new InvalidOperationException(key + " not found");

    private static T Provider<T>(Control control)
        where T : class =>
        ControlAutomationPeer.CreatePeerForElement(control).GetProvider<T>()
            ?? throw new InvalidOperationException($"{control} has no {typeof(T).Name}");

    private static Color Token(Application app, string key, ThemeVariant variant) =>
        app.TryGetResource(key, variant, out var value) && value is ISolidColorBrush b
            ? b.Color
            : throw new InvalidOperationException(key + " not found");

    /// <summary>
    /// A shown main window through the app's startup path, with its data in the temp folder. English and light are
    /// saved there first, unless <paramref name="keepSaved"/>.
    /// </summary>
    private (Window Window, MainViewModel Vm) Open(TempFolder temp, bool keepSaved = false, IPlatform? platform = null)
    {
        if (!keepSaved)
        {
            Store(temp).Save(new AppPreferences(LanguageChoice.English, ThemeChoice.Light, false));
        }

        var vm = GatesmithApp.CreateMain(temp.Path, platform ?? new FakePlatform());
        return (Show(vm), vm);
    }

    private Window Show(MainViewModel vm)
    {
        var window = new MainWindow { DataContext = vm, Width = 1180, Height = 780 };
        windows.Add(window);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private Task Run(Action<TempFolder> test) => Run(temp =>
    {
        test(temp);
        return Task.CompletedTask;
    });

    /// <summary>Runs on the UI thread in English and light, and leaves English behind for the next test.</summary>
    private Task Run(Func<TempFolder, Task> test) =>
        ui.Session.Dispatch(
            async () =>
            {
                using var temp = new TempFolder();
                Appearance.Apply(new AppPreferences(LanguageChoice.English, ThemeChoice.Light, false));
                try
                {
                    await test(temp);
                }
                finally
                {
                    foreach (var w in windows)
                    {
                        w.Close();
                    }

                    Localizer.Instance.Use(LanguageChoice.English);
                }

                return true;
            },
            CancellationToken.None);
}
