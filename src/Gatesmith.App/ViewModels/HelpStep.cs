namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;

/// <summary>One numbered step of instructions, in the language of the moment.</summary>
public sealed class HelpStep(int number, string key) : LocalizedObject
{
    public string Number => number.ToString(Localizer.Instance.Culture);

    public string Text => Localizer.Instance[key];
}
