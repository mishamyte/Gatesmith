namespace Gatesmith.App.ViewModels;

using System.Globalization;
using Gatesmith.App.Localization;
using Gatesmith.Protocol;

/// <summary>Parameter fields and their values in the current language; names (Wiegand, RS-485) stay as is.</summary>
internal static class ParamTexts
{
    private static Localizer L => Localizer.Instance;

    public static string Caption(ParamField field) => field == ParamField.Rs485 ? "RS-485" : L[field switch
    {
        ParamField.Mode => "Field_Mode",
        ParamField.MasterKey => "Field_MasterKey",
        ParamField.Protocol => "Field_Protocol",
        ParamField.Interface => "Field_Interface",
        ParamField.Lock => "Field_Lock",
        ParamField.LockPolarity => "Field_LockPolarity",
        ParamField.RestrictTm => "Field_RestrictTm",
        ParamField.HidAnalysis => "Field_HidAnalysis",
        ParamField.ReverseCode => "Field_ReverseCode",
        ParamField.WiegandNoParity => "Field_WiegandNoParity",
        ParamField.CodeType => "Field_CodeType",
        ParamField.Bcc7Uid => "Field_Bcc7Uid",
        ParamField.OpenTime => "Field_OpenTime",
        ParamField.D1Unused => "Field_D1Unused",
        ParamField.D2Unused => "Field_D2Unused",
        ParamField.D3Unused => "Field_D3Unused",
        ParamField.D4 => "Field_D4",
        ParamField.D7 => "Field_D7",
        ParamField.D8 => "Field_D8",
        _ => "Field_Length",
    }];

    /// <summary>A setting picked from a list (the others are switches, but the open time, a number).</summary>
    public static bool IsChoice(ParamField field) =>
        field is ParamField.Protocol or ParamField.Interface or ParamField.CodeType;

    /// <summary>A setting that is on or off: those <c>ParamEdits.choices</c> gives 0 and 1.</summary>
    public static bool IsSwitch(ParamField field) =>
        field is ParamField.ReverseCode or ParamField.RestrictTm or ParamField.WiegandNoParity or ParamField.Bcc7Uid
            or ParamField.HidAnalysis or ParamField.Lock or ParamField.LockPolarity;

    /// <summary>What <paramref name="p"/> holds for <paramref name="field"/>, as the user knows it.</summary>
    public static string Held(ParamBlock p, ParamField field) =>
        Value(field, ParamFields.Value(p, field), p.WiegandNoParity);

    /// <summary>
    /// What a setting does, in a line; null where no capture or document says it plainly. The lock, its polarity and
    /// open time, the reverse code and Convert for Z5000: Iron Logic's Matrix-III NFC manual and its instructions for
    /// configuring Mifare readers.
    /// </summary>
    public static string? Help(ParamField field) => field switch
    {
        ParamField.Protocol => L["Help_Protocol"],
        ParamField.Interface => L["Help_Interface"],
        ParamField.CodeType => L["Help_CodeType"],
        ParamField.WiegandNoParity => L["Help_WiegandNoParity"],
        ParamField.RestrictTm => L["Help_RestrictTm"],
        ParamField.ReverseCode => L["Help_ReverseCode"],
        ParamField.Lock => L["Help_Lock"],
        ParamField.LockPolarity => L["Help_LockPolarity"],
        ParamField.OpenTime => L["Help_OpenTime"],
        ParamField.Bcc7Uid => L["Help_Bcc7Uid"],
        _ => null,
    };

    /// <summary>
    /// A field's value as the user knows it. <paramref name="noParity"/> picks the Wiegand names without parity bits,
    /// as the reader's own Wiegand-without-parity switch does.
    /// </summary>
    public static string Value(ParamField field, int? value, bool noParity) => value switch
    {
        null => L["Value_Absent"],
        int v => field switch
        {
            ParamField.Mode => Mode(v),
            ParamField.Protocol => Protocol(v, noParity),
            ParamField.Interface => v switch
            {
                0 => L["Interface_Auto"],
                1 => "One TM",
                2 => "UART / RS-485",
                _ => "Wiegand",
            },
            ParamField.CodeType => v switch
            {
                0 => L["CodeType_Direct"],
                1 => "RdAll",
                2 => "7UID → 6UID",
                _ => L["CodeType_7Reverse"],
            },
            ParamField.OpenTime => L.Format("Value_Ms", v),
            ParamField.Length => v.ToString(L.Culture),
            _ when IsTechnical(field) => v.ToString("X2", CultureInfo.InvariantCulture),
            _ => L[v != 0 ? "Value_On" : "Value_Off"],
        },
    };

    /// <summary>The reader's mode: reader, protected, own key.</summary>
    public static string Mode(int mode) => mode switch
    {
        0 => L["Mode_Reader"],
        1 => L["Mode_Protected"],
        2 => L["Mode_OwnKey"],
        _ => L.Format("Mode_Other", mode),
    };

    /// <summary>
    /// What the reader's mode means for the cards it lets through, or null. From the reader's manual: the protocol
    /// spec leaves mode 2 open (SPEC §5).
    /// </summary>
    public static string? ModeHelp(int mode) => mode switch
    {
        0 => L["Mode_ReaderHelp"],
        1 => L["Mode_ProtectedHelp"],
        2 => L["Mode_OwnKeyHelp"],
        _ => null,
    };

    /// <summary>
    /// Fields no setting covers: unused bits and unknown bytes (shown in hex) and the data length. Listed only with
    /// technical details on.
    /// </summary>
    public static bool IsTechnical(ParamField field) =>
        field is ParamField.D1Unused or ParamField.D2Unused or ParamField.D3Unused or ParamField.D4 or ParamField.D7
            or ParamField.D8 or ParamField.Length;

    private static string Protocol(int v, bool noParity) => v switch
    {
        0 => L["Protocol_Factory"],
        _ when ParamFields.WiegandBits(v, noParity) is { } bits => "Wiegand " + bits,
        _ => L.Format("Protocol_Other", v),
    };
}
