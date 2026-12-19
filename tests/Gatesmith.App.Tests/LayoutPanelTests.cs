namespace Gatesmith.App.Tests;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Gatesmith.App.Controls;

/// <summary>
/// The shell's own panels on their own: where <see cref="PairPanel"/> puts cards, how <see cref="TabStrip"/> shares a
/// row and where <see cref="ActionRow"/> puts the buttons that end a step, read as the slot each child is given.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class LayoutPanelTests(UiSession ui) : UiTest(ui)
{
    [Fact]
    public Task Cards_stand_in_pairs_each_pair_as_tall_as_its_taller_card() => Run(_ =>
    {
        var panel = new PairPanel { Spacing = 20 };
        var cards = Cards(panel, 50, 80, 30, 40);

        Lay(panel, 500);

        Slot(cards[0]).ShouldBe(new Rect(0, 0, 240, 80));
        Slot(cards[1]).ShouldBe(new Rect(260, 0, 240, 80));
        Slot(cards[2]).ShouldBe(new Rect(0, 100, 240, 40));
        Slot(cards[3]).ShouldBe(new Rect(260, 100, 240, 40));
        panel.DesiredSize.Height.ShouldBe(140);
    });

    [Fact]
    public Task The_second_card_of_a_pair_is_side_width_wide() => Run(_ =>
    {
        var panel = new PairPanel { Spacing = 20, SideWidth = 100 };
        var cards = Cards(panel, 50, 50);

        Lay(panel, 500);

        Slot(cards[0]).ShouldBe(new Rect(0, 0, 380, 50));
        Slot(cards[1]).ShouldBe(new Rect(400, 0, 100, 50));
    });

    [Fact]
    public Task A_hidden_card_takes_no_place_and_a_card_left_alone_has_the_whole_row() => Run(_ =>
    {
        var panel = new PairPanel { Spacing = 20, SideWidth = 100 };
        var cards = Cards(panel, 50, 60, 70);
        cards[1].IsVisible = false;

        Lay(panel, 500);

        Slot(cards[0]).ShouldBe(new Rect(0, 0, 380, 70));
        Slot(cards[2]).ShouldBe(new Rect(400, 0, 100, 70));

        cards[2].IsVisible = false;
        Lay(panel, 500);

        Slot(cards[0]).ShouldBe(new Rect(0, 0, 500, 50));
    });

    [Fact]
    public Task Stacked_cards_take_the_whole_width_at_their_own_heights() => Run(_ =>
    {
        var panel = new PairPanel { Spacing = 20, SideWidth = 100, Stacked = true };
        var cards = Cards(panel, 50, 80);

        Lay(panel, 300);

        Slot(cards[0]).ShouldBe(new Rect(0, 0, 300, 50));
        Slot(cards[1]).ShouldBe(new Rect(0, 70, 300, 80));
        panel.DesiredSize.Height.ShouldBe(150);
    });

    [Fact]
    public Task Cards_stack_when_the_first_would_be_narrower_than_its_least_width() => Run(_ =>
    {
        var panel = new PairPanel { Spacing = 20, SideWidth = 100, MainMinWidth = 300 };
        var cards = Cards(panel, 50, 80);

        Lay(panel, 420);

        Slot(cards[0]).ShouldBe(new Rect(0, 0, 300, 80));
        Slot(cards[1]).ShouldBe(new Rect(320, 0, 100, 80));

        Lay(panel, 419);

        Slot(cards[0]).ShouldBe(new Rect(0, 0, 419, 50));
        Slot(cards[1]).ShouldBe(new Rect(0, 70, 419, 80));
    });

    [Fact]
    public Task A_negative_or_endless_spacing_or_side_width_is_refused() => Run(_ =>
    {
        var panel = new PairPanel();

        Should.Throw<ArgumentException>(() => panel.Spacing = -1);
        Should.Throw<ArgumentException>(() => panel.SideWidth = double.PositiveInfinity);
        Should.Throw<ArgumentException>(() => panel.SideWidth = -1);
        Should.Throw<ArgumentException>(() => panel.MainMinWidth = -1);
    });

    [Fact]
    public Task Tabs_share_a_row_equally_end_to_end() => Run(_ =>
    {
        var strip = new TabStrip();
        var tabs = Tabs(strip, 40, 40, 40);

        Lay(strip, 300);

        tabs.Select(t => Slot(t).X).ShouldBe([0, 100, 200]);
        tabs.ShouldAllBe(t => Slot(t).Width == 100);
    });

    [Fact]
    public Task A_tab_wider_than_a_share_keeps_its_width_and_the_others_share_the_rest() => Run(_ =>
    {
        var strip = new TabStrip();
        var tabs = Tabs(strip, 150, 40, 40);

        Lay(strip, 300);

        tabs.Select(t => Slot(t).Width).ShouldBe([150, 75, 75]);
        tabs.Select(t => Slot(t).X).ShouldBe([0, 150, 225]);
    });

    [Fact]
    public Task Tabs_too_wide_for_the_row_shrink_in_proportion() => Run(_ =>
    {
        var strip = new TabStrip();
        var tabs = Tabs(strip, 200, 100);

        Lay(strip, 150);

        tabs.Select(t => Slot(t).Width).ShouldBe([100, 50]);
    });

    [Fact]
    public Task A_hidden_tab_takes_no_place_and_an_empty_strip_none_at_all() => Run(_ =>
    {
        var strip = new TabStrip();
        var tabs = Tabs(strip, 40, 40, 40);
        tabs[1].IsVisible = false;

        Lay(strip, 300);

        new[] { tabs[0], tabs[2] }.Select(t => Slot(t).X).ShouldBe([0, 150]);
        Slot(tabs[2]).Width.ShouldBe(150);

        var empty = new TabStrip();
        empty.Measure(Size.Infinity);
        empty.DesiredSize.ShouldBe(default);
    });

    [Fact]
    public Task Actions_stand_at_their_own_widths_at_the_rows_end() => Run(_ =>
    {
        var row = new ActionRow();
        var buttons = Tabs(row, 60, 80);

        Lay(row, 300);

        Slot(buttons[0]).ShouldBe(new Rect(150, 0, 60, 30));
        Slot(buttons[1]).ShouldBe(new Rect(220, 0, 80, 30));
        row.DesiredSize.ShouldBe(new Size(150, 30));
    });

    [Fact]
    public Task Stacked_actions_share_the_row_in_equal_parts() => Run(_ =>
    {
        var row = new ActionRow { Stacked = true };
        var buttons = Tabs(row, 60, 80);

        Lay(row, 300);

        Slot(buttons[0]).ShouldBe(new Rect(0, 0, 145, 30));
        Slot(buttons[1]).ShouldBe(new Rect(155, 0, 145, 30));
    });

    [Theory]
    [InlineData(false, 200)]
    [InlineData(true, 160)]
    public Task Actions_too_wide_for_the_row_take_a_row_each_in_order(bool stacked, double first) => Run(_ =>
    {
        var row = new ActionRow { Stacked = stacked };
        var buttons = Tabs(row, first, 80);

        Lay(row, 270);

        Slot(buttons[0]).ShouldBe(new Rect(0, 0, 270, 30));
        Slot(buttons[1]).ShouldBe(new Rect(0, 40, 270, 30));
        row.DesiredSize.Height.ShouldBe(70);
    });

    [Fact]
    public Task A_hidden_action_takes_no_place_and_an_empty_row_none_at_all() => Run(_ =>
    {
        var row = new ActionRow();
        var buttons = Tabs(row, 60, 80);
        buttons[1].IsVisible = false;

        Lay(row, 300);

        Slot(buttons[0]).ShouldBe(new Rect(240, 0, 60, 30));

        buttons[0].IsVisible = false;
        row.Measure(new Size(300, double.PositiveInfinity));
        row.DesiredSize.ShouldBe(default);
    });

    private static Border[] Cards(Panel panel, params double[] heights)
    {
        Border[] cards = [.. heights.Select(h => new Border { Height = h })];
        panel.Children.AddRange(cards);
        return cards;
    }

    private static Border[] Tabs(Panel strip, params double[] widths)
    {
        Border[] tabs = [.. widths.Select(w => new Border { MinWidth = w, Height = 30 })];
        strip.Children.AddRange(tabs);
        return tabs;
    }

    private static void Lay(Layoutable panel, double width)
    {
        panel.Measure(new Size(width, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
    }

    private static Rect Slot(Layoutable child) => LayoutInformation.GetPreviousArrangeBounds(child)!.Value;
}
