namespace Gatesmith.App.ViewModels;

using System.Globalization;
using Gatesmith.App.Localization;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// A session record in the language of the moment. The record keeps English text (field names, values, reader
/// names), but in the protocol's own words, which read back into the app's; anything else shows as recorded.
/// </summary>
internal static class RecordTexts
{
    private static readonly Dictionary<string, ParamField> ParamCaptions =
        Enum.GetValues<ParamField>().ToDictionary(f => ParamFields.Caption(f));

    private static readonly Dictionary<string, FilterField> FilterCaptions =
        FilterFields.All.ToDictionary(f => FilterFields.Caption(f));

    /// <summary>Models by the code names the record uses.</summary>
    private static readonly Dictionary<string, Model> ByCode = Enum.GetValues<Model>()
        .Where(m => ModelName.Code(m) != "unknown")
        .ToDictionary(m => ModelName.Code(m));

    private static Localizer L => Localizer.Instance;

    /// <summary>A field a write set, as recorded; the no-parity flags pick each side's Wiegand names.</summary>
    public static ChangeRow Change(StepChange change, bool beforeNoParity, bool afterNoParity) => ChangeRow.Of(
        () => Caption(change.Field),
        () => Value(change.Field, change.Before, beforeNoParity),
        () => Value(change.Field, change.After, afterNoParity));

    /// <summary>The reader a ReaderRead step names: its 28 data when recorded, else the name as recorded.</summary>
    public static string Reader(SessionStep read) =>
        Data("28", read.Technical) is { } raw && DeviceInfo.TryDecode(raw) is { } d
            ? ReaderPageViewModel.Identity(d)
            : read.Reader;

    /// <summary>The readers a session read, as summaries name them: their product names, each once.</summary>
    public static string Models(IEnumerable<string> recorded) => string.Join(", ", recorded.Select(Model).Distinct());

    /// <summary>
    /// What kept a session's record from being read, whole (<paramref name="key"/>) or in part; null when nothing did.
    /// </summary>
    public static Problem? Problem(SessionSummary summary, string key) => summary switch
    {
        { Problem.Length: > 0 } s => new Problem(key, s.Problem),
        { Unreadable: > 0 } => new Problem("History_StepsUnreadable", null),
        _ => null,
    };

    /// <summary>A reader as a session summary names it ("code name, firmware x"): its product name.</summary>
    public static string Model(string recorded)
    {
        var code = recorded.Split(", firmware ")[0];
        return ByCode.TryGetValue(code, out var m) ? ModelName.Display(m)
            : code.StartsWith("unknown model", StringComparison.Ordinal) ? L["Reader_Unknown"]
            : code;
    }

    /// <summary>Whether the reader in <paramref name="read"/> had Wiegand without parity on, as its 2A says.</summary>
    public static bool NoParity(SessionStep? read) =>
        read is not null && Data("2A", read.Technical) is { Length: >= 4 } raw
        && ParamFields.Value(new ParamBlock(raw), ParamField.WiegandNoParity) is not (null or 0);

    public static string Kind(WriteKind? kind) => L[kind switch
    {
        WriteKind.Params => "Write_Params",
        WriteKind.Restore => "Write_Restore",
        WriteKind.Filters => "Write_Filters",
        WriteKind.FiltersRestore => "Write_FiltersRestore",
        WriteKind.FilterAutoSet => "Write_FilterAutoSet",
        WriteKind.Firmware => "Write_Firmware",
        WriteKind.ParametersCard => "Write_ParametersCard",
        _ => "Write_Other",
    }];

    /// <summary>How a write ended, in a word or two; no outcome means no reply confirmed it.</summary>
    public static string Outcome(WriteOutcome? outcome) => L[outcome switch
    {
        WriteOutcome.Verified => "Outcome_Verified",
        WriteOutcome.Applied => "Outcome_Applied",
        WriteOutcome.NotVerified => "Outcome_NotVerified",
        WriteOutcome.Refused => "Outcome_Refused",
        WriteOutcome.RefusedButChanged => "Outcome_RefusedButChanged",
        WriteOutcome.RefusedUnchecked => "Outcome_RefusedUnchecked",
        _ => "Outcome_Unconfirmed",
    }];

    /// <summary>
    /// The write was accepted and read back: every field as sent (Verified), or automatic setup applied (Applied).
    /// </summary>
    public static bool IsOk(WriteOutcome? outcome) => outcome is WriteOutcome.Verified or WriteOutcome.Applied;

    /// <summary>
    /// The reader holds something other than what was asked: it refused yet changed, or the read-back differs. A write
    /// not read back is a warning instead: reading the reader again tells.
    /// </summary>
    public static bool IsBad(WriteOutcome? outcome, bool readBack) =>
        outcome is WriteOutcome.RefusedButChanged || (outcome is WriteOutcome.NotVerified && readBack);

    /// <summary>What the reader holds after the write is not known: neither as sent nor refused, and not bad.</summary>
    public static bool IsWarn(WriteOutcome? outcome, bool readBack) =>
        !IsOk(outcome) && !IsBad(outcome, readBack) && outcome is not WriteOutcome.Refused;

    /// <summary>How a write's mark looks, as <see cref="IsOk"/>, <see cref="IsBad"/> and <see cref="IsWarn"/> say.
    /// </summary>
    public static Tone ToneOf(WriteOutcome? outcome, bool readBack) =>
        IsOk(outcome) ? Tone.Ok
        : IsBad(outcome, readBack) ? Tone.Bad
        : IsWarn(outcome, readBack) ? Tone.Warn
        : Tone.None;

    /// <summary>
    /// The bytes after <paramref name="label"/> in a step's technical text: "28 …; 2A …" for a ReaderRead step, "reply
    /// 55; read back …" for a Result step. Null when there are none, or they do not parse.
    /// </summary>
    internal static byte[]? Data(string label, string technical)
    {
        foreach (var part in technical.Split("; "))
        {
            if (part.StartsWith(label + " ", StringComparison.Ordinal))
            {
                try
                {
                    return Hex.Parse(part[(label.Length + 1)..]);
                }
                catch (Exception e) when (e is FormatException or ArgumentException)
                {
                    return null;
                }
            }
        }

        return null;
    }

    private static string Caption(string field) =>
        ParamCaptions.TryGetValue(field, out var p) ? ParamTexts.Caption(p)
        : FilterCaptions.TryGetValue(field, out var f) ? FilterTexts.Caption(f)
        : field;

    /// <summary>A value as recorded (ParamFields.Text, or "on"/"off" for a filter) in the app's words.</summary>
    private static string Value(string field, string recorded, bool noParity)
    {
        if (FilterCaptions.ContainsKey(field))
        {
            return recorded switch
            {
                "on" => FilterTexts.Value(true),
                "off" => FilterTexts.Value(false),
                _ => recorded,
            };
        }

        if (!ParamCaptions.TryGetValue(field, out var p))
        {
            return recorded;
        }

        int? value = recorded switch
        {
            "absent" => null,
            "on" => 1,
            "off" => 0,
            _ when recorded.EndsWith(" ms", StringComparison.Ordinal)
                && int.TryParse(recorded[..^3], CultureInfo.InvariantCulture, out var ms) => ms,
            _ when p != ParamField.Length && ParamTexts.IsTechnical(p)
                && int.TryParse(recorded, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bits) => bits,
            _ when int.TryParse(recorded, CultureInfo.InvariantCulture, out var n) => n,
            _ => -1,
        };
        return value == -1 ? recorded : ParamTexts.Value(p, value, noParity);
    }
}
