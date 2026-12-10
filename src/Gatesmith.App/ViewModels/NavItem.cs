namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

/// <summary>
/// One item of the navigation. The shell holds which page is shown: <see cref="IsSelected"/> asks it, and
/// <see cref="ShowCommand"/> tells it; the shell then calls <see cref="Refresh"/> on every item. Bound like a
/// <see cref="Choice"/>, and for the same reason.
/// </summary>
public sealed partial class NavItem(PageViewModel page, Func<NavItem, bool> isShown, Action<NavItem> show)
    : ObservableObject
{
    public PageViewModel Page { get; } = page;

    public bool IsSelected => isShown(this);

    public void Refresh() => OnPropertyChanged(nameof(IsSelected));

    [RelayCommand]
    private void Show() => show(this);
}
