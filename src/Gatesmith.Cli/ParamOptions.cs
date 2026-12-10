namespace Gatesmith.Cli;

using System.Globalization;
using Gatesmith.Protocol;

/// <summary>
/// The <c>write</c> options: each names one setting and its value as typed. <see cref="ParamEdits"/> decides which
/// settings this model and firmware offer and which values each takes.
/// </summary>
public static class ParamOptions
{
    /// <summary>Option name → the setting it changes.</summary>
    public static readonly IReadOnlyDictionary<string, ParamField> Fields = new Dictionary<string, ParamField>
    {
        ["--protocol"] = ParamField.Protocol,
        ["--interface"] = ParamField.Interface,
        ["--code-type"] = ParamField.CodeType,
        ["--reverse-code"] = ParamField.ReverseCode,
        ["--restrict-tm"] = ParamField.RestrictTm,
        ["--wiegand-no-parity"] = ParamField.WiegandNoParity,
        ["--z5000"] = ParamField.Bcc7Uid,
        ["--hid-analysis"] = ParamField.HidAnalysis,
        ["--lock"] = ParamField.Lock,
        ["--lock-polarity"] = ParamField.LockPolarity,
        ["--open-time"] = ParamField.OpenTime,
    };

    /// <summary>The block with the options applied, in order.</summary>
    /// <exception cref="ArgumentException">
    /// A value is not one the option takes, or the reader does not offer the setting.
    /// </exception>
    public static ParamBlock Apply(ParamBlock block, DeviceInfo device, IEnumerable<OptionEdit> edits) =>
        ParamEdits.Apply(device, block, edits.Select(Parse));

    /// <summary>The option as an edit: on/off for a switch, a number or a name for a choice, milliseconds.</summary>
    internal static ParamEdit Parse(OptionEdit edit)
    {
        var (option, value) = edit;
        var field = Fields.TryGetValue(option, out var f)
            ? f
            : throw new ArgumentException($"'{option}' is not a parameter option");
        var n = field switch
        {
            ParamField.Interface => Interface(value),
            ParamField.Protocol or ParamField.CodeType or ParamField.OpenTime => Number(option, value),
            _ => OnOff(option, value) ? 1 : 0,
        };
        return new ParamEdit(field, n);
    }

    private static int Number(string option, string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n
            : throw new ArgumentException($"{option} takes a number, not '{value}'");

    private static bool OnOff(string option, string value) => value.ToLowerInvariant() switch
    {
        "on" or "1" or "true" => true,
        "off" or "0" or "false" => false,
        _ => throw new ArgumentException($"{option} takes on or off, not '{value}'"),
    };

    private static int Interface(string value) => value.ToLowerInvariant() switch
    {
        "auto" or "0" => 0,
        "tm" or "1" => 1,
        "uart" or "rs485" or "2" => 2,
        "wiegand" or "3" => 3,
        _ => throw new ArgumentException($"--interface takes auto, tm, wiegand (or 0, 1, 3), not '{value}'"),
    };
}
