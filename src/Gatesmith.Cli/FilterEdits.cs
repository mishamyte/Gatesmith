namespace Gatesmith.Cli;

using Gatesmith.Protocol;

/// <summary>
/// Applies <c>filters</c> options to the switches read from the reader, then V15's interlock (Filter 2 clears
/// Filter 1, Filter 1 clears Filter 2 Exc). An option the interlock would undo is refused, not dropped.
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

    /// <summary>The edited switches after V15's interlock, and the captions the user asked to change.</summary>
    public static (FilterSet Set, HashSet<string> Asked) Apply(FilterSet set, IEnumerable<ParamEdit> edits)
    {
        var asked = new HashSet<string>();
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
                asked.Add(FilterPlan.Caption(FilterField.Filter1));
                asked.Add(FilterPlan.Caption(FilterField.Filter2));
                continue;
            }

            var field = Fields[option];
            set = set.With(field, OnOff(option, value));
            asked.Add(FilterPlan.Caption(field));
        }

        var locked = set.WithV15Interlocks();
        foreach (var f in FilterPlan.Fields)
        {
            if (locked.Get(f) != set.Get(f) && asked.Contains(FilterPlan.Caption(f)))
            {
                throw new ArgumentException(
                    $"{FilterPlan.Caption(f)} {(set.Get(f) ? "on" : "off")} is undone by V15's interlock "
                    + "(Filter 2 clears Filter 1; Filter 1 clears Filter 2 Exc): Filter 2 Exc needs --mode 2");
            }
        }

        return (locked, asked);
    }

    private static bool OnOff(string option, string value) => value.ToLowerInvariant() switch
    {
        "on" or "1" or "true" => true,
        "off" or "0" or "false" => false,
        _ => throw new ArgumentException($"{option} takes on or off, not '{value}'"),
    };
}
