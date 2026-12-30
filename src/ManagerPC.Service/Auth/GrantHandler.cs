using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using ManagerPC.Core;
using ManagerPC.Service.Storage;

namespace ManagerPC.Service.Auth;

public sealed record AuditEntry(DateTimeOffset At, AuditKind Kind, string? Action, int Minutes,
    string[] SiteIds, bool Export, string? Result);

public sealed class GrantHandler(Database db, Func<IReadOnlyList<SiteRule>> loadSites, TimeProvider clock)
{
    private sealed record Credential(byte[] Salt, byte[] Digest, int Failures, long RetryMs);
    private sealed record ActiveGrant(DateTimeOffset Deadline, Dictionary<string, string> Rules, bool Export,
        DateTimeOffset? PausedAt = null);

    // Configuration checks must not expire an assignment before the session settles a sleep interval.
    public bool Configured => Ledger.Write(db, l => l.Scalar("SELECT 1 FROM credentials WHERE id=1") != null);

    private static Credential? ReadCredential(Ledger ledger)
    {
        using var command = ledger.Command("SELECT salt,digest,failures,retry_ms FROM credentials WHERE id=1");
        using var reader = command.ExecuteReader();
        return reader.Read() ? new((byte[])reader[0], (byte[])reader[1], reader.GetInt32(2), reader.GetInt64(3)) : null;
    }

