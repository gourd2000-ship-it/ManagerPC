namespace ManagerPC.Core;

// The caller supplies a monotonic clock and determines whether the session is active.
public sealed class ActiveTime
{
    private TimeSpan? last;
    private bool active;
    public TimeSpan Total { get; private set; }

    public void Update(TimeSpan monotonic, bool isActive)
    {
        if (monotonic < TimeSpan.Zero || (last is not null && monotonic < last))
            throw new ArgumentOutOfRangeException(nameof(monotonic));
        if (last is not null && active) Total += monotonic - last.Value;
        last = monotonic;
        active = isActive;
    }
}
