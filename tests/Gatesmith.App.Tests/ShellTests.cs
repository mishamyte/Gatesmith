namespace Gatesmith.App.Tests;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gatesmith.App.Localization;
using Gatesmith.App.Preferences;
using Gatesmith.App.ViewModels;
using Gatesmith.App.Views;

/// <summary>
/// The shell in a headless window, driven by mouse and keyboard: navigation, live language and theme changes, saving
/// the choices, the startup path.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class ShellTests(UiSession ui)
{
    private readonly List<Window> windows = [];

    [Fact]
    public Task The_app_opens_on_the_reader_page() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        Assert.Same(vm.ReaderNav.Page, vm.Current);
        Assert.True(Named<RadioButton>(window, "ReaderButton").IsChecked);
        Assert.Equal("Reader", PageTitle(window));
    });

    [Fact]
    public Task Clicking_an_item_shows_its_page() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        Click(window, Named<RadioButton>(window, "SettingsButton"));

        Assert.Same(vm.SettingsNav.Page, vm.Current);
        Assert.Equal("Settings", PageTitle(window));
        Assert.Equal([vm.SettingsNav], vm.Items.Where(i => i.IsSelected));
        Assert.False(Named<RadioButton>(window, "ReaderButton").IsChecked);
    });

    [Fact]
    public Task Exactly_one_item_is_selected_whatever_sets_it() => Run(temp =>
    {
        var (_, vm) = Open(temp);

        vm.ReaderNav.IsSelected = false;
        Assert.Equal([vm.ReaderNav], vm.Items.Where(i => i.IsSelected));

        vm.HistoryNav.IsSelected = true;
        Assert.Equal([vm.HistoryNav], vm.Items.Where(i => i.IsSelected));
        Assert.Same(vm.HistoryNav.Page, vm.Current);
    });

    [Fact]
    public Task Tab_goes_through_the_navigation_from_top_to_bottom() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        Named<RadioButton>(window, "ReaderButton").Focus(NavigationMethod.Tab);
        var order = new List<string?>();
        for (var i = 0; i < 6; i++)
        {
            order.Add((window.FocusManager?.GetFocusedElement() as Control)?.Name);
            Press(window, Key.Tab, PhysicalKey.Tab);
        }

        Assert.Equal(
            ["ReaderButton", "SettingsButton", "FiltersButton", "FirmwareButton", "HistoryButton", "PreferencesButton"],
            order);

        Named<RadioButton>(window, "SettingsButton").Focus(NavigationMethod.Tab);
        Press(window, Key.Space, PhysicalKey.Space, " ");
        Assert.Same(vm.SettingsNav.Page, vm.Current);
    });

    [Fact]
    public Task A_language_chosen_with_its_button_shows_at_once_and_is_saved() => Run(temp =>
    {
        var (window, _) = Open(temp);
        Click(window, Named<RadioButton>(window, "PreferencesButton"));

        Click(window, Radio(window, "Українська"));

        Assert.Contains("Зчитувач", Texts(window));
        Assert.Equal("Параметри", PageTitle(window, "PreferencesTitle"));
        Assert.True(Radio(window, "Українська").IsChecked);
        Assert.False(Radio(window, "English").IsChecked);
        Assert.NotNull(Radio(window, "Темна"));
        Assert.NotNull(Radio(window, "Як у системі (" + Languages.NativeName(Languages.Resolve(LanguageChoice.System)) + ")"));
        Assert.Equal(LanguageChoice.Ukrainian, Store(temp).Load().Preferences.Language);
    });

    [Fact]
    public Task A_theme_chosen_with_its_button_applies_at_once_and_is_saved() => Run(temp =>
    {
        var (window, _) = Open(temp);
        Click(window, Named<RadioButton>(window, "PreferencesButton"));

        Click(window, Radio(window, "Dark"));

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Equal(Color.Parse("#111317"), Brush(window, "Gs.Bg"));
        Assert.Equal(ThemeChoice.Dark, Store(temp).Load().Preferences.Theme);

        Click(window, Radio(window, "Same as the system"));

        Assert.Equal(ThemeVariant.Default, Application.Current!.RequestedThemeVariant);
        Assert.Equal(ThemeChoice.System, Store(temp).Load().Preferences.Theme);
        Assert.True(Radio(window, "Same as the system").IsChecked);
        Assert.False(Radio(window, "Dark").IsChecked);
    });

    [Fact]
    public Task The_technical_details_switch_is_saved() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        Click(window, Named<RadioButton>(window, "PreferencesButton"));

        Click(window, window.GetVisualDescendants().OfType<ToggleSwitch>().Single());

        Assert.True(vm.Preferences.ShowTechnical);
        Assert.True(Store(temp).Load().Preferences.ShowTechnical);
    });

    [Fact]
    public Task A_choice_that_cannot_be_saved_still_applies_and_says_so_until_a_save_works() => Run(temp =>
    {
        var root = temp.File("blocked");
        File.WriteAllText(root, string.Empty);
        var (window, vm) = Open(temp, root);
        Click(window, Named<RadioButton>(window, "PreferencesButton"));
        Assert.False(Named<TextBlock>(window, "SaveProblem").IsVisible);

        Click(window, Radio(window, "Dark"));

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Equal("Your choice could not be saved. It applies until the app closes.", vm.Preferences.SaveProblem);
        Assert.True(Named<TextBlock>(window, "SaveProblem").IsVisible);

        File.Delete(root);
        Click(window, Radio(window, "Light"));

        Assert.Null(vm.Preferences.SaveProblem);
        Assert.False(Named<TextBlock>(window, "SaveProblem").IsVisible);
        Assert.Equal(ThemeChoice.Light, new PreferencesStore(Path.Combine(root, "preferences.json")).Load().Preferences.Theme);
    });

    [Fact]
    public Task The_saved_choices_apply_when_the_app_opens() => Run(temp =>
    {
        Store(temp).Save(new AppPreferences(LanguageChoice.Russian, ThemeChoice.Dark, true));

        var (window, vm) = Open(temp, keepSaved: true);

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Equal("Считыватель", PageTitle(window));
        Assert.True(vm.Preferences.ShowTechnical);
        Assert.Null(vm.Preferences.SaveProblem);
    });

    [Fact]
    public Task A_damaged_preferences_file_says_the_defaults_apply() => Run(temp =>
    {
        File.WriteAllText(Store(temp).Path, "{ not json");

        var (_, vm) = Open(temp, keepSaved: true);
        Localizer.Instance.Use(LanguageChoice.English);

        Assert.Equal(AppPreferences.Default, vm.Preferences.Current);
        Assert.Equal("Your saved preferences could not be read, so the defaults apply.", vm.Preferences.SaveProblem);
    });

    [Fact]
    public Task Opening_the_log_folder_says_when_it_fails_and_why_with_technical_details() => Run(async temp =>
    {
        var answers = new Queue<Func<Task<bool>>>(
        [
            () => Task.FromResult(false),
            () => Task.FromResult(true),
            () => throw new IOException("disk gone"),
        ]);
        var platform = new FakePlatform(_ => answers.Dequeue()());
        var (window, vm) = Open(temp, platform: platform);
        var prefs = vm.Preferences;

        await prefs.OpenLogFolderCommand.ExecuteAsync(null);
        Assert.Equal("The folder could not be opened.", prefs.FolderProblem);
        Assert.Equal([prefs.LogFolder], platform.Opened);

        await prefs.OpenLogFolderCommand.ExecuteAsync(null);
        Assert.Null(prefs.FolderProblem);

        prefs.ShowTechnical = true;
        await prefs.OpenLogFolderCommand.ExecuteAsync(null);
        Assert.Equal("The folder could not be opened. (disk gone)", prefs.FolderProblem);
        Assert.Null(prefs.SaveProblem);

        Click(window, Named<RadioButton>(window, "PreferencesButton"));
        Assert.True(Named<TextBlock>(window, "FolderProblem").IsVisible);
        Assert.Equal(prefs.LogFolder, Named<SelectableTextBlock>(window, "LogFolder").Text);
    });

    /// <summary>
    /// Renders every page in both themes, in English and Ukrainian, choosing them as the user does. Writes PNG files
    /// for a look by eye when the variable GATESMITH_SNAPSHOTS names a folder.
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
                prefs.ThemeChoices[theme].IsSelected = true;
                prefs.LanguageChoices[language].IsSelected = true;
                foreach (var item in vm.Items)
                {
                    vm.Show(item);
                    Dispatcher.UIThread.RunJobs();
                    var frame = window.CaptureRenderedFrame();

                    Assert.NotNull(frame);
                    if (!string.IsNullOrEmpty(folder))
                    {
                        Directory.CreateDirectory(folder);
                        var index = vm.Items.ToList().IndexOf(item);
                        var file = Path.Combine(folder, $"{themeName}-{languageName}-{index}.png");
                        frame.Save(file, PngBitmapEncoderOptions.Default);
                    }
                }
            }
        }
    });

    private static PreferencesStore Store(TempFolder temp) => new(temp.File("preferences.json"));

    private static void Click(Window window, Control control)
    {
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

    private static string? PageTitle(Visual root, string name = "Title") => Named<TextBlock>(root, name).Text;

    private static List<string?> Texts(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();

    private static Color Brush(Window window, string key) =>
        window.TryFindResource(key, window.ActualThemeVariant, out var value) && value is ISolidColorBrush b
            ? b.Color
            : throw new InvalidOperationException(key + " not found");

    /// <summary>
    /// A shown main window through the app's startup path, with its data under <paramref name="root"/> (the temp
    /// folder by default). English and light are saved there first, unless <paramref name="keepSaved"/>; where they
    /// cannot be saved, English is applied after the start.
    /// </summary>
    private (Window Window, MainViewModel Vm) Open(
        TempFolder temp, string? root = null, bool keepSaved = false, IPlatform? platform = null)
    {
        root ??= temp.Path;
        var saved = false;
        if (!keepSaved && !File.Exists(root))
        {
            new PreferencesStore(Path.Combine(root, "preferences.json"))
                .Save(new AppPreferences(LanguageChoice.English, ThemeChoice.Light, false));
            saved = true;
        }

        var vm = GatesmithApp.CreateMain(root, platform ?? new FakePlatform());
        if (!keepSaved && !saved)
        {
            Localizer.Instance.Use(LanguageChoice.English);
        }

        var window = new MainWindow { DataContext = vm, Width = 1180, Height = 780 };
        windows.Add(window);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, vm);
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
