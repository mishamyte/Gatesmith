namespace Gatesmith.App.Tests;

public class TopLevelPlatformTests
{
    private static readonly UpdateNotice Notice = new("Updates", "Updating", "Keep the reader connected", 40);

    [Fact]
    public void A_head_that_fails_to_show_a_running_update_leaves_it_running_and_says_to_stay_on_screen()
    {
        var platform = new TopLevelPlatform(() => null, (_, _) => throw new InvalidOperationException("no service"));
        var unguarded = 0;

        platform.ShowUpdate(Notice, () => unguarded++);

        unguarded.ShouldBe(1);
    }

    [Fact]
    public void A_head_that_fails_to_end_an_update_throws_nothing_into_its_end()
    {
        var platform = new TopLevelPlatform(() => null, (_, _) => throw new InvalidOperationException("no service"));
        var unguarded = 0;

        platform.ShowUpdate(null, () => unguarded++);

        unguarded.ShouldBe(0);
    }
}
