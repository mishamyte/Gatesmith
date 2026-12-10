namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;
using Gatesmith.Protocol;

/// <summary>
/// One filter switch on the filters page. Its owner holds the switches; the row asks it and tells it what the user
/// set. A switch the others rule out is shown but cannot be changed, as the original configurator's interlocks have it
/// (B §5.3), except that Filter 2 also locks OTP 2 Plus.
/// </summary>
public sealed class FilterRow(FiltersPageViewModel owner, FilterField filter) : LocalizedObject
{
    public FilterField Field => filter;

    public string Caption => FilterTexts.Caption(filter);

    public bool IsOn
    {
        get => owner.Shown?.Get(filter) ?? false;
        set => FromView.Apply(() => owner.Set(filter, value));
    }

    /// <summary>The other switches allow changing this one.</summary>
    public bool IsEnabled => owner.Allows(filter);

    /// <summary>The switch differs from what the reader holds.</summary>
    public bool IsChanged => owner.IsChanged(filter);

    /// <summary>What the reader holds, while the switch differs from it.</summary>
    public string? Was => IsChanged && owner.Current is { } c
        ? Localizer.Instance.Format("Settings_Was", FilterTexts.Value(c.Get(filter)))
        : null;

    public void Refresh() => OnPropertyChanged(string.Empty);
}
