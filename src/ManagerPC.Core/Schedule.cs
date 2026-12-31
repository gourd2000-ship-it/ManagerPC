namespace ManagerPC.Core;

public sealed record DayPlan(int Minutes, int Start, int End)
{
    public bool Contains(int minute) => Start < End ? minute >= Start && minute < End : minute >= Start || minute < End;
    public int SecondsLeft(int second) => !Contains(second / 60) ? 0 :
        End * 60 > second ? End * 60 - second : 86400 - second;
}

public static class Week
{
    // DayOfWeek.Sunday is zero. End=1440 denotes midnight.
    public static DayPlan[] Uniform(int minutes, int start, int end) =>
        Enumerable.Repeat(new DayPlan(minutes, start, end), 7).ToArray();
    public static void Validate(DayPlan[] days)
    {
        if (days.Length != 7 || days.Any(d => d == null || d.Minutes is < 0 or > 1440 ||
            d.Start is < 0 or >= 1440 || d.End is < 0 or > 1440 || d.Start == d.End))
            throw new ArgumentException("Invalid weekly plan.");
    }
}
public sealed record SiteChoice(string Id, string Name, bool Enabled, bool AllowExport, string Microphone = "—");
public sealed record FamilyStatus(OperatingMode Mode, long Remaining, long UntilEnd, HomeworkGrant? Homework,
    bool Stopped, bool ClockHold, bool Configured, DateTimeOffset? RetryAt, SiteChoice[] Sites, DayPlan[] Week,
    string Child, bool Enforcing, string? Fault, long ExtraSeconds,
    bool TimeLimitOnly = false, bool CanChangeTimeLimit = false,
    bool HomeworkLimit = false, bool CanChangeHomeworkLimit = false)
{
    // The worker retries this policy while the UI remains locked during a fault.
    [System.Text.Json.Serialization.JsonIgnore]
    public OperatingMode TargetMode { get; init; }
    public bool ClockHoldRestored { get; init; }
    public bool Reporting { get; init; }
    public bool SampleFocus { get; init; }
    public bool ReportingError { get; init; }
    public bool TimerPaused { get; init; }
    public DateOnly BudgetDate { get; init; }
    public long UsedSeconds { get; init; }
    public long BaseUsedSeconds { get; init; }
    public long ExtraRemainingSeconds { get; init; }
}
