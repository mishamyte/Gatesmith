namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;

/// <summary>
/// One option of a radio group. The owner holds the state: <see cref="IsSelected"/> asks it, and selecting the option
/// tells it; the owner then calls <see cref="Refresh"/> on the group.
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
