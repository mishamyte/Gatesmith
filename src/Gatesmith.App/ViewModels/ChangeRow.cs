namespace Gatesmith.App.ViewModels;

/// <summary>One field a change sets: its name, and its value before and after, in the language of the moment.</summary>
public sealed class ChangeRow(Func<string> caption, Func<string> before, Func<string> after) : LocalizedObject
{
    public string Caption => caption();

    public string Before => before();

    public string After => after();
}
