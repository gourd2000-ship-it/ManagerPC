using Microsoft.Data.Sqlite;

namespace ManagerPC.Service.Storage;

// BeginTransaction takes the SQLite write lock before checking a request ID.
internal sealed class Ledger(SqliteConnection connection, SqliteTransaction transaction)
{
    public static T Write<T>(Database db, Func<Ledger, T> change)
    {
        using var connection = db.Open();
        using var tx = connection.BeginTransaction(deferred: false);
        var result = change(new(connection, tx));
        tx.Commit();
        return result;
    }

    public SqliteCommand Command(string sql, params object[] args)
    {
        var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        for (int i = 0; i < args.Length; i++)
            cmd.Parameters.AddWithValue("$p" + i, args[i]);
        return cmd;
    }

    public object? Scalar(string sql, params object[] args)
    {
        using var cmd = Command(sql, args);
        return cmd.ExecuteScalar();
    }

    public void Execute(string sql, params object[] args)
    {
        using var cmd = Command(sql, args);
        cmd.ExecuteNonQuery();
    }

    public long Record(AuditKind kind, DateTimeOffset now) =>
        (long)Scalar("INSERT INTO audit(kind,occurred_utc) VALUES ($p0,$p1) RETURNING id",
            kind.ToString(), now.UtcDateTime.ToString("O"))!;
}
