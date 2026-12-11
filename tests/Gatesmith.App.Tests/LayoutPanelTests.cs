namespace Gatesmith.App.Tests;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Gatesmith.App.Controls;

/// <summary>
/// The shell's own panels on their own: where <see cref="PairPanel"/> puts cards and how <see cref="TabStrip"/>
/// shares a row, read as the slot each child is given.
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

        Assert.Equal(new Rect(0, 0, 240, 80), Slot(cards[0]));
        Assert.Equal(new Rect(260, 0, 240, 80), Slot(cards[1]));
        Assert.Equal(new Rect(0, 100, 240, 40), Slot(cards[2]));
        Assert.Equal(new Rect(260, 100, 240, 40), Slot(cards[3]));
        Assert.Equal(140, panel.DesiredSize.Height);
    });

    [Fact]
    public Task The_second_card_of_a_pair_is_side_width_wide() => Run(_ =>
    {
        var panel = new PairPanel { Spacing = 20, SideWidth = 100 };
        var cards = Cards(panel, 50, 50);

        Lay(panel, 500);

        Assert.Equal(new Rect(0, 0, 380, 50), Slot(cards[0]));
        Assert.Equal(new Rect(400, 0, 100, 50), Slot(cards[1]));
    });

    [Fact]
    public Task A_hidden_card_takes_no_place_and_a_card_left_alone_has_the_whole_row() => Run(_ =>
    {
        var panel = new PairPanel { Spacing = 20, SideWidth = 100 };
        var cards = Cards(panel, 50, 60, 70);
        cards[1].IsVisible = false;

        Lay(panel, 500);

        Assert.Equal(new Rect(0, 0, 380, 70), Slot(cards[0]));
        Assert.Equal(new Rect(400, 0, 100, 70), Slot(cards[2]));

        cards[2].IsVisible = false;
        Lay(panel, 500);

        Assert.Equal(new Rect(0, 0, 500, 50), Slot(cards[0]));
    });

    [Fact]
    public Task Stacked_cards_take_the_whole_width_at_their_own_heights() => Run(_ =>
    {
        var panel = new PairPanel { Spacing = 20, SideWidth = 100, Stacked = true };
        var cards = Cards(panel, 50, 80);

        Lay(panel, 300);

        Assert.Equal(new Rect(0, 0, 300, 50), Slot(cards[0]));
        Assert.Equal(new Rect(0, 70, 300, 80), Slot(cards[1]));
        Assert.Equal(150, panel.DesiredSize.Height);
    });

    [Fact]
    public Task Cards_stack_when_the_first_would_be_narrower_than_its_least_width() => Run(_ =>
    {
        var panel = new PairPanel { Spacing = 20, SideWidth = 100, MainMinWidth = 300 };
        var cards = Cards(panel, 50, 80);

        Lay(panel, 420);

        Assert.Equal(new Rect(0, 0, 300, 80), Slot(cards[0]));
        Assert.Equal(new Rect(320, 0, 100, 80), Slot(cards[1]));

        Lay(panel, 419);

        Assert.Equal(new Rect(0, 0, 419, 50), Slot(cards[0]));
        Assert.Equal(new Rect(0, 70, 419, 80), Slot(cards[1]));
    });

    [Fact]
    public Task A_negative_or_endless_spacing_or_side_width_is_refused() => Run(_ =>
    {
        var panel = new PairPanel();

        Assert.Throws<ArgumentException>(() => panel.Spacing = -1);
        Assert.Throws<ArgumentException>(() => panel.SideWidth = double.PositiveInfinity);
        Assert.Throws<ArgumentException>(() => panel.SideWidth = -1);
        Assert.Throws<ArgumentException>(() => panel.MainMinWidth = -1);
    });

    [Fact]
    public Task Tabs_share_a_row_equally_end_to_end() => Run(_ =>
    {
        var strip = new TabStrip();
        var tabs = Tabs(strip, 40, 40, 40);

        Lay(strip, 300);

        Assert.Equal([0, 100, 200], tabs.Select(t => Slot(t).X));
        Assert.All(tabs, t => Assert.Equal(100, Slot(t).Width));
    });

    [Fact]
    public Task A_tab_wider_than_a_share_keeps_its_width_and_the_others_share_the_rest() => Run(_ =>
    {
        var strip = new TabStrip();
        var tabs = Tabs(strip, 150, 40, 40);

        Lay(strip, 300);

        Assert.Equal([150, 75, 75], tabs.Select(t => Slot(t).Width));
        Assert.Equal([0, 150, 225], tabs.Select(t => Slot(t).X));
    });

    [Fact]
    public Task Tabs_too_wide_for_the_row_shrink_in_proportion() => Run(_ =>
    {
        var strip = new TabStrip();
        var tabs = Tabs(strip, 200, 100);

        Lay(strip, 150);

        Assert.Equal([100, 50], tabs.Select(t => Slot(t).Width));
    });

    [Fact]
    public Task A_hidden_tab_takes_no_place_and_an_empty_strip_none_at_all() => Run(_ =>
    {
        var strip = new TabStrip();
        var tabs = Tabs(strip, 40, 40, 40);
        tabs[1].IsVisible = false;

        Lay(strip, 300);

        Assert.Equal([0, 150], new[] { tabs[0], tabs[2] }.Select(t => Slot(t).X));
        Assert.Equal(150, Slot(tabs[2]).Width);

        var empty = new TabStrip();
        empty.Measure(Size.Infinity);
        Assert.Equal(default, empty.DesiredSize);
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
