namespace Gatesmith.App.Tests;

using System.Collections;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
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
/// A test that drives the app in a headless window: each test runs on the UI thread with a new app in a temp folder,
/// and the helpers click, type and look the way a user would.
/// </summary>
public abstract class UiTest(UiSession ui)
{
    private readonly List<Window> windows = [];

    protected static PreferencesStore Store(TempFolder temp) => new(temp.File(PreferencesStore.FileName));

    /// <summary>
    /// Every text shown is a Ukrainian string, a name, a language's own name, the log folder, the app's version, or a
    /// number.
    /// </summary>
    protected static void AssertAllUkrainian(Window window, MainViewModel vm, string where)
    {
        var allowed = Localizer.Strings
            .GetResourceSet(CultureInfo.GetCultureInfo("uk"), true, false)!
            .Cast<DictionaryEntry>()
            .Select(e => (string)e.Value!)
            .Concat(
            [
                "Gatesmith", "English", "Українська", "Русский", vm.Preferences.LogFolder, vm.Preferences.Version,
                Localizer.Instance.Format(
                    "Prefs_LanguageSystem", Languages.NativeName(LanguageChoice.System)),
            ])
            .ToHashSet();

        foreach (var text in Texts(window).Where(t => !string.IsNullOrEmpty(t) && !t.All(char.IsAsciiDigit)))
        {
            allowed.Contains(text!).ShouldBeTrue($"{where}: '{text}' is not in the Ukrainian table");
        }
    }

    /// <summary>Clicks <paramref name="control"/> in <paramref name="window"/>, or in the popup it is in.</summary>
    protected static void Click(TopLevel window, Control control)
    {
        control.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException(control + " is not in the window");
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    protected static void Press(Window window, Key key, PhysicalKey physical, string? text = null)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, text);
        window.KeyRelease(key, RawInputModifiers.None, physical, text);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Runs the jobs posted to the UI thread, as the app's dispatcher would next.</summary>
    protected static void Dispatch() => Dispatcher.UIThread.RunJobs();

    /// <summary>Sizes <paramref name="window"/> past its minimum, as a phone is or a narrowed window may be.</summary>
    protected static void Resize(Window window, double width, double height = 840)
    {
        window.MinWidth = 0;
        window.Width = width;
        window.Height = height;
        Dispatch();
    }

    /// <summary>Switches the app to each of its languages in turn, through Preferences, and gives its name.</summary>
    protected static IEnumerable<string> EachLanguage(Window window, MainViewModel vm)
    {
        foreach (var language in new[] { "English", "Українська", "Русский" })
        {
            vm.Show(vm.PreferencesNav);
            Dispatch();
            Click(window, Radio(window, language));
            yield return language;
        }
    }

    /// <summary>
    /// Switches the app to the light theme, then the dark, from code (the page shown stays), and gives the theme.
    /// </summary>
    protected static IEnumerable<ThemeVariant> EachTheme(Window window, MainViewModel vm)
    {
        foreach (var (choice, variant) in new[] { (1, ThemeVariant.Light), (2, ThemeVariant.Dark) })
        {
            vm.Preferences.ThemeChoices[choice].Pick();
            Dispatch();
            window.ActualThemeVariant.ShouldBe(variant);
            yield return variant;
        }
    }

    /// <summary>
    /// Focuses <paramref name="control"/> as Tab does, which draws its focus ring. The control must not have focus
    /// already: focusing it again does nothing, so draws no ring.
    /// </summary>
    protected static void TabFocus(Control control)
    {
        control.IsFocused.ShouldBeFalse($"{control} has focus already, so Tab would draw no ring");
        control.Focus(NavigationMethod.Tab).ShouldBeTrue();
    }

    /// <summary>
    /// The focus rings drawn around <paramref name="control"/>, or around a part of its template: a template may
    /// mark one (<c>TemplatedControl.IsTemplateFocusTarget</c>), as Fluent's switch does its track and the gap after.
    /// </summary>
    protected static IEnumerable<Control> FocusRings(Control control) =>
        AdornerLayer.GetAdornerLayer(control).ShouldNotBeNull().Children
            .Where(c => AdornerLayer.GetAdornedElement(c) is { } on
                && (on == control || on.TemplatedParent == control));

