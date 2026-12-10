namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

/// <summary>
/// One option of a radio group whose state its owner holds: <see cref="IsSelected"/> asks the owner, and
/// <see cref="PickCommand"/> tells it. After any change the owner calls <see cref="Refresh"/> on every option, so the
/// radio buttons and labels catch up. Bind <c>IsChecked</c> one way and <c>Command</c> to the command: Avalonia
/// swallows what a binding's setter throws, and an error here must reach the crash handler.
/// </summary>
public sealed partial class Choice(Func<string> label, Func<bool> isCurrent, Action pick) : ObservableObject
{
    public string Label => label();

    public bool IsSelected => isCurrent();

    public void Refresh()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(IsSelected));
    }

    [RelayCommand]
    private void Pick()
    {
        if (!isCurrent())
        {
            pick();
        }
    }
}
