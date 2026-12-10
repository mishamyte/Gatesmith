namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;

/// <summary>A page of the main view; its texts follow the language.</summary>
public abstract class PageViewModel(string titleKey) : LocalizedObject
{
    public string Title => Localizer.Instance[titleKey];
}
