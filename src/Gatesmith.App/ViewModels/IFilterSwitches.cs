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

    /// <summary>
    /// <paramref name="field"/> can change now: the owner's rules allow it (the Filters page's interlocks, or what a
    /// parameters card carries, OTP 2 Plus only with OTP 2) and it is not showing a review or a result.
    /// </summary>
    bool Allows(FilterField field);

    /// <summary>
    /// What the switch is compared with (what the reader holds, or the factory setting) while it differs from it;
    /// null otherwise.
    /// </summary>
    string? Was(FilterField field);

    /// <summary>The user set the switch; an owner that does not allow it shows its switches again.</summary>
    void Set(FilterField field, bool on);
}
