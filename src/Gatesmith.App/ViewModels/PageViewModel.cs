namespace Gatesmith.App.ViewModels;

using System.ComponentModel;
using Avalonia.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using Gatesmith.App.Localization;

/// <summary>
/// A page of the main view. Its texts follow the language: it listens to the localizer weakly, so a page that is no
/// longer used is not kept alive by it.
/// </summary>
public abstract class PageViewModel : ObservableObject, IWeakEventSubscriber<PropertyChangedEventArgs>
{
    private readonly string titleKey;

    protected PageViewModel(string titleKey)
    {
        this.titleKey = titleKey;
        WeakEvents.ThreadSafePropertyChanged.Subscribe(Localizer.Instance, this);
    }

    public string Title => Localizer.Instance[titleKey];

    void IWeakEventSubscriber<PropertyChangedEventArgs>.OnEvent(
        object? sender, WeakEvent ev, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Localizer.Culture))
        {
            OnLanguageChanged();
        }
    }

    /// <summary>Raises a change of every property, so texts computed in code show the new language.</summary>
    protected virtual void OnLanguageChanged() => OnPropertyChanged(string.Empty);
}
