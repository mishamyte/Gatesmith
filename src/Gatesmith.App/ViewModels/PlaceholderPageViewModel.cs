namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;

/// <summary>A page that is not built yet: its title and what it will be for.</summary>
public sealed class PlaceholderPageViewModel(string titleKey, string aboutKey) : PageViewModel(titleKey)
{
    public string About => Localizer.Instance[aboutKey];
}
