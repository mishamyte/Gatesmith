namespace Gatesmith.Cli;

using Gatesmith.Protocol;

/// <summary>
/// Applies <c>filters</c> options to the switches read from the reader, then the interlock (Filter 2 clears
/// Filter 1, Filter 1 clears Filter 2 Exc), or, for a parameters card, to the factory settings. An option the
/// interlock or the card would undo is refused, not dropped.
/// </summary>
public static class FilterEdits
{
    public static readonly IReadOnlyDictionary<string, FilterField> Fields = new Dictionary<string, FilterField>
    {
        ["--zero"] = FilterField.Zero,
        ["--otp1"] = FilterField.Otp1,
        ["--otp2"] = FilterField.Otp2,
        ["--otp2-plus"] = FilterField.Otp2Plus,
        ["--mf3"] = FilterField.Mf3,
        ["--smk"] = FilterField.SmKey,
        ["--smk-plus"] = FilterField.SmKeyPlus,
        ["--filter2-exc"] = FilterField.Filter2Exception,
        ["--counter"] = FilterField.Counter,
        ["--counter-make"] = FilterField.CounterMake,
        ["--counter-delete"] = FilterField.CounterDelete,
        ["--ilogic"] = FilterField.ILogic,
        ["--mplus"] = FilterField.MPlus,
        ["--local-filter"] = FilterField.LocalFilterEn,
        ["--allow-all-local"] = FilterField.AllowAllLocalFilterWork,
    };

    public static bool IsOption(string option) => option == "--mode" || Fields.ContainsKey(option);

    /// <summary>The edited switches after the interlock, and the switches the user asked to change.</summary>
    public static (FilterSet Set, HashSet<FilterField> Asked) Apply(FilterSet set, IEnumerable<OptionEdit> edits)
    {
        var asked = new HashSet<FilterField>();
        foreach (var (option, value) in edits)
        {
            if (option == "--mode")
            {
                var (f1, f2) = value switch
                {
                    "1" => (true, false),
                    "2" => (false, true),
                    _ => throw new ArgumentException($"--mode takes 1 (Filter 1) or 2 (Filter 2), not '{value}'"),
                };
                set = set.With(FilterField.Filter1, f1).With(FilterField.Filter2, f2);
                asked.Add(FilterField.Filter1);
                asked.Add(FilterField.Filter2);
                continue;
            }

            var field = Fields[option];
            set = set.With(field, OnOff(option, value));
            asked.Add(field);
        }

        var locked = set.WithInterlocks();
        foreach (var f in FilterFields.All)
        {
            if (locked.Get(f) != set.Get(f) && asked.Contains(f))
            {
                throw new ArgumentException(
                    $"{FilterFields.Caption(f)} {(set.Get(f) ? "on" : "off")} is undone by the interlock "
                    + "(Filter 2 clears Filter 1; Filter 1 clears Filter 2 Exc): Filter 2 Exc needs --mode 2");
            }
        }

        return (locked, asked);
    }

    /// <summary>
    /// The switches of a Z-2 parameters card: the factory defaults with the options applied. Only the switches a card
    /// carries (<see cref="FilterFields.OnCard"/>) may be given, and OTP 2 Plus on needs OTP 2 on: a reader keeps it
    /// off without OTP 2.
    /// </summary>
    public static FilterSet Card(IEnumerable<OptionEdit> edits)
    {
        var card = FilterSet.Default;
        var asked = new HashSet<FilterField>();
        foreach (var (option, value) in edits)
        {
            if (!Fields.TryGetValue(option, out var field) || !FilterFields.OnCard.Contains(field))
            {
                var carried = Fields.Where(f => FilterFields.OnCard.Contains(f.Value)).Select(f => f.Key);
                throw new ArgumentException(
                    $"{option} is not on a parameters card; it carries {string.Join(", ", carried)}");
            }

            card = card.With(field, OnOff(option, value));
            asked.Add(field);
        }

        var plus = FilterField.Otp2Plus;
        if (asked.Contains(plus) && card.Otp2Plus && !FilterWrite.CardAllows(card, plus))
        {
            throw new ArgumentException("--otp2-plus on needs --otp2 on: a reader keeps OTP 2 Plus off without OTP 2");
        }

        return card;
    }

    private static bool OnOff(string option, string value) => value.ToLowerInvariant() switch
    {
        "on" or "1" or "true" => true,
        "off" or "0" or "false" => false,
        _ => throw new ArgumentException($"{option} takes on or off, not '{value}'"),
    };
}
