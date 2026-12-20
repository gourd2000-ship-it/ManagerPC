namespace ManagerPC.Core;

public enum OperatingMode { Waiting, General, Homework }

public static class SessionDecision
{
    public static OperatingMode Evaluate(
        bool manuallyStopped,
        bool hasFault,
        DateTimeOffset? homeworkDeadline,
        long remainingGeneralSeconds,
        bool insideSchedule,
        DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(remainingGeneralSeconds);
        if (manuallyStopped || hasFault) return OperatingMode.Waiting;
        if (homeworkDeadline is not null && homeworkDeadline > now) return OperatingMode.Homework;
        return remainingGeneralSeconds > 0 && insideSchedule ? OperatingMode.General : OperatingMode.Waiting;
    }
}
