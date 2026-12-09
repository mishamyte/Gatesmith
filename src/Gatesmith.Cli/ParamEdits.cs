namespace Gatesmith.Cli;

using Gatesmith.Protocol;

/// <summary>
/// Applies <c>write</c> options to a parameter block. Only what V15 itself offers on this reader can be set:
/// a field V15 hides would be dropped from its write anyway.
/// </summary>
public static class ParamEdits
{
    /// <summary>Option name → the field name <see cref="ParamWrite"/> reports in a diff.</summary>
    public static readonly IReadOnlyDictionary<string, string> Fields = new Dictionary<string, string>
    {
        ["--protocol"] = "Protocol",
        ["--interface"] = "Interface",
        ["--code-type"] = "Code type",
        ["--reverse-code"] = "Reverse code",
        ["--restrict-tm"] = "Restrict TM",
        ["--wiegand-no-parity"] = "Wiegand no parity",
        ["--z5000"] = "Convert for Z5000",
        ["--hid-analysis"] = "HID analysis",
        ["--lock"] = "Lock",
        ["--lock-polarity"] = "Lock polarity",
        ["--open-time"] = "Open time",
    };

    public static ParamBlock Apply(ParamBlock block, Capabilities caps, DeviceInfo device, IEnumerable<ParamEdit> edits)
    {
        foreach (var (option, value) in edits)
        {
            block = option switch
            {
                "--protocol" => block.WithProtocol(Number(option, value, 0, caps.WiegandCount - 1)),
                "--interface" => block.WithInterface(Interface(value, device.Model)),
                "--code-type" => Need(caps.WritePath == WritePath.Full, option, device, block)
                    .WithCodeType(Number(option, value, 0, 3)),
                "--reverse-code" => Need(caps.WritePath == WritePath.Full, option, device, block)
                    .WithReverseCode(OnOff(option, value)),
                "--restrict-tm" => block.WithRestrictTm(OnOff(option, value)),
                "--wiegand-no-parity" => Need(caps.WiegandNoParityVisible, option, device, block)
                    .WithWiegandNoParity(OnOff(option, value)),
                "--z5000" => Need(caps.Bcc7UidVisible, option, device, block).WithBcc7Uid(OnOff(option, value)),
                "--hid-analysis" => Need(caps.HidAnalysisVisible, option, device, block)
                    .WithHidAnalysis(OnOff(option, value)),
                "--lock" => Need(caps.LockVisible, option, device, block).WithLock(OnOff(option, value)),
                "--lock-polarity" => Need(caps.LockVisible, option, device, block)
                    .WithLockPolarity(OnOff(option, value)),
                "--open-time" => Need(caps.OpenTimeVisible, option, device, block)
                    .WithOpenTime100ms(OpenTime(value)),
                _ => throw new ArgumentException($"'{option}' is not a parameter option"),
            };
        }

        return block;
    }

    private static ParamBlock Need(bool shown, string option, DeviceInfo device, ParamBlock block)
    {
        if (!shown)
        {
            throw new ArgumentException(
                $"{option}: V15 does not offer this on {ModelName.V15(device.Model)} firmware {device.Firmware}, "
                + "and its write would drop it");
        }

        return block;
    }

    private static int Number(string option, string value, int min, int max) =>
        int.TryParse(value, out var n) && n >= min && n <= max
            ? n
            : throw new ArgumentException($"{option} takes {min}..{max}, not '{value}'");

    private static bool OnOff(string option, string value) => value.ToLowerInvariant() switch
    {
        "on" or "1" or "true" => true,
        "off" or "0" or "false" => false,
        _ => throw new ArgumentException($"{option} takes on or off, not '{value}'"),
    };

    /// <summary>V15's interface combo: index 2 reads "------" except on CPZ2EH; Matrix6EH gets an empty combo.</summary>
    private static int Interface(string value, Model model)
    {
        if (model == Model.Matrix6Eh)
        {
            throw new ArgumentException("--interface: V15 shows no interface choices for Matrix6EH");
        }

        var n = value.ToLowerInvariant() switch
        {
            "avto" or "auto" or "0" => 0,
            "tm" or "1" => 1,
            "uart" or "rs485" or "2" => 2,
            "wiegand" or "3" => 3,
            _ => throw new ArgumentException($"--interface takes avto, tm, wiegand (or 0, 1, 3), not '{value}'"),
        };

        return n == 2 && model != Model.Cpz2Eh
            ? throw new ArgumentException("--interface: V15 offers UART / RS-485 only on CPZ2EH")
            : n;
    }

    /// <summary>V15 writes edTimeOpen div 100: whole tenths of a second only, so nothing is rounded silently.</summary>
    private static int OpenTime(string value) =>
        int.TryParse(value, out var ms) && ms >= 0 && ms <= 6553500 && ms % 100 == 0
            ? ms / 100
            : throw new ArgumentException($"--open-time takes 0..6553500 ms in steps of 100, not '{value}'");
}
