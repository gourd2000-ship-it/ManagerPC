using Microsoft.Data.Sqlite;

namespace ManagerPC.Service.Storage;

public enum AuditKind
{
    ApprovalGranted, ApprovalCancelled, AuthenticationFailed, PolicyError,
    AuthenticationThrottled, ApprovalRejected, PasswordChanged, ManualStop, Resumed, ClockConfirmed,
    TimeLimitEnabled, TimeLimitDisabled, HomeworkLimitEnabled, HomeworkLimitDisabled,
    HomeworkStarted, AppCloseDenied
}

// The service owns the data directory. Callers never send a database path over IPC.
public sealed class Database(string filePath)
{
    private readonly string connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = filePath,
        Pooling = false
    }.ToString();

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys = ON; PRAGMA synchronous = NORMAL;";
        command.ExecuteNonQuery();
        return connection;
    }

    public void Initialize()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS daily_usage (date TEXT PRIMARY KEY, used_seconds INTEGER NOT NULL CHECK (used_seconds >= 0));
            CREATE TABLE IF NOT EXISTS activity (
                id INTEGER PRIMARY KEY, day TEXT NOT NULL, started TEXT NOT NULL, app TEXT NOT NULL,
                host TEXT, duration_ms INTEGER NOT NULL DEFAULT 0, reason TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS activity_day ON activity(day, id);
            CREATE TABLE IF NOT EXISTS approvals (request_id TEXT PRIMARY KEY, kind TEXT NOT NULL, expires_utc TEXT);
            CREATE TABLE IF NOT EXISTS audit (id INTEGER PRIMARY KEY, kind TEXT NOT NULL, occurred_utc TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS credentials (
                id INTEGER PRIMARY KEY CHECK(id=1), salt BLOB NOT NULL, digest BLOB NOT NULL,
                failures INTEGER NOT NULL DEFAULT 0, retry_ms INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS requests (
                request_id TEXT PRIMARY KEY, result TEXT NOT NULL, audit_id INTEGER NOT NULL REFERENCES audit(id),
                action TEXT NOT NULL, minutes INTEGER NOT NULL, sites TEXT NOT NULL, export INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS extra_time (
                day TEXT PRIMARY KEY, seconds INTEGER NOT NULL CHECK(seconds>=0));
            """;
        command.ExecuteNonQuery();
    }

    public void WriteAudit(AuditKind kind, DateTimeOffset at)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO audit(kind, occurred_utc) VALUES ($kind, $at)";
        command.Parameters.AddWithValue("$kind", kind.ToString());
        command.Parameters.AddWithValue("$at", at.ToUniversalTime().ToString("O"));
        command.ExecuteNonQuery();
    }

    public void AddUsage(DateOnly date, long seconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seconds);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO daily_usage(date, used_seconds) VALUES ($date, $seconds)
            ON CONFLICT(date) DO UPDATE SET used_seconds = daily_usage.used_seconds + excluded.used_seconds
            WHERE daily_usage.used_seconds <= 9223372036854775807 - excluded.used_seconds
            """;
        command.Parameters.AddWithValue("$date", date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$seconds", seconds);
        if (command.ExecuteNonQuery() != 1) throw new OverflowException("Usage exceeds maximum value.");
    }

    public long GetUsage(DateOnly date)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT used_seconds FROM daily_usage WHERE date = $date";
        command.Parameters.AddWithValue("$date", date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        return (long?)command.ExecuteScalar() ?? 0;
    }
}
