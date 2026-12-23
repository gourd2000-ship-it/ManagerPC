namespace ManagerPC.Core;

public static class DailyBudget
{
    public sealed record UsageSegment(DateOnly Date, TimeSpan Duration);

    public readonly record struct Usage(long Total, long BaseUsed, long ExtraUsed)
    {
        public Usage Charge(long daily, long seconds)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(seconds);
            var fromBase = Math.Min(seconds, Math.Max(0, daily - BaseUsed));
            return new(checked(Total + seconds), BaseUsed + fromBase, ExtraUsed + (seconds - fromBase));
        }
    }

    public static long RemainingSeconds(long daily, long extra, long used, long extraUsed = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(daily);
        ArgumentOutOfRangeException.ThrowIfNegative(extra);
        ArgumentOutOfRangeException.ThrowIfNegative(used);
        ArgumentOutOfRangeException.ThrowIfNegative(extraUsed);
        return checked(Math.Max(0, daily - used) + Math.Max(0, extra - extraUsed));
    }

    public static DateOnly KoreaDate(DateTimeOffset instant)
    {
        var local = TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.FindSystemTimeZoneById("Korea Standard Time"));
        return DateOnly.FromDateTime(local.DateTime);
    }

    public static IReadOnlyList<UsageSegment> SplitAtKoreanMidnight(DateTimeOffset start, DateTimeOffset end)
    {
        if (end < start) throw new ArgumentException("End precedes start.", nameof(end));
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Korea Standard Time");
        var segments = new List<UsageSegment>();
        var cursor = start;
        while (cursor < end)
        {
            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(cursor, zone).DateTime);
            var nextLocal = date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var nextUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(nextLocal, zone), TimeSpan.Zero);
            var stop = nextUtc < end ? nextUtc : end;
            segments.Add(new UsageSegment(date, stop - cursor));
            cursor = stop;
        }
        return segments;
    }
}

public readonly record struct DailyWindow(TimeOnly Start, TimeOnly End)
{
    public bool Contains(TimeOnly time)
    {
        if (Start == End) return false;
        return Start < End ? time >= Start && time < End : time >= Start || time < End;
    }
}
