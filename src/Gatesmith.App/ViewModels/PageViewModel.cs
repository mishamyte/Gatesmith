namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using Gatesmith.App.Localization;

/// <summary>A page of the main view. Its texts follow the language; pages live as long as the app.</summary>
public abstract class PageViewModel : ObservableObject
{
    private readonly string titleKey;

    protected PageViewModel(string titleKey)
    {
        this.titleKey = titleKey;
        Localizer.Instance.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Localizer.Culture))
            {
                OnLanguageChanged();
            }
        };
    }

    public string Title => Localizer.Instance[titleKey];

    /// <summary>Raises a change of every property, so texts computed in code show the new language.</summary>
    protected virtual void OnLanguageChanged() => OnPropertyChanged(string.Empty);
}
