namespace Gatesmith.App.Tests;

using System.ComponentModel;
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
        Assert.Equal("Nope_Missing", Localizer.Instance["Nope_Missing"]));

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

            Assert.Equal(["Culture", "Item[]"], changed);
            Assert.Equal("Считыватель", Localizer.Instance["Nav_Reader"]);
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

            Assert.IsType<InvalidOperationException>(refused);
            Assert.Equal(before, Localizer.Instance.Culture.Name);
            Assert.Equal(0, told);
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

            Assert.Contains(page, changed);
            Assert.Contains(choice, changed);
            Assert.Equal("Зчитувач", page.Title);
            Assert.Equal("Темна", choice.Label);
        }
        finally
        {
            Localizer.Instance.Use(LanguageChoice.English);
        }
    });

    private Task OnUiThread(Action test) => ui.Session.Dispatch(test, CancellationToken.None);

    /// <summary>A page with only a title.</summary>
    private sealed class TestPage() : PageViewModel("Nav_Reader");
}
