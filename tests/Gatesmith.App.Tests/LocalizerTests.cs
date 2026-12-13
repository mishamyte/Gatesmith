namespace Gatesmith.App.Tests;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Threading;
using Gatesmith.App.Localization;
using Gatesmith.App.Preferences;
using Gatesmith.App.ViewModels;

/// <summary>The localizer is shared and bound to by views, so these run on the UI thread, with the UI tests.</summary>
[Collection(UiCollection.Name)]
public sealed class LocalizerTests(UiSession ui)
{
    [Fact]
    public Task A_missing_string_shows_its_key() => OnUiThread(() =>
        Localizer.Instance["Nope_Missing"].ShouldBe("Nope_Missing"));

    [Fact]
    public Task A_change_of_language_is_told_once_and_a_repeat_not_at_all() => OnUiThread(() =>
    {
        Localizer.Instance.Use(LanguageChoice.English);
        var changed = new List<string?>();
        void Note(object? s, PropertyChangedEventArgs e) => changed.Add(e.PropertyName);
        Localizer.Instance.PropertyChanged += Note;
        try
        {
            Localizer.Instance.Use(LanguageChoice.Russian);
            Localizer.Instance.Use(LanguageChoice.Russian);

            changed.ShouldBe(["Culture", "Item[]"]);
            Localizer.Instance["Nav_Reader"].ShouldBe("Считыватель");
        }
        finally
        {
            Localizer.Instance.PropertyChanged -= Note;
            Localizer.Instance.Use(LanguageChoice.English);
        }
    });

    [Fact]
    public Task A_change_of_language_off_the_UI_thread_is_refused_and_changes_nothing() => OnUiThread(() =>
    {
        var before = Localizer.Instance.Culture.Name;
        var told = 0;
        void Note(object? s, PropertyChangedEventArgs e) => told++;
        Localizer.Instance.PropertyChanged += Note;
        try
        {
            // A thread of its own: a task waited on can run inline on the waiting (UI) thread.
            Exception? refused = null;
            var other = new Thread(
                () => refused = Record.Exception(() => Localizer.Instance.Use(LanguageChoice.Russian)));
            other.Start();
            other.Join();

            refused.ShouldBeOfType<InvalidOperationException>();
            Localizer.Instance.Culture.Name.ShouldBe(before);
            told.ShouldBe(0);
        }
        finally
        {
            Localizer.Instance.PropertyChanged -= Note;
        }
    });

    [Fact]
    public Task A_page_and_a_choice_show_their_texts_in_the_new_language() => OnUiThread(() =>
    {
        Localizer.Instance.Use(LanguageChoice.English);
        var page = new TestPage();
        var choice = new Choice(() => Localizer.Instance["Prefs_ThemeDark"], () => false, () => { });
        var changed = new List<object?>();
        page.PropertyChanged += (s, _) => changed.Add(s);
        choice.PropertyChanged += (s, _) => changed.Add(s);
        try
        {
            Localizer.Instance.Use(LanguageChoice.Ukrainian);
            Dispatcher.UIThread.RunJobs();

            changed.ShouldContain(page);
            changed.ShouldContain(choice);
            page.Title.ShouldBe("Зчитувач");
            choice.Label.ShouldBe("Темна");
        }
        finally
        {
            Localizer.Instance.Use(LanguageChoice.English);
        }
    });

    [Fact]
    public Task Views_bound_with_Tr_follow_the_language_and_are_not_kept_alive() => OnUiThread(() =>
    {
        try
        {
            // They followed the language, so they listen; only the localizer and the shared binding outlive
            // FollowTheLanguage, and neither may keep them alive.
            var texts = FollowTheLanguage();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            texts.ShouldAllBe(t => !t.IsAlive);
        }
        finally
        {
            Localizer.Instance.Use(LanguageChoice.English);
        }
    });

    /// <summary>Two views bound to one key, so to one binding (<see cref="TrExtension"/> makes one per key).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] FollowTheLanguage()
    {
        Localizer.Instance.Use(LanguageChoice.English);
        TextBlock[] texts = [new(), new()];
        var bindings = texts.Select(_ => (BindingBase)new TrExtension("Nav_Reader").ProvideValue(null!)).ToArray();
        bindings[1].ShouldBeSameAs(bindings[0]);
        foreach (var (text, binding) in texts.Zip(bindings))
        {
            text.Bind(TextBlock.TextProperty, binding);
            text.Text.ShouldBe("Reader");
        }

        Localizer.Instance.Use(LanguageChoice.Ukrainian);

        texts.ShouldAllBe(t => t.Text == "Зчитувач");
        return [.. texts.Select(t => new WeakReference(t))];
    }

    private Task OnUiThread(Action test) => ui.Session.Dispatch(test, CancellationToken.None);

    /// <summary>A page with only a title.</summary>
    private sealed class TestPage() : PageViewModel("Nav_Reader");
}
