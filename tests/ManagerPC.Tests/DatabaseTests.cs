using ManagerPC.Service.Storage;
using Microsoft.Data.Sqlite;

namespace ManagerPC.Tests;

public class DatabaseTests
{
    [Fact]
    public void InitializationIsRepeatableAndPreservesData()
    {
        var file = Path.Combine(Path.GetTempPath(), $"managerpc-{Guid.NewGuid():N}.db");
        try
        {
            var db = new Database(file);
            db.Initialize();
            using (var connection = db.Open())
            {
                using var command = connection.CreateCommand();
                command.CommandText = "INSERT INTO settings(key, value) VALUES ('example', 'saved')";
                command.ExecuteNonQuery();
            }
            db.Initialize();
            using var check = db.Open();
            using var read = check.CreateCommand();
            read.CommandText = "SELECT value FROM settings WHERE key = 'example'";
            Assert.Equal("saved", read.ExecuteScalar());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var path in new[] { file, file + "-wal", file + "-shm" })
                if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void AuditUsesKnownEventTypesAndStoresNoArbitraryText()
    {
        var file = Path.Combine(Path.GetTempPath(), $"managerpc-{Guid.NewGuid():N}.db");
        try
        {
            var db = new Database(file);
            db.Initialize();
            db.WriteAudit(AuditKind.AuthenticationFailed, DateTimeOffset.Parse("2026-12-21T00:00:00Z"));
            using var check = db.Open();
            using var command = check.CreateCommand();
            command.CommandText = "SELECT kind FROM audit";
            Assert.Equal("AuthenticationFailed", command.ExecuteScalar());
            Assert.Throws<ArgumentOutOfRangeException>(() => db.WriteAudit((AuditKind)999, DateTimeOffset.UtcNow));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var path in new[] { file, file + "-wal", file + "-shm" })
                if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void UsageIsAccumulatedByDateAcrossRestarts()
    {
        var file = Path.Combine(Path.GetTempPath(), $"managerpc-{Guid.NewGuid():N}.db");
        try
        {
            var db = new Database(file);
            db.Initialize();
            db.AddUsage(new DateOnly(2026, 12, 20), 10);
            db.AddUsage(new DateOnly(2026, 12, 21), 5);
            new Database(file).AddUsage(new DateOnly(2026, 12, 20), 20);
            Assert.Equal(30, db.GetUsage(new DateOnly(2026, 12, 20)));
            Assert.Equal(5, db.GetUsage(new DateOnly(2026, 12, 21)));
            Assert.Equal(0, db.GetUsage(new DateOnly(2026, 12, 22)));
            Assert.Throws<ArgumentOutOfRangeException>(() => db.AddUsage(new DateOnly(2026, 12, 20), -1));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var path in new[] { file, file + "-wal", file + "-shm" })
                if (File.Exists(path)) File.Delete(path);
        }
    }
}
