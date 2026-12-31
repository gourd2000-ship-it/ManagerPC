using System.Globalization;
using System.Runtime.Versioning;
using ManagerPC.Core;

namespace ManagerPC.Service.Storage;

// Only the service worker writes events. The parent reads the most recent entries via IPC.
internal sealed class PolicyLog(Database db, TimeProvider clock)
{
    internal const int Capacity = 200;
    private readonly Dictionary<string, long> recorded = new();
    private string? incident;

    [SupportedOSPlatform("windows")]
    public void Error(string stage, Exception error, FamilyStatus state, int? session)
    {
        try
        {
            incident ??= Guid.NewGuid().ToString("N")[..12];
            var details = TransitionTrace.ErrorDetails(stage, error);
            var key = $"{state.TargetMode} {details}";
            var stamp = clock.GetTimestamp();
            if (recorded.TryGetValue(key, out var last) &&
                clock.GetElapsedTime(last, stamp) < TimeSpan.FromMinutes(30)) return;
            var pid = error.GetBaseException().Data["processId"] is int id ? $" appPid={id}" : "";
            Write($"{details}{pid}", state, session);
            if (recorded.Count >= Capacity) recorded.Clear();
            recorded[key] = stamp;
        }
        catch { /* Diagnostic failures must never change enforcement or prevent retries. */ }
    }

    public void Recovered(FamilyStatus beforeRetry, int? session)
    {
        if (incident == null) return;
        try { Write("recovered snapshot=beforeRetry", beforeRetry, session); }
        catch { /* The policy has already been applied. */ }
        finally { incident = null; recorded.Clear(); }
    }

    private void Write(string details, FamilyStatus state, int? session)
    {
        var now = clock.GetUtcNow();
        var homework = state.Homework;
        var seconds = homework == null ? 0 :
            Math.Max(0, (long)Math.Ceiling((homework.Deadline - (homework.PausedAt ?? now)).TotalSeconds));
        var text = $"{details}\nincident={incident} servicePid={Environment.ProcessId} session={session?.ToString() ?? "-"} " +
            $"target={state.TargetMode} mode={state.Mode} homeworkLimit={state.HomeworkLimit} enforcing={state.Enforcing} " +
            $"stopped={state.Stopped} clockHold={state.ClockHold} paused={state.TimerPaused} " +
            $"homeworkSeconds={seconds} generalSeconds={state.Remaining}";
        Ledger.Write(db, ledger => { Append(ledger, now, text); return true; });
    }

    internal static void RecordClock(Ledger ledger, DateTimeOffset now, string details)
    {
        try
        {
            // Older versions stored only the hold flag. Log its discovery once,
            // without using the restart time as the original trigger time.
            if (details == "clock-restored" && ledger.Scalar("""
                SELECT details FROM policy_diagnostics WHERE details GLOB 'clock-*' ORDER BY id DESC LIMIT 1
                """) is "clock-restored") return;
            Append(ledger, now, details);
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // Failure of the optional diagnostic log must not block the hold or parent recovery.
        }
    }

    private static void Append(Ledger ledger, DateTimeOffset now, string details)
    {
        ledger.Execute("INSERT INTO policy_diagnostics(occurred_utc,details) VALUES($p0,$p1)",
            now.ToString("O", CultureInfo.InvariantCulture), details);
        ledger.Execute("DELETE FROM policy_diagnostics WHERE id <= (SELECT max(id) FROM policy_diagnostics) - $p0", Capacity);
    }

    internal static PolicyDiagnostic[] Read(Database db)
    {
        using var connection = db.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT occurred_utc, details FROM policy_diagnostics ORDER BY id DESC LIMIT $limit";
        cmd.Parameters.AddWithValue("$limit", Capacity);
        using var row = cmd.ExecuteReader();
        var result = new List<PolicyDiagnostic>();
        while (row.Read())
            result.Add(new(DateTimeOffset.Parse(row.GetString(0), CultureInfo.InvariantCulture), row.GetString(1)));
        return result.ToArray();
    }
}
