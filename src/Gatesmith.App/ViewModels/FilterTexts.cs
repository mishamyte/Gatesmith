namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>Filter switches in the current language; card families (Zero, OTP, MF3, SMK) keep their names.</summary>
internal static class FilterTexts
{
    /// <summary>The switches, as the Filters page lists them: all but the filter mode.</summary>
    public static readonly FilterField[] Listed =
        [.. FilterFields.All.Where(f => f is not (FilterField.Filter1 or FilterField.Filter2))];

    private static Localizer L => Localizer.Instance;

    /// <summary>
    /// What <paramref name="s"/> holds in a few words, by the names of the Filters page's presets: the factory
    /// settings, all off, or how many switches are on.
    /// </summary>
    public static string Summary(FilterSet s) =>
        s.Equals(FilterSet.Default) ? L["Filters_PresetFactory"]
        : Listed.Count(s.Get) is var on && on == 0 ? L["Filters_PresetOff"]
        : L.Format("Reader_FiltersCustom", on, Listed.Length);

    /// <summary>The filters as <paramref name="read"/> holds them, when they read as switches.</summary>
    public static FilterSet? AsRead(ReadResult? read) => read is { Filters: { HasValidHeader: true } f } r
        ? f.Decode(r.Capabilities.FilterLayout)
        : null;

    public static string Caption(FilterField field) => field switch
    {
        FilterField.Filter1 => L["Filter_Filter1"],
        FilterField.Filter2 => L["Filter_Filter2"],
        FilterField.Filter2Exception => L["Filter_Filter2Exception"],
        FilterField.Counter => L["Filter_Counter"],
        FilterField.CounterMake => L["Filter_CounterMake"],
        FilterField.CounterDelete => L["Filter_CounterDelete"],
        FilterField.ILogic => L.Format("Filter_Only", "ILogic"),
        FilterField.MPlus => L.Format("Filter_Only", "MPlus"),
        FilterField.LocalFilterEn => L["Filter_Local"],
        FilterField.AllowAllLocalFilterWork => L["Filter_AllowAllLocal"],
        _ => FilterFields.Caption(field),
    };

    public static string Value(bool on) => L[on ? "Value_On" : "Value_Off"];

    /// <summary>
    /// What the factory settings preset sets: the switches on at the factory, by caption (the filter mode, Filter 1 at
    /// the factory, aside).
    /// </summary>
    public static string FactoryHelp() => L.Format(
        "Filters_PresetFactoryHelp",
        string.Join(
            ", ",
            FilterFields.All.Where(f => f is not FilterField.Filter1 && FilterSet.Default.Get(f)).Select(Caption)));

    /// <summary>
    /// <paramref name="from"/> with each of <paramref name="fields"/> off that <paramref name="allows"/> lets change,
    /// last first: <paramref name="fields"/> list a switch that locks others while off (OTP 2, Counter) before them,
    /// so they go off first and are not locked on.
    /// </summary>
    public static FilterSet AllOff(
        FilterSet from, IEnumerable<FilterField> fields, Func<FilterSet, FilterField, bool> allows) =>
        fields.Reverse().Aggregate(from, (s, f) => allows(s, f) ? s.With(f, false) : s);
}
