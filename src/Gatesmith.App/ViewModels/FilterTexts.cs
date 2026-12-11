namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>Filter switches in the current language; card families (Zero, OTP, MF3, SMK) keep their names.</summary>
internal static class FilterTexts
{
    private static Localizer L => Localizer.Instance;

    /// <summary>The filters as <paramref name="read"/> holds them, when they read as switches.</summary>
    public static FilterSet? AsRead(ReadResult? read) => read is { Filters: { HasValidHeader: true } f } r
        ? f.Decode(r.Capabilities.ZeroInverted)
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
}
