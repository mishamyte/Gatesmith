namespace Gatesmith.App.ViewModels;

using Gatesmith.Protocol;

/// <summary>
/// Who holds a list of filter switches that <see cref="FilterRow"/>s show: the reader's (the Filters page) or a
/// parameters card's.
/// </summary>
internal interface IFilterSwitches
{
    /// <summary>Gets the switches as shown, or null when there are none to show.</summary>
    FilterSet? Shown { get; }

    /// <summary>The other switches allow changing <paramref name="field"/>.</summary>
    bool Allows(FilterField field);

    /// <summary>
    /// The switch differs from what it is compared with: what the reader holds, or the factory setting.
    /// </summary>
    bool IsChanged(FilterField field);

    /// <summary>What the switch is compared with, while it differs; null otherwise.</summary>
    string? Was(FilterField field);

    /// <summary>The user set the switch; an owner that does not allow it shows its switches again.</summary>
    void Set(FilterField field, bool on);
}
