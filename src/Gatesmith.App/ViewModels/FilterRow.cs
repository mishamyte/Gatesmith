namespace Gatesmith.App.ViewModels;

using Gatesmith.Protocol;

/// <summary>
/// One filter switch: on the Filters page, or on a parameters card. Its owner holds the switches; the row asks it and
/// tells it what the user set. A switch the owner rules out is shown but cannot be changed (see
/// <see cref="IFilterSwitches.Allows"/>).
/// </summary>
public sealed class FilterRow : LocalizedObject
{
    private readonly IFilterSwitches owner;
    private readonly FilterField filter;

    internal FilterRow(IFilterSwitches owner, FilterField filter)
    {
        this.owner = owner;
        this.filter = filter;
    }

    public string Caption => FilterTexts.Caption(filter);

    public bool IsOn
    {
        get => owner.Shown?.Get(filter) ?? false;
        set => FromView.Apply(() => owner.Set(filter, value));
    }

    /// <summary>The other switches allow changing this one.</summary>
    public bool IsEnabled => owner.Allows(filter);

    /// <summary>The switch differs from what it is compared with.</summary>
    public bool IsChanged => Was is not null;

    /// <summary>What the switch is compared with, while it differs from it.</summary>
    public string? Was => owner.Was(filter);

    public void Refresh() => OnPropertyChanged(string.Empty);
}
