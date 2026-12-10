namespace Gatesmith.App.Tests;

using System.ComponentModel;
using Gatesmith.App.Localization;
using Gatesmith.App.Preferences;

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

    private Task OnUiThread(Action test) =>
        ui.Session.Dispatch(
            () =>
            {
                test();
                return true;
            },
            CancellationToken.None);
}
