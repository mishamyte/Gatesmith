namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;

/// <summary>One item of the navigation; selecting it shows its page.</summary>
public sealed partial class NavItem(PageViewModel page, Action<NavItem> show) : ObservableObject
{
    public PageViewModel Page { get; } = page;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        if (value)
        {
            show(this);
        }
    }
}