    /// <summary>
    /// Checks the app's focus ring around <paramref name="control"/>: 2 px of Gs.Accent outside 2 px of Gs.OnAccent.
    /// Only Tab or an arrow key draws one.
    /// </summary>
    protected static void AssertFocusRing(Control control, ThemeVariant variant)
    {
        control.Classes.Contains(":focus-visible").ShouldBeTrue($"{control} was not focused by Tab or an arrow key");
        var ring = FocusRings(control).ShouldHaveSingleItem($"{control}, {variant}").ShouldBeOfType<Border>();
        var inner = ring.Child.ShouldBeOfType<Border>();
        ring.BorderThickness.ShouldBe(new Thickness(2));

        // The inner band tells the app's ring from Fluent's, whose outer band is the same: its inner one is 1 px of a
        // translucent colour.
        inner.BorderThickness.ShouldBe(new Thickness(2));
        ColorOf(ring.BorderBrush).ShouldBe(Token(control, "Gs.Accent", variant));
        ColorOf(inner.BorderBrush).ShouldBe(Token(control, "Gs.OnAccent", variant));
    }

    /// <summary>One port watch, as the app's timer runs it: its listing finishes off the UI thread.</summary>
    protected static void Watch(MainViewModel vm) => Until(vm.AutoConnect.WatchAsync());

    /// <summary>Runs the UI thread's jobs until <paramref name="task"/> ends, then passes on what it threw.</summary>
    protected static void Until(Task task)
    {
        while (!task.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Yield();
        }

        task.GetAwaiter().GetResult();
        Dispatch();
    }

