using ManagerPC.Core;
using Microsoft.Data.Sqlite;

namespace ManagerPC.Service.Storage;

// Serialized by FamilySession. The service supplies both the clock and the executable name.
internal sealed class ActivityLog(Database db)
{
    private ActivityRow? current;
    private long ticks, saved, id;
    private DateTimeOffset lastSample;
    private DateOnly? cleaned;
    public bool Enabled { get; private set; } = Ledger.Write(db,
        l => l.Scalar("SELECT value FROM settings WHERE key='reporting'") as string == "1");

    public void Enable(bool enabled)
    {
        Finish();
        Ledger.Write(db, l =>
        {
            l.Execute("INSERT OR REPLACE INTO settings(key,value) VALUES('reporting',$p0)", enabled ? "1" : "0");
            return true;
        });
        Enabled = enabled;
    }

    public void Clear()
    {
        current = null;
        Ledger.Write(db, l => { l.Execute("DELETE FROM activity"); return true; });
    }

    public void Focus(DateTimeOffset now, string? app, string? host)
    {
        if (!Enabled) return;
        if (app == null) { Finish(); return; }
        app = app.ToLowerInvariant();
        host = SiteAddress.Browser(app) ? SiteAddress.Host(host) : null;
        if (current?.App != app || current.Host != host)
        {
            Finish();
            current = new(now, app, host, 0, "general");
            ticks = saved = id = 0;
        }
        lastSample = now;
    }

    public void Advance(DateTimeOffset now, DateOnly day, long chargedTicks, bool keep)
    {
        if (cleaned != day)
        {
            if (current != null && DailyBudget.KoreaDate(current.At) < day.AddDays(-29)) current = null;
            Ledger.Write(db, l =>
            {
                l.Execute("DELETE FROM activity WHERE day < $p0", day.AddDays(-29).ToString("O"));
                return true;
            });
            cleaned = day;
        }
        if (current == null) return;
        if (now - lastSample > TimeSpan.FromSeconds(3)) { Finish(); return; }
        ticks += chargedTicks;
        if (!keep || DailyBudget.KoreaDate(current.At) != day) Finish();
        else if (ticks - saved >= TimeSpan.FromSeconds(15).Ticks) Flush();
    }

    private void Finish()
    {
        Flush();
        current = null;
    }

    private static long Insert(Ledger l, ActivityRow row) => (long)l.Scalar("""
        INSERT INTO activity(day,started,app,host,duration_ms,reason)
        VALUES ($p0,$p1,$p2,$p3,$p4,$p5) RETURNING id
        """, DailyBudget.KoreaDate(row.At).ToString("O"), row.At.ToString("O"), row.App,
        (object?)row.Host ?? DBNull.Value, row.Milliseconds, row.Reason)!;

    private void Flush()
    {
        if (current == null || saved == ticks && id != 0) return;
        var ms = ticks / TimeSpan.TicksPerMillisecond;
        id = Ledger.Write(db, l =>
        {
            if (id == 0) return Insert(l, current with { Milliseconds = ms });
            l.Execute("UPDATE activity SET duration_ms=$p0 WHERE id=$p1", ms, id);
            return id;
        });
        saved = ticks;
    }

    public void Block(DateTimeOffset now, string app, string reason)
    {
        if (Enabled) Ledger.Write(db, l => Insert(l, new(now, app.ToLowerInvariant(), null, 0, reason)));
    }

    public ActivityReport Read(DateOnly today, int period)
    {
        if (period is not (1 or 7 or 30)) throw new ArgumentException();
        Flush();
        var from = today.AddDays(1 - period);
        using var connection = db.Open();
        SqliteCommand Query(string sql)
        {
            var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$start", from.ToString("O"));
            cmd.Parameters.AddWithValue("$end", today.ToString("O"));
            return cmd;
        }
        const string range = " FROM activity WHERE day BETWEEN $start AND $end ";
        ActivityTotal[] Totals(string column, string order)
        {
            using var cmd = Query($"SELECT {column}, SUM(duration_ms), COUNT(*)" + range +
                $"AND reason='general' AND {column} IS NOT NULL GROUP BY {column} ORDER BY {order} LIMIT 200");
            using var rows = cmd.ExecuteReader();
            var totals = new List<ActivityTotal>();
            while (rows.Read()) totals.Add(new(rows.GetString(0), rows.GetInt64(1), rows.GetInt64(2)));
            return totals.ToArray();
        }
        ActivityRow[] Events(bool blocked)
        {
            using var cmd = Query("SELECT started,app,host,duration_ms,reason" + range +
                (blocked ? "AND reason<>'general' " : "") + "ORDER BY id DESC LIMIT 300");
            using var rows = cmd.ExecuteReader();
            var events = new List<ActivityRow>();
            while (rows.Read()) events.Add(new(rows.GetDateTimeOffset(0), rows.GetString(1),
                rows.IsDBNull(2) ? null : rows.GetString(2), rows.GetInt64(3), rows.GetString(4)));
            return events.ToArray();
        }
        var days = Totals("day", "day DESC");
        using var count = Query("SELECT COUNT(*)" + range + "AND reason<>'general'");
        return new(from, today, days.Sum(d => d.Count), (long)count.ExecuteScalar()!,
            days, Totals("app", "2 DESC, 1"), Totals("host", "2 DESC, 1"), Events(false), Events(true));
    }
}