    public void SetPassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length > 1024)
            throw new ArgumentException("Invalid password length.");
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        var digest = SecretStore.Derive(password, salt);
        Ledger.Write(db, ledger =>
        {
            ledger.Execute("INSERT OR REPLACE INTO credentials(id,salt,digest) VALUES (1,$p0,$p1)", salt, digest);
            ledger.Execute("DELETE FROM extra_time; DELETE FROM settings WHERE key='homework'");
            return ledger.Record(AuditKind.PasswordChanged, clock.GetUtcNow());
        });
    }

    public GrantResult Submit(GrantRequest request, string password) => Ledger.Write(db, ledger =>
    {
        if (request.Id == Guid.Empty) return GrantResult.Invalid;
        var id = request.Id.ToString("N");
        if (ledger.Scalar("SELECT 1 FROM requests WHERE request_id=$p0", id) != null)
            return GrantResult.Duplicate;

        var now = clock.GetUtcNow();
        var credential = ReadCredential(ledger);
        if (credential == null) return GrantResult.NotConfigured;

        GrantResult Finish(GrantResult result, AuditKind kind)
        {
            var success = result == GrantResult.Granted;
            var auditId = ledger.Record(kind, now);
            ledger.Execute("""
                INSERT INTO requests(request_id,result,audit_id,action,minutes,sites,export)
                VALUES ($p0,$p1,$p2,$p3,$p4,$p5,$p6)
                """, id, result.ToString(), auditId, request.Kind.ToString(), success ? request.Minutes : 0,
                success ? JsonSerializer.Serialize(request.SiteIds) : "[]", success && request.Export);
            return result;
        }

        // Child actions do not verify credentials or reset the parent's retry delay.
        bool childAction = request.AllowsNoPassword && string.IsNullOrEmpty(password);
        if (!childAction && now.ToUnixTimeMilliseconds() < credential.RetryMs)
            return Finish(GrantResult.Throttled, AuditKind.AuthenticationThrottled);
        if (!childAction && (string.IsNullOrEmpty(password) || password.Length > 1024 ||
            !SecretStore.Matches(password, credential.Salt, credential.Digest)))
        {
            var failures = Math.Min(credential.Failures + 1, 11);
            var retry = now.AddSeconds(SecretStore.BackoffSeconds(failures));
            ledger.Execute("UPDATE credentials SET failures=$p0,retry_ms=$p1 WHERE id=1",
                failures, retry.ToUnixTimeMilliseconds());
            return Finish(GrantResult.BadPassword, AuditKind.AuthenticationFailed);
        }
        if (!childAction) ledger.Execute("UPDATE credentials SET failures=0,retry_ms=0 WHERE id=1");
        if (!Apply(ledger, request, now, out var deadline))
            return Finish(GrantResult.Invalid, AuditKind.ApprovalRejected);

        ledger.Execute("INSERT INTO approvals(request_id,kind,expires_utc) VALUES ($p0,$p1,$p2)",
            id, request.Kind.ToString(), (object?)deadline?.ToString("O") ?? DBNull.Value);
        return Finish(GrantResult.Granted, request.Kind switch
        {
            GrantKind.Homework when childAction => AuditKind.HomeworkStarted,
            _ when childAction => AuditKind.HomeworkAdjusted,
            GrantKind.Cancel => AuditKind.ApprovalCancelled,
            _ => AuditKind.ApprovalGranted
        });
    });

    private static string Day(DateTimeOffset now) => DailyBudget.KoreaDate(now).ToString("O", CultureInfo.InvariantCulture);

    private bool Apply(Ledger ledger, GrantRequest request, DateTimeOffset now, out DateTimeOffset? deadline)
    {
        deadline = null;
        if (!Enum.IsDefined(request.Kind) || request.SiteIds == null) return false;
        bool selecting = request.Kind is GrantKind.Homework or GrantKind.ChangeSites;
        if (!selecting && (request.SiteIds.Length != 0 || request.Export)) return false;
        if (request.Kind is GrantKind.ChangeSites or GrantKind.Cancel ? request.Minutes != 0 : request.Minutes <= 0)
            return false;

        if (request.Kind == GrantKind.General)
        {
            ledger.Execute("""
                INSERT INTO extra_time(day,seconds) VALUES ($p0,$p1)
                ON CONFLICT(day) DO UPDATE SET seconds=seconds+excluded.seconds
                """, Day(now), request.Minutes * 60L);
            return true;
        }
        var sites = loadSites();
        // Only the session monitor can resume a paused assignment.
        var active = Current(ledger, now, sites, null);
        if (request.Kind == GrantKind.Homework ? active != null : active == null) return false;
        if (request.Kind == GrantKind.Cancel)
        {
            Save(ledger, null);
            return true;
        }

        if (selecting)
        {
            var chosen = sites.Where(s => s.Enabled && request.SiteIds.Contains(s.Id)).ToArray();
            if (chosen.Length == 0 || chosen.Length != request.SiteIds.Length ||
                (request.Export && !chosen.Any(s => s.AllowExport)) || SiteRules.Validate(chosen).Count != 0)
                return false;
            deadline = request.Kind == GrantKind.ChangeSites ? active!.Deadline : now.AddMinutes(request.Minutes);
            Save(ledger, new(deadline.Value, chosen.ToDictionary(s => s.Id, Fingerprint), request.Export, active?.PausedAt));
            return true;
        }

        var minutes = request.Kind == GrantKind.Extend ? request.Minutes : -request.Minutes;
        var reference = active!.PausedAt ?? now;
        if (minutes > (DateTimeOffset.MaxValue - active.Deadline).TotalMinutes) return false;
        deadline = minutes <= -(active.Deadline - reference).TotalMinutes
            ? reference : active.Deadline.AddMinutes(minutes);
        Save(ledger, deadline > reference ? active with { Deadline = deadline.Value } : null);
        return true;
    }

    private static string Fingerprint(SiteRule site) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(site)));

    private static void Save(Ledger ledger, ActiveGrant? active)
    {
        if (active == null) ledger.Execute("DELETE FROM settings WHERE key='homework'");
        else ledger.Execute("INSERT OR REPLACE INTO settings(key,value) VALUES ('homework',$p0)",
            JsonSerializer.Serialize(active));
    }

    private static ActiveGrant? Current(Ledger ledger, DateTimeOffset now, IReadOnlyList<SiteRule> sites,
        bool? pause, TimeSpan deadlineShift = default)
    {
        if (ledger.Scalar("SELECT value FROM settings WHERE key='homework'") is not string data) return null;
        var original = JsonSerializer.Deserialize<ActiveGrant>(data) ?? throw new InvalidDataException();
        // Apply sleep or clock corrections before testing the deadline for expiry.
        // A grant already frozen at PausedAt will account for the same time when it resumes.
        var saved = original.PausedAt == null && deadlineShift != TimeSpan.Zero
            ? original with { Deadline = original.Deadline + deadlineShift } : original;
        var retained = sites.Where(s => s.Enabled && saved.Rules.TryGetValue(s.Id, out var hash)
            && hash == Fingerprint(s)).ToArray();
        if (saved.Deadline <= (saved.PausedAt ?? now) || retained.Length == 0)
        {
            Save(ledger, null);
            return null;
        }
        // A status read or a transient console disconnect must not resume a paused grant.
        var next = saved;
        if (pause == true && saved.PausedAt == null)
            next = saved with { PausedAt = now };
        else if (pause == false && saved.PausedAt is { } paused)
            next = saved with { Deadline = now + (saved.Deadline - paused), PausedAt = null };
        if (retained.Length != saved.Rules.Count)
            next = next with { Rules = retained.ToDictionary(s => s.Id, Fingerprint),
                Export = saved.Export && retained.Any(s => s.AllowExport) };
        if (next != original) Save(ledger, next);
        return next;
    }

    public GrantStatus Status(bool? parentConsole = null, DateTimeOffset? at = null, TimeSpan deadlineShift = default) => Ledger.Write<GrantStatus>(db, ledger =>
    {
        var now = at ?? clock.GetUtcNow();
        var credential = ReadCredential(ledger);
        var extra = (long?)ledger.Scalar("SELECT seconds FROM extra_time WHERE day=$p0", Day(now)) ?? 0;
        var current = Current(ledger, now, loadSites(), parentConsole, deadlineShift);
        return new(credential != null, extra,
            current == null ? null : new(current.Deadline, current.Rules.Keys.ToArray(), current.Export, current.PausedAt),
            credential != null && credential.RetryMs > now.ToUnixTimeMilliseconds()
                ? DateTimeOffset.FromUnixTimeMilliseconds(credential.RetryMs) : null);
    });

    public List<AuditEntry> Audit()
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT a.occurred_utc,a.kind,r.action,coalesce(r.minutes,0),coalesce(r.sites,'[]'),coalesce(r.export,0),r.result
            FROM audit a LEFT JOIN requests r ON a.id=r.audit_id ORDER BY a.id DESC LIMIT 100
            """;
        using var reader = cmd.ExecuteReader();
        var entries = new List<AuditEntry>();
        while (reader.Read())
            entries.Add(new(DateTimeOffset.Parse(reader.GetString(0), CultureInfo.InvariantCulture),
                Enum.Parse<AuditKind>(reader.GetString(1)), reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetInt32(3), JsonSerializer.Deserialize<string[]>(reader.GetString(4))!, reader.GetBoolean(5),
                reader.IsDBNull(6) ? null : reader.GetString(6)));
        return entries;
    }
}
