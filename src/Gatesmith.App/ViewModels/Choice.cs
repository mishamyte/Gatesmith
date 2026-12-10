namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;

/// <summary>
/// One option of a radio group whose state its owner holds: <see cref="IsSelected"/> asks the owner, and setting it
/// to true tells the owner to pick it (false is ignored). After any change the owner calls <see cref="Refresh"/> on
/// every option, so the radio buttons and labels catch up.
/// </summary>
public sealed class Choice(Func<string> label, Func<bool> isCurrent, Action pick) : ObservableObject
{
    public string Label => label();

    public bool IsSelected
    {
        get => isCurrent();
        set
        {
            if (value && !isCurrent())
            {
                pick();
            }
        }
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(IsSelected));
    }
}
