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
}
