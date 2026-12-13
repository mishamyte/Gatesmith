namespace Gatesmith.App.Tests;

using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Data;
using Gatesmith.App.Localization;
using Gatesmith.App.Preferences;

/// <summary>
/// <c>{l:Tr}</c> as a view uses it. The localizer is shared and bound to by views, so these run on the UI thread,
/// with the UI tests.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class TrExtensionTests(UiSession ui)
{
    [Fact]
    public Task A_text_bound_with_Tr_follows_the_language_and_is_not_kept_alive() => OnUiThread(() =>
    {
        try
        {
            // Followed the language, so it listens; then nothing but that listening could keep it.
            var text = FollowsTheLanguage();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            text.IsAlive.ShouldBeFalse();
        }
        finally
        {
            Localizer.Instance.Use(LanguageChoice.English);
        }
    });

    [Fact]
    public Task A_key_with_no_string_shows_the_key() => OnUiThread(() =>
        Bound("Nope_Missing").Text.ShouldBe("Nope_Missing"));

    private static TextBlock Bound(string key)
    {
        var text = new TextBlock();
        text.Bind(TextBlock.TextProperty, (BindingBase)new TrExtension(key).ProvideValue(null!));
        return text;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference FollowsTheLanguage()
    {
        Localizer.Instance.Use(LanguageChoice.English);
        var text = Bound("Nav_Reader");
        text.Text.ShouldBe("Reader");

        Localizer.Instance.Use(LanguageChoice.Ukrainian);

        text.Text.ShouldBe("Зчитувач");
        return new WeakReference(text);
    }

    private Task OnUiThread(Action test) => ui.Session.Dispatch(test, CancellationToken.None);
}
