namespace Gatesmith.Cli;

using System.Globalization;
using Gatesmith.Protocol;

/// <summary>
/// Applies <c>write</c> options to a parameter block. Only the settings the original configurator offers for this
/// model and firmware can be edited (Capabilities.*Visible, A §3). The write keeps some hidden settings as read
/// (Lock and Lock polarity on models 0/1/2/4; Wiegand no parity on 0, 4, 13–16 and on 1/2 before build 10) and
/// drops others (Convert for Z5000, HID analysis on the full path).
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

    /// <summary>
    /// The options that turn one block into another, field by field, so a restore passes the same checks as
    /// <c>write</c>. Left out: fields no option sets (mode and master key, RS-485, unused bits, check and unknown
    /// bytes) and options this model and firmware do not offer. The caller lists what still differs.
    /// </summary>
    /// <param name="before">The block the reader holds.</param>
    /// <param name="target">The block to restore.</param>
    /// <param name="caps">The reader's capabilities.</param>
    /// <param name="device">The reader.</param>
    /// <returns>One edit per differing field that <see cref="Apply"/> accepts.</returns>
    public static IEnumerable<ParamEdit> Between(
        ParamBlock before, ParamBlock target, Capabilities caps, DeviceInfo device)
    {
        var c = CultureInfo.InvariantCulture;
        var edits = new List<ParamEdit>();
        void Add(bool differs, string option, string value)
        {
            if (differs)
            {
                edits.Add(new ParamEdit(option, value));
            }
        }

        Add(target.Protocol != before.Protocol, "--protocol", target.Protocol.ToString(c));
        Add(target.Interface != before.Interface, "--interface", target.Interface.ToString(c));
        Add(target.CodeType != before.CodeType, "--code-type", target.CodeType.ToString(c));
        Add(target.ReverseCode != before.ReverseCode, "--reverse-code", Commands.OnOff(target.ReverseCode));
        Add(target.RestrictTm != before.RestrictTm, "--restrict-tm", Commands.OnOff(target.RestrictTm));
        Add(target.WiegandNoParity != before.WiegandNoParity, "--wiegand-no-parity", Commands.OnOff(target.WiegandNoParity));
        Add(target.Bcc7Uid != before.Bcc7Uid, "--z5000", Commands.OnOff(target.Bcc7Uid));
        Add(target.HidAnalysis != before.HidAnalysis, "--hid-analysis", Commands.OnOff(target.HidAnalysis));
        Add(target.Lock != before.Lock, "--lock", Commands.OnOff(target.Lock));
        Add(target.LockPolarity != before.LockPolarity, "--lock-polarity", Commands.OnOff(target.LockPolarity));
        if (target.OpenTime100ms is { } t && t != before.OpenTime100ms)
        {
            edits.Add(new ParamEdit("--open-time", (t * 100).ToString(c)));
        }

        return edits.Where(Offered).ToList();

        bool Offered(ParamEdit edit)
        {
            try
            {
                Apply(before, caps, device, [edit]);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }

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
                $"{option}: {ModelName.Code(device.Model)} firmware {device.Firmware} does not offer this setting");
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

    /// <summary>
    /// Interface choices: UART / RS-485 (2) is offered only on CPZ2EH, the one model whose list labels it (A §3.1;
    /// open elsewhere, A §7). Matrix6EH has no choice.
    /// </summary>
    private static int Interface(string value, Model model)
    {
        if (model == Model.Matrix6Eh)
        {
            throw new ArgumentException("--interface: Matrix6EH has no interface choice");
        }

        var n = value.ToLowerInvariant() switch
        {
            "auto" or "0" => 0,
            "tm" or "1" => 1,
            "uart" or "rs485" or "2" => 2,
            "wiegand" or "3" => 3,
            _ => throw new ArgumentException($"--interface takes auto, tm, wiegand (or 0, 1, 3), not '{value}'"),
        };

        return n == 2 && model != Model.Cpz2Eh
            ? throw new ArgumentException("--interface: UART / RS-485 is offered only on CPZ2EH")
            : n;
    }

    /// <summary>The reader stores tenths of a second: other values are refused, not rounded silently.</summary>
    private static int OpenTime(string value) =>
        int.TryParse(value, out var ms) && ms >= 0 && ms <= 6553500 && ms % 100 == 0
            ? ms / 100
            : throw new ArgumentException($"--open-time takes 0..6553500 ms in steps of 100, not '{value}'");
}
