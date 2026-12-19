namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;

/// <summary>
/// One option whose state its owner holds: <see cref="IsSelected"/> asks the owner. A radio button selects it (false
/// is ignored), a preset card or a port menu item clicks <see cref="PickCommand"/>; either way the pick goes through
/// <see cref="FromView"/>. After any change the owner calls <see cref="Refresh"/> on every option, so the views catch
/// up. Its label, and the line under it (<see cref="Detail"/>, where there is one), follow the language by themselves.
/// </summary>
public sealed partial class Choice(Func<string> label, Func<bool> isCurrent, Action pick, Func<string>? detail = null)
    : LocalizedObject
{
    public string Label => label();

    /// <summary>The line under the label, or null: what a preset sets, or the reader on a port.</summary>
    public string? Detail => detail?.Invoke();

    public bool IsSelected
    {
        get => isCurrent();
        set
        {
            if (value)
            {
                FromView.Apply(Pick);
            }
        }
    }

    /// <summary>Picks this option now, unless it is the current one.</summary>
    public void Pick()
    {
        if (!isCurrent())
        {
            pick();
        }
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(IsSelected));
    }

    /// <summary>Picks this option on a click (a preset card, a port menu item), as <see cref="Pick"/> does.</summary>
    [RelayCommand]
    private Task PickAsync()
    {
        FromView.Apply(Pick);
        return Task.CompletedTask;
    }
}
