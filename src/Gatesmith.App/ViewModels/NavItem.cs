namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;

/// <summary>
/// One item of the navigation. The shell holds which page is shown: <see cref="IsSelected"/> asks it, and selecting
/// the item tells it (false is ignored), through <see cref="FromBinding"/>; the shell then calls
/// <see cref="Refresh"/> on every item.
/// </summary>
public sealed class NavItem(PageViewModel page, Func<NavItem, bool> isShown, Action<NavItem> show) : ObservableObject
{
    public PageViewModel Page { get; } = page;

    public bool IsSelected
    {
        get => isShown(this);
        set
        {
            if (value)
            {
                FromBinding.Apply(() => show(this));
            }
        }
    }

    public void Refresh() => OnPropertyChanged(nameof(IsSelected));
}
