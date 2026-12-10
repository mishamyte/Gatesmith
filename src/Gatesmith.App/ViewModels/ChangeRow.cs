namespace Gatesmith.App.ViewModels;

using Gatesmith.Protocol;

/// <summary>
/// One field a change sets: its name, and its value before and after, in the language of the moment.
/// </summary>
public sealed class ChangeRow : LocalizedObject
{
    private readonly Func<string> caption;
    private readonly Func<string> before;
    private readonly Func<string> after;

    private ChangeRow(Func<string> caption, Func<string> before, Func<string> after)
    {
        this.caption = caption;
        this.before = before;
        this.after = after;
    }

    public string Caption => caption();

    public string Before => before();

    public string After => after();

    /// <summary>A parameter field; the no-parity flags pick the Wiegand names each side calls for.</summary>
    internal static ChangeRow Of(ParamChange change, bool beforeNoParity, bool afterNoParity) => new(
        () => ParamTexts.Caption(change.Field),
        () => ParamTexts.Value(change.Field, change.Before, beforeNoParity),
        () => ParamTexts.Value(change.Field, change.After, afterNoParity));

    /// <summary>A field with its texts worked out each time they are shown, so they follow the language.</summary>
    internal static ChangeRow Of(Func<string> caption, Func<string> before, Func<string> after) =>
        new(caption, before, after);

    /// <summary>A filter switch.</summary>
    internal static ChangeRow Of(FilterChange change) => new(
        () => FilterTexts.Caption(change.Field),
        () => FilterTexts.Value(change.Before),
        () => FilterTexts.Value(change.After));
}
