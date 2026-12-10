namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;

/// <summary>A card on the reader page that opens another page.</summary>
public sealed partial class TaskCard(string titleKey, string aboutKey, Action open) : LocalizedObject
{
    public string Title => Localizer.Instance[titleKey];

    public string About => Localizer.Instance[aboutKey];

    [RelayCommand]
    private Task OpenAsync()
    {
        open();
        return Task.CompletedTask;
    }
}
