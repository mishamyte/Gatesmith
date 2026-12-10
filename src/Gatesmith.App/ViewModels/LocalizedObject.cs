namespace Gatesmith.App.ViewModels;

using System.ComponentModel;
using Avalonia.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using Gatesmith.App.Localization;

/// <summary>
/// A view model that shows text: when the language changes it raises a change of every property, so texts computed
/// in code show the new language. It listens to the localizer weakly, so it is not kept alive by it.
/// </summary>
public abstract class LocalizedObject : ObservableObject, IWeakEventSubscriber<PropertyChangedEventArgs>
{
    protected LocalizedObject() => WeakEvents.ThreadSafePropertyChanged.Subscribe(Localizer.Instance, this);

    void IWeakEventSubscriber<PropertyChangedEventArgs>.OnEvent(
        object? sender, WeakEvent ev, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Localizer.Culture))
        {
            OnPropertyChanged(string.Empty);
        }
    }
}
