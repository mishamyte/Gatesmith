namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;
using Gatesmith.Protocol;

/// <summary>
/// One setting on the settings page: a switch, a list to pick from, or the open time. Its owner holds the value; the
/// row asks it and tells it what the user set.
/// </summary>
public sealed class SettingRow : LocalizedObject
{
    private readonly SettingsPageViewModel owner;
    private string? timeProblem;

    /// <param name="owner">The page that holds the value.</param>
    /// <param name="field">The setting.</param>
    /// <param name="choices">The values it takes, for a list.</param>
    internal SettingRow(SettingsPageViewModel owner, ParamField field, int[] choices)
    {
        this.owner = owner;
        Field = field;
        Options =
        [
            .. choices.Select(v => new Choice(() => Text(v), () => owner.Value(field) == v, () => owner.Set(field, v))),
        ];
    }

    public ParamField Field { get; }

    public string Caption => ParamTexts.Caption(Field);

    /// <summary>What the setting does, where Gatesmith can say it.</summary>
    public string? Help => ParamTexts.Help(Field);

    public bool IsTime => Field == ParamField.OpenTime;

    public bool IsChoice => Field is ParamField.Protocol or ParamField.Interface or ParamField.CodeType;

    public bool IsSwitch => !IsTime && !IsChoice;

    public IReadOnlyList<Choice> Options { get; }

    public bool IsOn
    {
        get => owner.Value(Field) == 1;
        set => FromView.Apply(() => owner.Set(Field, value ? 1 : 0));
    }

    public Choice? Selected
    {
        get => Options.FirstOrDefault(o => o.IsSelected);
        set => FromView.Apply(() => value?.Pick());
    }

    /// <summary>The open time in milliseconds.</summary>
    public decimal? Milliseconds
    {
        get => owner.Value(Field);
        set => FromView.Apply(() => SetTime(value));
    }

    public decimal MaxMilliseconds => ParamEdits.MaxOpenTimeMs;

    /// <summary>The value differs from what the reader holds.</summary>
    public bool IsChanged => owner.IsChanged(Field);

    /// <summary>What the reader holds, while the value differs from it.</summary>
    public string? Was => IsChanged ? Localizer.Instance.Format("Settings_Was", owner.ReadText(Field)) : null;

    /// <summary>Why the time typed was not taken.</summary>
    public string? Problem => timeProblem is { } key ? Localizer.Instance[key] : null;

    public void Refresh()
    {
        OnPropertyChanged(string.Empty);
        foreach (var o in Options)
        {
            o.Refresh();
        }
    }

    private string Text(int value) => owner.ValueText(Field, value);

    private void SetTime(decimal? ms)
    {
        // 0 is not offered: the write sends it as 100 ms, as the original configurator does.
        if (ms is { } v && v >= 100 && v <= ParamEdits.MaxOpenTimeMs && v % 100 == 0)
        {
            timeProblem = null;
            owner.Set(Field, (int)v);
        }
        else
        {
            timeProblem = "Settings_TimeSteps";
            Refresh();
        }
    }
}
