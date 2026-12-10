namespace Gatesmith.App.ViewModels;

using Gatesmith.Protocol;

/// <summary>
/// One field a change sets: its name, and its value before and after, in the language of the moment. The no-parity
/// flags pick the Wiegand names each side calls for.
/// </summary>
public sealed class ChangeRow(ParamChange change, bool beforeNoParity, bool afterNoParity) : LocalizedObject
{
    public string Caption => ParamTexts.Caption(change.Field);

    public string Before => ParamTexts.Value(change.Field, change.Before, beforeNoParity);

    public string After => ParamTexts.Value(change.Field, change.After, afterNoParity);
}
