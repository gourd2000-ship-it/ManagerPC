using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using ManagerPC.Core;

namespace ManagerPC;

// One instance per polling loop. Only a diagnostic package carries the opt-in marker.
[SupportedOSPlatform("windows")]
internal sealed class TransitionTrace(int eventId)
{
    private readonly DateTime expires = Expiration();
    private string? lastState, lastError;
    private DateTime nextSample, nextError;

    private static DateTime Expiration()
    {
        try
        {
            var marker = Path.Combine(AppContext.BaseDirectory, "trace-24h.enabled");
            return File.Exists(marker) ? File.GetLastWriteTimeUtc(marker).AddHours(24) : DateTime.MinValue;
        }
        catch { return DateTime.MinValue; }
    }

    public bool Enabled => DateTime.UtcNow < expires;

    public void State(FamilyStatus s, string context, bool heartbeat = true)
    {
        if (!Enabled) return;
        try
        {
            var now = DateTime.UtcNow;
            var local = new DateTimeOffset(now).ToOffset(TimeSpan.FromHours(9));
            var plan = s.Week[(int)local.DayOfWeek];
            var inside = plan.Contains((int)local.TimeOfDay.TotalMinutes);
            var key = $"{context} mode={s.Mode} generalAvailable={s.Remaining > 0} insideSchedule={inside} " +
                $"windowMinutes={plan.Start}-{plan.End} homeworkEndUtc={s.Homework?.Deadline.UtcDateTime:O} " +
                $"paused={s.Homework?.PausedAt != null} enforcing={s.Enforcing} homeworkLimit={s.HomeworkLimit} " +
                $"configured={s.Configured} stopped={s.Stopped} clockHold={s.ClockHold} fault={s.Fault != null}";
            if (key == lastState && (!heartbeat || now < nextSample)) return;
            Write($"{key} generalSeconds={s.Remaining} modeSeconds={s.UntilEnd}");
            lastState = key;
            nextSample = now.AddSeconds(s.Mode == OperatingMode.Homework
                ? s.UntilEnd <= 10 ? 1 : Math.Min(30, s.UntilEnd - 10) : 30);
        }
        catch { /* Tracing must never change the lock decision. */ }
    }

    // Only include known metadata. Exception messages may contain paths, URLs or account names.
    internal static string ErrorDetails(string stage, Exception error)
    {
        var cause = error.GetBaseException();
        var native = (cause as Win32Exception)?.NativeErrorCode;
        var frames = new StackTrace(cause, false).GetFrames().Select(f => f.GetMethod())
            .Where(m => m?.DeclaringType?.Namespace?.StartsWith("ManagerPC", StringComparison.Ordinal) == true)
            .Take(5).Select(m => $"{m!.DeclaringType!.Name}.{m.Name}");
        var details = $"error stage={stage} type={error.GetType().Name} cause={cause.GetType().Name} " +
            $"hr={cause.HResult:X8} native={native?.ToString() ?? "-"} calls={string.Join(">", frames)}";
        if (cause.Data["app"] is string name)
            details += " app=" + new string(Path.GetFileName(name).Where(c => !char.IsControl(c) &&
                char.GetUnicodeCategory(c) is not (System.Globalization.UnicodeCategory.Format or
                    System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator))
                .Take(96).ToArray());
        if (cause.Data["operation"] is string operation && operation.Length <= 32 &&
            operation.All(c => char.IsAsciiLetter(c) || c == '-'))
            details += " operation=" + operation;
        return details;
    }

    public void Error(string stage, Exception error)
    {
        if (!Enabled) return;
        try
        {
            var key = ErrorDetails(stage, error);
            if (lastError == key && DateTime.UtcNow < nextError) return;
            Write(key);
            lastError = key;
            nextError = DateTime.UtcNow.AddSeconds(30);
        }
        catch { }
    }

    public void Recovered()
    {
        if (lastError == null) return;
        Write("recovered");
        lastError = null;
        lastState = null;
    }

    private void Write(string details)
    {
        if (!Enabled) return;
        try
        {
            EventLog.WriteEntry("ManagerPC", $"transition utc={DateTime.UtcNow:O} pid={Environment.ProcessId} {details}",
                EventLogEntryType.Information, eventId);
        }
        catch { /* The event log can be unavailable or full. */ }
    }
}
