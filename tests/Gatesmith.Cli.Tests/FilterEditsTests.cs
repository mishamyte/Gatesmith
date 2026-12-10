namespace Gatesmith.Cli.Tests;

using Gatesmith.Protocol;

/// <summary>Filter switches: on/off values, --mode, and the interlock that refuses edits it would undo.</summary>
public class FilterEditsTests
{
    [Fact]
    public void Mode_2_turns_Filter_2_on_and_Filter_1_off()
    {
        var start = FilterSet.Default.With(FilterField.Filter1, true);
        var (set, asked) = FilterEdits.Apply(start, [new ParamEdit("--mode", "2")]);

        Assert.True(set.Filter2);
        Assert.False(set.Filter1);
        Assert.Contains(FilterPlan.Caption(FilterField.Filter2), asked);
    }

    [Fact]
    public void An_edit_the_interlock_would_undo_is_refused()
    {
        var start = FilterSet.Default.With(FilterField.Filter1, true).With(FilterField.Filter2, false);

        var e = Assert.Throws<ArgumentException>(
            () => FilterEdits.Apply(start, [new ParamEdit("--filter2-exc", "on")]));
        Assert.Contains("--mode 2", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--mode", "3")]
    [InlineData("--zero", "yes")]
    public void Bad_values_are_refused(string option, string value)
    {
        Assert.Throws<ArgumentException>(() => FilterEdits.Apply(FilterSet.Default, [new ParamEdit(option, value)]));
    }

    [Fact]
    public void Switches_are_set_and_reported_as_asked()
    {
        var (set, asked) = FilterEdits.Apply(FilterSet.Default, [new ParamEdit("--zero", "on")]);

        Assert.True(set.Zero);
        Assert.Equal([FilterPlan.Caption(FilterField.Zero)], asked);
    }
}
