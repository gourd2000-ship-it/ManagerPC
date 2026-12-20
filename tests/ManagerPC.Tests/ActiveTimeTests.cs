using ManagerPC.Core;

namespace ManagerPC.Tests;

public class ActiveTimeTests
{
    [Fact]
    public void OnlyAccruesWhileChildSessionIsActiveUnlockedAndDisplayed()
    {
        var tracker = new ActiveTime();
        tracker.Update(TimeSpan.Zero, true);
        tracker.Update(TimeSpan.FromSeconds(12), false);
        tracker.Update(TimeSpan.FromSeconds(22), true);
        tracker.Update(TimeSpan.FromSeconds(30), false);
        Assert.Equal(TimeSpan.FromSeconds(20), tracker.Total);
    }

    [Fact]
    public void RejectsClockGoingBackwardsWithoutLosingPriorTotal()
    {
        var tracker = new ActiveTime();
        tracker.Update(TimeSpan.FromSeconds(10), true);
        Assert.Throws<ArgumentOutOfRangeException>(() => tracker.Update(TimeSpan.FromSeconds(9), false));
        tracker.Update(TimeSpan.FromSeconds(12), false);
        Assert.Equal(TimeSpan.FromSeconds(2), tracker.Total);
    }
}
