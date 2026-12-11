namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;

/// <summary>A page of the main view; its texts follow the language.</summary>
public abstract class PageViewModel(string titleKey) : LocalizedObject
{
    public string Title => Localizer.Instance[titleKey];

    /// <summary>
    /// Gets or sets a value indicating whether the shell shows the page now (<c>MainViewModel.Current</c>): a hidden
    /// page reads its data again when shown.
    /// </summary>
    internal bool IsShown { get; set; }

    /// <summary>
    /// The shell shows the page (<c>MainViewModel.Show</c>, also when another page leads here), though not the page the
    /// app opens on: a page that shows stored data reads it again.
    /// </summary>
    internal virtual void OnShown()
    {
    }

    /// <summary>
    /// The bar under a page's edits: what is not sent yet (<paramref name="changed"/>, by caption), or, with nothing
    /// changed, that nothing is sent until reviewed.
    /// </summary>
    protected static string NotSentText(IEnumerable<string> changed) => changed.ToList() is { Count: > 0 } list
        ? Localizer.Instance.Format("Settings_NotSent", string.Join(", ", list))
        : Localizer.Instance["Settings_Intro"];
}
