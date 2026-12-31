namespace T3Widget.Tests;

public class LimitTests
{
    private static readonly DateTimeOffset Now = FakeHome.Now;
    private static ProviderUsage Provider(params Limit[] limits) => new("Test", Now, limits);

    [Fact]
    public void A_used_up_window_caps_every_gauge_until_it_resets()
    {
        var usage = Provider(new("Session", 30, Now.AddHours(-1)), new("Weekly", 100, Now.AddDays(2)));
        Assert.All(usage.ShownLimits(Now), l => Assert.Equal(100, l.UsedPercent));
        Assert.Equal(30, usage.ShownLimits(Now.AddDays(3))[0].UsedPercent);
    }

    [Fact]
    public void The_last_used_up_window_to_reset_is_the_one_that_holds() =>
        Assert.Equal("Weekly", Provider(new("Session", 100, Now.AddHours(1)), new("Weekly", 100, Now.AddDays(2))).SpentLimit(Now)!.Label);

    [Fact]
    public void Pace_only_warns_when_it_runs_out_before_the_reset()
    {
        // Half the window gone: 80% used runs out after another eighth of it, 40% lasts.
        Assert.Equal(Now.AddMinutes(12.5), new Limit("Session", 80, Now.AddMinutes(50), 100).RunsOut(Now)!.Value, TimeSpan.FromSeconds(1));
        Assert.Null(new Limit("Session", 40, Now.AddMinutes(50), 100).RunsOut(Now));
    }
}
