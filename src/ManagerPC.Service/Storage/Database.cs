using Microsoft.Data.Sqlite;

namespace ManagerPC.Service.Storage;

public enum AuditKind { ApprovalGranted, ApprovalCancelled, AuthenticationFailed, PolicyError }

// This storage layer has no authorization boundary. Only the service should own the database.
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
            CREATE TABLE IF NOT EXISTS approvals (request_id TEXT PRIMARY KEY, kind TEXT NOT NULL, expires_utc TEXT);
            CREATE TABLE IF NOT EXISTS audit (id INTEGER PRIMARY KEY, kind TEXT NOT NULL, occurred_utc TEXT NOT NULL);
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
