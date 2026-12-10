namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;

/// <summary>A page of the main view; its texts follow the language.</summary>
public abstract class PageViewModel(string titleKey) : LocalizedObject
{
    public string Title => Localizer.Instance[titleKey];

    /// <summary>The page is shown, as the user navigated to it: a page that shows stored data reads it again.</summary>
    internal virtual void OnShown()
    {
    }
}
