namespace Gatesmith.Cli.Tests;

using Gatesmith.Protocol;

/// <summary>Filter switches: on/off values, --mode, and the interlock that refuses edits it would undo.</summary>
public class FilterEditsTests
{
    [Fact]
    public void Mode_2_turns_Filter_2_on_and_Filter_1_off()
    {
        var start = FilterSet.Default.With(FilterField.Filter1, true);
        var (set, asked) = FilterEdits.Apply(start, [new OptionEdit("--mode", "2")]);

        set.Filter2.ShouldBeTrue();
        set.Filter1.ShouldBeFalse();
        asked.ShouldContain(FilterField.Filter2);
    }

    [Fact]
    public void An_edit_the_interlock_would_undo_is_refused()
    {
        var start = FilterSet.Default.With(FilterField.Filter1, true).With(FilterField.Filter2, false);

        var e = Should.Throw<ArgumentException>(
            () => FilterEdits.Apply(start, [new OptionEdit("--filter2-exc", "on")]));
        e.Message.ShouldContain("--mode 2", Case.Sensitive);
    }

    [Theory]
    [InlineData("--mode", "3")]
    [InlineData("--zero", "yes")]
    public void Bad_values_are_refused(string option, string value)
    {
        Should.Throw<ArgumentException>(() => FilterEdits.Apply(FilterSet.Default, [new OptionEdit(option, value)]));
    }

    [Fact]
    public void A_parameters_card_starts_from_the_factory_defaults()
    {
        var card = FilterEdits.Card([new OptionEdit("--otp1", "off"), new OptionEdit("--mf3", "off")]);

        card.ShouldBe(FilterSet.Default.With(FilterField.Otp1, false).With(FilterField.Mf3, false));
    }

    [Theory]
    [InlineData("--counter")]
    [InlineData("--filter2-exc")]
    [InlineData("--mode")]
    public void A_parameters_card_refuses_switches_it_does_not_carry(string option)
    {
        var e = Should.Throw<ArgumentException>(() => FilterEdits.Card([new OptionEdit(option, "on")]));

        e.Message.ShouldContain("not on a parameters card", Case.Sensitive);
    }

    [Fact]
    public void A_parameters_card_refuses_OTP_2_Plus_on_without_OTP_2()
    {
        var e = Should.Throw<ArgumentException>(
            () => FilterEdits.Card([new OptionEdit("--otp2", "off"), new OptionEdit("--otp2-plus", "on")]));

        e.Message.ShouldContain("needs --otp2 on", Case.Sensitive);
    }

    [Fact]
    public void A_parameters_card_with_OTP_2_off_keeps_OTP_2_Plus_as_the_original_sends_it()
    {
        // OTP 2 Plus stays on in the card, so the codes are the original's; the reader that takes it holds it off.
        var card = FilterEdits.Card([new OptionEdit("--otp2", "off")]);

        card.Otp2Plus.ShouldBeTrue();
        Hex.Format(FilterWrite.CardCodes(card)).ShouldBe("01 05 08 0D 13 19 17");
        FilterWrite.CardResult(card).Otp2Plus.ShouldBeFalse();

        // Asking for OTP 2 Plus off too changes nothing the reader takes, so the codes stay the same.
        var both = FilterEdits.Card([new OptionEdit("--otp2", "off"), new OptionEdit("--otp2-plus", "off")]);
        FilterWrite.CardCodes(both).ShouldBe(FilterWrite.CardCodes(card));
    }

    [Fact]
    public void Switches_are_set_and_reported_as_asked()
    {
        var (set, asked) = FilterEdits.Apply(FilterSet.Default, [new OptionEdit("--zero", "on")]);

        set.Zero.ShouldBeTrue();
        asked.ShouldBe([FilterField.Zero]);
    }
}
