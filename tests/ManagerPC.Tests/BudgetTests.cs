using ManagerPC.Core;

namespace ManagerPC.Tests;

public class BudgetTests
{
    [Theory]
    [InlineData(3600, 0, 2700, 900)]
    [InlineData(3600, 600, 2700, 1500)]
    [InlineData(0, 0, 100, 0)]
    [InlineData(180, 120, 401, 120)]
    public void RemainingNeverGoesBelowZero(long daily, long extra, long used, long expected)
    {
        Assert.Equal(expected, DailyBudget.RemainingSeconds(daily, extra, used));
    }

    [Fact]
    public void NegativeInputsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DailyBudget.RemainingSeconds(1, -1, 0));
    }

    [Fact]
    public void KoreaDateChangesAtMidnight()
    {
        var instant = new DateTimeOffset(2026, 12, 20, 15, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateOnly(2026, 12, 21), DailyBudget.KoreaDate(instant));
    }

    [Fact]
    public void ScheduleIncludesStartButExcludesEnd()
    {
        var window = new DailyWindow(new TimeOnly(9, 0), new TimeOnly(18, 0));
        Assert.True(window.Contains(new TimeOnly(9, 0)));
        Assert.False(window.Contains(new TimeOnly(18, 0)));
    }

    [Fact]
    public void ScheduleSupportsOvernightWindow()
    {
        var window = new DailyWindow(new TimeOnly(22, 0), new TimeOnly(2, 0));
        Assert.True(window.Contains(new TimeOnly(23, 0)));
        Assert.True(window.Contains(new TimeOnly(1, 0)));
        Assert.False(window.Contains(new TimeOnly(12, 0)));
    }

    [Fact]
    public void UsageIsSplitAcrossKoreanMidnight()
    {
        var start = new DateTimeOffset(2026, 12, 20, 14, 59, 30, TimeSpan.Zero);
        var segments = DailyBudget.SplitAtKoreanMidnight(start, start.AddSeconds(60));
        Assert.Equal(2, segments.Count);
        Assert.Equal(new DateOnly(2026, 12, 20), segments[0].Date);
        Assert.Equal(TimeSpan.FromSeconds(30), segments[0].Duration);
        Assert.Equal(new DateOnly(2026, 12, 21), segments[1].Date);
        Assert.Equal(TimeSpan.FromSeconds(30), segments[1].Duration);
    }

    [Fact]
    public void BackwardsUsageIsRejected()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Throws<ArgumentException>(() => DailyBudget.SplitAtKoreanMidnight(now, now.AddSeconds(-1)));
    }
}