    /// <summary>Moves a wait for master mode on <paramref name="seconds"/> seconds, as the app's timer does.</summary>
    protected static void Tick(MainViewModel vm, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            Until(vm.FiltersPage.WaitTickAsync());
        }
    }

    /// <summary>Sets the protocol to Wiegand 26 on the settings page and applies it.</summary>
    protected static void ChangeProtocol(Window window)
    {
        ShowSettings(window);
        Pick(window, "Protocol", "Wiegand 26");
        Click(window, Named<Button>(window, "Review"));
        Click(window, Named<Button>(window, "Apply"));
    }

    protected static void ShowPreferences(Window window) =>
        Click(window, Named<RadioButton>(window, "PreferencesButton"));

    protected static void ShowReader(Window window) => Click(window, Named<RadioButton>(window, "ReaderButton"));

    protected static void ShowSettings(Window window) => Click(window, Named<RadioButton>(window, "SettingsButton"));

    protected static void ShowFilters(Window window) => Click(window, Named<RadioButton>(window, "FiltersButton"));

    protected static void ShowFirmware(Window window) => Click(window, Named<RadioButton>(window, "FirmwareButton"));

    protected static void ShowHistory(Window window) => Click(window, Named<RadioButton>(window, "HistoryButton"));

    protected static ToggleSwitch Technical(Visual root) => Named<ToggleSwitch>(root, "Technical");

    /// <summary>The heading of the outcome mark named <paramref name="name"/>.</summary>
    protected static string? Said(Visual root, string name) => Named<OutcomeMark>(root, name).Text;

    /// <summary>The tone of the outcome mark named <paramref name="name"/>: ok, bad, or none (yellow).</summary>
    protected static string[] Marks(Visual root, string name) =>
        [.. Named<OutcomeMark>(root, name).Classes.Where(c => c is "ok" or "bad")];

    /// <summary>Presses the platform's back button: whether the app handled it, so the platform does nothing.</summary>
    protected static bool PressBack(Window window)
    {
        var back = new RoutedEventArgs(TopLevel.BackRequestedEvent);
        window.RaiseEvent(back);
        return back.Handled;
    }

    /// <summary>
    /// The reader notices of the page shown: connect, read again, an update running or unfinished, a reader not
    /// answering, what the read lacks.
    /// </summary>
    protected static ReaderNoticesView Notices(Visual root) =>
        root.GetVisualDescendants().OfType<ReaderNoticesView>().Single();

    /// <summary>
    /// A button of the parameters card's bar: Review, or Discard, which the card hides (its presets set the factory
    /// settings).
    /// </summary>
    protected static Button CardBar(Window window, string name) =>
        Named<Button>(Named<PendingBar>(window, "CardPending"), name);

    /// <summary>Sends the parameters card under review.</summary>
    protected static void SendCard(Window window) =>
        Click(window, Named<Button>(Named<ReviewCard>(window, "CardReviewCard"), "Apply"));

    protected static T Named<T>(Visual root, string name)
        where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    /// <summary>The <typeparamref name="T"/> a screen reader names <paramref name="caption"/>.</summary>
    protected static T Spoken<T>(Visual root, string caption)
        where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetName(c) == caption);

    /// <summary>The drop-down a screen reader names <paramref name="caption"/>.</summary>
    protected static ComboBox Box(Visual root, string caption) => Spoken<ComboBox>(root, caption);

    /// <summary>Picks an option of a list setting, as choosing it in the drop-down does.</summary>
    protected static void Pick(Visual root, string caption, string option)
    {
        var box = Box(root, caption);
        box.SelectedItem = box.Items.Cast<Choice>().Single(c => c.Label == option);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The number box a screen reader names <paramref name="caption"/>.</summary>
    protected static NumericUpDown Number(Visual root, string caption) => Spoken<NumericUpDown>(root, caption);

    /// <summary>The switch a screen reader names <paramref name="caption"/>.</summary>
    protected static ToggleSwitch Toggle(Visual root, string caption) => Spoken<ToggleSwitch>(root, caption);

    protected static RadioButton Radio(Visual root, string label) =>
        root.GetVisualDescendants().OfType<RadioButton>().Single(b => b.Content as string == label);

    /// <summary>The names of the checked navigation buttons.</summary>
    protected static List<string?> Checked(Visual root) =>
        root.GetVisualDescendants().OfType<RadioButton>()
            .Where(b => b.GroupName == "nav" && b.IsChecked == true)
            .Select(b => b.Name)
            .ToList();

    /// <summary>The labels of the checked radio buttons in a group.</summary>
    protected static List<string?> CheckedRadios(Visual root, string group) =>
        root.GetVisualDescendants().OfType<RadioButton>()
            .Where(b => b.GroupName == group && b.IsChecked == true)
            .Select(b => b.Content as string)
            .ToList();

    /// <summary>A navigation button's text.</summary>
    protected static string? Label(RadioButton button) =>
        button.GetVisualDescendants().OfType<TextBlock>().Single().Text;

    /// <summary>The shown page's title.</summary>
    protected static string? Title(Visual root) => Named<TextBlock>(root, "PART_Title").Text;

    /// <summary>
    /// What does not fit on the page shown: a card squeezed into a column too narrow to read (the card class, a
    /// notice, the faceplate, or anything a PairPanel lays out), and text cut off.
    /// </summary>
    protected static IEnumerable<string> Misfits(Visual root) =>
        root.GetVisualDescendants().OfType<Control>()
            .Where(c => c.Classes.Contains("card") || c is NoticeCard or Faceplate || c.Parent is PairPanel)
            .Where(c => c.IsEffectivelyVisible && c.Bounds.Width < 200)
            .Select(c => $"{c.Name ?? "a card"} {c.Bounds.Width:0} wide")
            .Concat(Clipped(root));

    /// <summary>
    /// The texts shown cut off: a line wider than its block, which happens when its column or button is narrower
    /// than a word, or than a text that does not wrap.
    /// </summary>
    protected static IEnumerable<string> Clipped(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && t.TextLayout.TextLines.Any(l => l.Width > t.Bounds.Width + 0.5))
            .Select(t => $"\"{t.Text}\" in {t.Bounds.Width:0}");

    /// <summary>The texts of a change list's rows, without its caption.</summary>
    protected static List<string?> Rows(Visual root, string name) =>
        [.. RowBlocks(root, name).Where(t => t.IsEffectivelyVisible).Select(t => t.Text)];

    /// <summary>The text blocks of a change list's rows, shown or not.</summary>
    protected static List<TextBlock> RowBlocks(Visual root, string name) =>
        [.. Named<ItemsPresenter>(Named<ChangeList>(root, name), "PART_ItemsPresenter")
            .GetVisualDescendants().OfType<TextBlock>()];

    protected static List<string?> Texts(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();

    /// <summary>Runs the UI thread's loop, timers too, for up to <paramref name="span"/>, or until done.</summary>
    protected static void Pump(TimeSpan span, Func<bool>? done = null)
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

    /// <summary>
    /// Renders the window (or a popup's top level); saves the frame as a PNG when GATESMITH_SNAPSHOTS names a folder.
    /// </summary>
    protected static void Snapshot(TopLevel window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();

        frame.ShouldNotBeNull();
        if (Environment.GetEnvironmentVariable("GATESMITH_SNAPSHOTS") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            frame.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
        }
    }

    protected static T Provider<T>(Control control)
        where T : class =>
        ControlAutomationPeer.CreatePeerForElement(control).GetProvider<T>()
            ?? throw new InvalidOperationException($"{control} has no {typeof(T).Name}");

    /// <summary>
    /// The colour of a solid brush drawn at full opacity; fails the test on null, any other brush, or an Opacity
    /// other than 1 (Fluent tints with the accent's colour at part opacity, which the colour alone does not tell). The
    /// colour's own alpha is not checked: Transparent passes.
    /// </summary>
    protected static Color ColorOf(IBrush? brush)
    {
        var solid = brush.ShouldNotBeNull().ShouldBeAssignableTo<ISolidColorBrush>()!;
        solid.Opacity.ShouldBe(1.0);
        return solid.Color;
    }

    protected static Color Token(IResourceHost host, string key, ThemeVariant variant) =>
        host.TryFindResource(key, variant, out var value)
            ? ColorOf(value as IBrush ?? throw new InvalidOperationException($"{key} ({variant}) is not a brush"))
            : throw new InvalidOperationException($"{key} ({variant}) not found");

    /// <summary>
    /// A shown main window through the app's startup path, with its data in the temp folder. English and light are
    /// saved there first, unless <paramref name="keepSaved"/>.
    /// </summary>
    protected (Window Window, MainViewModel Vm) Open(
        TempFolder temp,
        bool keepSaved = false,
        IPlatform? platform = null,
        IReaderPorts? ports = null,
        IFlasher? flasher = null)
    {
        if (!keepSaved)
        {
            Store(temp).Save(new AppPreferences(LanguageChoice.English, ThemeChoice.Light, false));
        }

        var vm = GatesmithApp.CreateMain(
            temp.Path, platform ?? new FakePlatform(), ports ?? new NoReaderPorts(), flasher);
        return (Show(vm), vm);
    }

    /// <summary>The app with a simulated reader (a Matrix-II unless given) connected on a Z-397, on the reader page.
    /// </summary>
    protected (Window Window, MainViewModel Vm, FakeReaderPorts Ports) Connect(
        TempFolder temp, SimReader? reader = null, IPlatform? platform = null, IFlasher? flasher = null)
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397) { Reader = reader ?? new SimReader() };
        var (window, vm) = Open(temp, platform: platform, ports: ports, flasher: flasher);
        Click(window, Named<Button>(window, "Connect"));
        return (window, vm, ports);
    }

    protected Window Show(MainViewModel vm)
    {
        var window = new MainWindow { DataContext = vm, Width = 1180, Height = 780 };
        windows.Add(window);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    /// <summary>Runs on the UI thread in English and light, and leaves English behind for the next test.</summary>
    protected Task Run(Action<TempFolder> test) =>
        ui.Session.Dispatch(
            () =>
            {
                using var temp = new TempFolder();
                Appearance.Apply(new AppPreferences(LanguageChoice.English, ThemeChoice.Light, false));
                try
                {
                    test(temp);
                }
                finally
                {
                    foreach (var w in windows)
                    {
                        // An update a failed test left running does not keep its window open.
                        if (w is MainWindow main)
                        {
                            main.CloseWithoutAsking();
                        }
                        else
                        {
                            w.Close();
                        }
                    }

                    Localizer.Instance.Use(LanguageChoice.English);
                }
            },
            CancellationToken.None);
}
