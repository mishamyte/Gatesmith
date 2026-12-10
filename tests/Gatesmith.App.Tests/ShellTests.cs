namespace Gatesmith.App.Tests;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gatesmith.App.Localization;
using Gatesmith.App.Preferences;
using Gatesmith.App.ViewModels;
using Gatesmith.App.Views;

/// <summary>The shell in a headless window: navigation, live language and theme changes, saving the choices.</summary>
[Collection(UiCollection.Name)]
public sealed class ShellTests(UiSession ui)
{
    [Fact]
    public Task The_app_opens_on_the_reader_page() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        Assert.Same(vm.ReaderNav.Page, vm.Current);
        Assert.True(Named<RadioButton>(window, "ReaderButton").IsChecked);
        Assert.Equal("Reader", PageTitle(window));
    });

    [Fact]
    public Task Choosing_an_item_shows_its_page() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        Named<RadioButton>(window, "SettingsButton").IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Same(vm.SettingsNav.Page, vm.Current);
        Assert.False(vm.ReaderNav.IsSelected);
        Assert.Equal("Settings", PageTitle(window));
    });

    [Fact]
    public Task A_new_language_shows_at_once_and_is_saved() => Run(temp =>
    {
        var (window, vm) = Open(temp);
        Named<RadioButton>(window, "PreferencesButton").IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        vm.Preferences.LanguageChoices[2].IsSelected = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(Texts(window), t => t == "Зчитувач");
        Assert.Contains(Texts(window), t => t == "Параметри");
        Assert.Equal(LanguageChoice.Ukrainian, Store(temp).Load().Language);
        Assert.Equal([false, false, true, false], vm.Preferences.LanguageChoices.Select(c => c.IsSelected));
    });

    [Fact]
    public Task A_new_theme_applies_at_once_and_is_saved() => Run(temp =>
    {
        var (window, vm) = Open(temp);

        vm.Preferences.ThemeChoices[2].IsSelected = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Equal(Color.Parse("#111317"), Brush(window, "Gs.Bg"));
        Assert.Equal(ThemeChoice.Dark, Store(temp).Load().Theme);

        vm.Preferences.ThemeChoices[1].IsSelected = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(ThemeVariant.Light, window.ActualThemeVariant);
        Assert.Equal(Color.Parse("#F4F3F0"), Brush(window, "Gs.Bg"));
    });

    [Fact]
    public Task A_choice_that_cannot_be_saved_still_applies_and_says_so() => Run(temp =>
    {
        File.WriteAllText(temp.File("blocker"), string.Empty);
        var store = new PreferencesStore(Path.Combine(temp.File("blocker"), "preferences.json"));
        var (window, vm) = Open(temp, store);
        Named<RadioButton>(window, "PreferencesButton").IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        vm.Preferences.ThemeChoices[2].IsSelected = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.StartsWith("Your choice could not be saved", vm.Preferences.Problem);
        Assert.True(Named<TextBlock>(window, "Problem").IsVisible);
    });

    [Fact]
    public Task The_saved_choices_apply_when_the_app_opens() => Run(temp =>
    {
        Store(temp).Save(new AppPreferences(LanguageChoice.Russian, ThemeChoice.Dark, true));

        var (window, vm) = Open(temp, Store(temp), keepSaved: true);

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Equal("Считыватель", PageTitle(window));
        Assert.True(vm.Preferences.ShowTechnical);
    });

    [Fact]
    public Task Opening_the_log_folder_that_fails_says_so() => Run(async temp =>
    {
        var vm = new MainViewModel(Store(temp), temp.File("sessions"), _ => Task.FromResult(false));

        await vm.Preferences.OpenLogFolderCommand.ExecuteAsync(null);

        Assert.StartsWith("The folder could not be opened", vm.Preferences.Problem);
    });

    /// <summary>
    /// Renders every page in both themes and both alphabets as PNG files, for a look by eye, when the variable
    /// GATESMITH_SNAPSHOTS names a folder.
    /// </summary>
    [Fact]
    public Task Every_page_renders() => Run(temp =>
    {
        var folder = Environment.GetEnvironmentVariable("GATESMITH_SNAPSHOTS");
        var (window, vm) = Open(temp);

        foreach (var theme in new[] { ThemeChoice.Light, ThemeChoice.Dark })
        {
            foreach (var language in new[] { LanguageChoice.English, LanguageChoice.Ukrainian })
            {
                Appearance.Apply(new AppPreferences(language, theme, false));
                foreach (var item in vm.Items)
                {
                    item.IsSelected = true;
                    Dispatcher.UIThread.RunJobs();
                    var frame = window.CaptureRenderedFrame();

                    Assert.NotNull(frame);
                    if (!string.IsNullOrEmpty(folder))
                    {
                        Directory.CreateDirectory(folder);
                        var index = vm.Items.ToList().IndexOf(item);
                        frame.Save(Path.Combine(folder, $"{theme}-{language}-{index}.png"), PngBitmapEncoderOptions.Default);
                    }
                }
            }
        }
    });

    private static PreferencesStore Store(TempFolder temp) => new(temp.File("preferences.json"));

    /// <summary>A shown main window in English and light, unless <paramref name="keepSaved"/>.</summary>
    private static (Window Window, MainViewModel Vm) Open(
        TempFolder temp, PreferencesStore? store = null, bool keepSaved = false)
    {
        store ??= Store(temp);
        if (!keepSaved)
        {
            Appearance.Apply(new AppPreferences(LanguageChoice.English, ThemeChoice.Light, false));
            try
            {
                store.Save(new AppPreferences(LanguageChoice.English, ThemeChoice.Light, false));
            }
            catch (IOException)
            {
            }
        }

        var vm = new MainViewModel(store, temp.File("sessions"), _ => Task.FromResult(true));
        var window = new MainWindow { DataContext = vm, Width = 1180, Height = 780 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, vm);
    }

    private static T Named<T>(Visual root, string name)
        where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static string? PageTitle(Visual root) => Named<TextBlock>(root, "Title").Text;

    private static List<string?> Texts(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();

    private static Color Brush(Window window, string key) =>
        window.TryFindResource(key, window.ActualThemeVariant, out var value) && value is ISolidColorBrush b
            ? b.Color
            : throw new InvalidOperationException(key + " not found");

    private Task Run(Action<TempFolder> test) => Run(temp =>
    {
        test(temp);
        return Task.CompletedTask;
    });

    private Task Run(Func<TempFolder, Task> test) =>
        ui.Session.Dispatch(
            async () =>
            {
                using var temp = new TempFolder();
                try
                {
                    await test(temp);
                }
                finally
                {
                    Appearance.Apply(AppPreferences.Default);
                }

                return true;
            },
            CancellationToken.None);
}
