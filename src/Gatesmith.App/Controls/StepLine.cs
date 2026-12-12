namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls.Primitives;
using Gatesmith.App.ViewModels;

/// <summary>
/// One step of a write or an update: a dot, its <see cref="Label"/>, and how it went (<see cref="Detail"/>) on the
/// right. Its <see cref="State"/> sets one class, which colours it: <c>done</c> green, <c>active</c> (the step runs
/// now) signal yellow, <c>failed</c> red, <c>unknown</c> (no answer) yellow, <c>waiting</c> (not reached) muted.
/// Themes/StepLine.axaml draws it.
/// </summary>
public sealed class StepLine : TemplatedControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<StepLine, string?>(nameof(Label));

    public static readonly StyledProperty<StepState> StateProperty =
        AvaloniaProperty.Register<StepLine, StepState>(nameof(State), StepState.NotReached);

    public static readonly StyledProperty<string?> DetailProperty =
        AvaloniaProperty.Register<StepLine, string?>(nameof(Detail));

    public StepLine()
    {
        ShowState();
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>Gets or sets how the step went; none when null.</summary>
    public string? Detail
    {
        get => GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    /// <summary>Gets or sets where the step is; not reached until set.</summary>
    public StepState State
    {
        get => GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == StateProperty)
        {
            ShowState();
        }
    }

    private void ShowState()
    {
        var state = State;
        Classes.Set("done", state == StepState.Done);
        Classes.Set("active", state == StepState.Active);
        Classes.Set("failed", state == StepState.Failed);
        Classes.Set("unknown", state == StepState.Unknown);
        Classes.Set("waiting", state == StepState.NotReached);
    }
}
