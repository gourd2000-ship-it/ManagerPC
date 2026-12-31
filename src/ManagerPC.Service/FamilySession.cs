using System.Text.Json;
using ManagerPC.Core;
using ManagerPC.Service.Auth;
using ManagerPC.Service.Sites;
using ManagerPC.Service.Storage;

namespace ManagerPC.Service;

// One serialized clock and approval owner per device. Signal transitions settle the old interval first.
public sealed class FamilySession
{
    private readonly object gate = new();
    private readonly Database db;
    private readonly TimeProvider clock;
    private readonly string child;
    private readonly SiteStore file;
    private readonly GrantHandler grants;
    private readonly ActivityLog activity;
    private bool reportingError;
    private IReadOnlyDictionary<int, string> processes = new Dictionary<int, string>();
    internal GrantHandler Handler => grants;
    private DayPlan[] week;
    private SiteConfiguration rules;
    private bool stopped, hold, restoredHold, active, initialized, timeLimit, homeworkLimit;
    private long lastStamp, pendingTicks, lastAwake;
    private long? lastStandbyStamp;
    public Func<long>? AwakeTicks { get; init; }
    internal Func<DateTimeOffset, TimeSpan, TimeSpan, bool>? ConfirmTimeSync { get; init; }
    private DateTimeOffset lastUtc, checkpoint;
    private FamilyStatus? previous;
    private static readonly JsonSerializerOptions Web = JsonSerializerOptions.Web;
    public bool Enforcing { get; init; }
    public bool AllowTimeLimit { get; init; }
    private bool CanChangeTimeLimit => AllowTimeLimit && !Enforcing && child.Length > 0;
    private bool CanChangeHomeworkLimit => (AllowTimeLimit || Enforcing) && child.Length > 0;
    public string? Fault { get; set; }
    public SiteRule[] Sites { get { lock (gate) return rules.Sites.ToArray(); } }
    public FamilySession(Database db, string folder, TimeProvider clock, string child = "시험 계정", bool defaultHomeworkLimit = false)
    {
        this.db = db; this.clock = clock; this.child = child;
        activity = new(db);
        file = new(Path.Combine(folder, "sites.json"));
        var saved = Ledger.Write(db, l =>
        {
            string? Read(string key) => (string?)l.Scalar("SELECT value FROM settings WHERE key=$p0", key);
            var savedHold = Read("hold") == "1";
            if (savedHold) PolicyLog.RecordClock(l, clock.GetUtcNow(), "clock-restored");
            return (Week: Read("week"), Stop: Read("stop"), Hold: savedHold, When: Read("clock"),
                Rules: Read("rules"), Fraction: Read("fraction"), TimeLimit: Read("timeLimit"),
                HomeworkLimit: Read("homeworkLimit"));
        });
        stopped = saved.Stop == "1"; hold = restoredHold = saved.Hold;
        timeLimit = saved.TimeLimit == "1";
        homeworkLimit = saved.HomeworkLimit == null ? defaultHomeworkLimit : saved.HomeworkLimit == "1";
        week = saved.Week == null ? Week.Uniform(0, 0, 1440) : JsonSerializer.Deserialize<DayPlan[]>(saved.Week)!;
        Week.Validate(week);
        lastUtc = saved.When == null ? clock.GetUtcNow() : DateTimeOffset.Parse(saved.When, System.Globalization.CultureInfo.InvariantCulture);
        checkpoint = lastUtc;
        if (saved.Fraction != null) pendingTicks = long.Parse(saved.Fraction);
        rules = saved.Rules != null ? SiteStore.Parse(saved.Rules) :
            File.Exists(Path.Combine(folder, "sites.json")) ? file.Read() : new(1, []);
        if (saved.Rules != JsonSerializer.Serialize(rules, Web)) SaveRules(rules);
        grants = new(db, () => rules.Sites, clock);
    }
    private static void Put(Ledger l, string key, string value) =>
        l.Execute("INSERT OR REPLACE INTO settings(key,value) VALUES($p0,$p1)", key, value);
    private void Set(string key, string value) => Ledger.Write(db, l => { Put(l, key, value); return true; });

    public void Password(string secret)
    {
        lock (gate) { Tick(active, true); grants.SetPassword(secret); Tick(active); }
    }
    public bool RegisterParent(string secret)
    {
        lock (gate)
        {
            if (child.Length != 0 || grants.Configured) return false;
            Password(secret);
            return true;
        }
    }
    public List<AuditEntry> Audit() => grants.Audit();
    internal PolicyDiagnostic[] Diagnostics() => PolicyLog.Read(db);
    public void SetReporting(bool enabled)
    {
        lock (gate)
        {
            if (child.Length == 0 || !grants.Configured) throw new UnauthorizedAccessException();
            activity.Enable(enabled);
            reportingError = false;
        }
    }
    public void ClearActivity() { lock (gate) activity.Clear(); }
    public ActivityReport Report(int period)
    {
        lock (gate) return activity.Read(DailyBudget.KoreaDate(clock.GetUtcNow()), period);
    }
    internal void ChildProcesses(IReadOnlyDictionary<int, string> apps) { lock (gate) processes = apps; }
    private void Record(Action write)
    {
        // Reporting failures must never interrupt the usage clock or close applications.
        try { write(); }
        catch (Microsoft.Data.Sqlite.SqliteException) { reportingError = true; }
    }
    public void Focus(FocusSample sample)
    {
        lock (gate)
        {
            if (!activity.Enabled || !active || previous?.SampleFocus != true || Fault != null) return;
            var app = processes.GetValueOrDefault(sample.Pid);
            Record(() => activity.Focus(clock.GetUtcNow(), app, sample.Host));
        }
    }
    internal void Blocked(string app, string reason)
    {
        lock (gate) Record(() => activity.Block(clock.GetUtcNow(), app, reason));
    }
    public GrantResult Grant(GrantRequest request, string password)
    {
        lock (gate)
        {
            var state = Tick(active, true);
            if (stopped || hold || (Fault != null && (request.Kind != GrantKind.Cancel || state.Homework == null)))
                return GrantResult.Invalid;
            if (request.AllowsNoPassword && string.IsNullOrEmpty(password) && !GrantRequest.CanChildManage(request.Kind, state))
                return GrantResult.Invalid;
            var result = grants.Submit(request, password);
            Tick(active);
            return result;
        }
    }
    public void Stop(bool value)
    {
        lock (gate)
        {
            Tick(active, true);
            Ledger.Write(db, l =>
            {
                Put(l, "stop", value ? "1" : "0");
                if (value) l.Execute("DELETE FROM extra_time; DELETE FROM settings WHERE key='homework'");
                return l.Record(value ? AuditKind.ManualStop : AuditKind.Resumed, clock.GetUtcNow());
            });
            stopped = value;
            Tick(active);
        }
    }
    public void SetTimeLimit(bool enabled)
        => SetLimit("timeLimit", enabled, CanChangeTimeLimit, ref timeLimit, AuditKind.TimeLimitEnabled, AuditKind.TimeLimitDisabled);
    public void SetHomeworkLimit(bool enabled)
        => SetLimit("homeworkLimit", enabled, CanChangeHomeworkLimit, ref homeworkLimit,
            AuditKind.HomeworkLimitEnabled, AuditKind.HomeworkLimitDisabled);
    private void SetLimit(string key, bool enabled, bool allowed, ref bool current, AuditKind on, AuditKind off)
    {
        lock (gate)
        {
            if (!allowed || !grants.Configured) throw new UnauthorizedAccessException();
            if (current == enabled) return;
            Ledger.Write(db, l =>
            {
                Put(l, key, enabled ? "1" : "0");
                return l.Record(enabled ? on : off, clock.GetUtcNow());
            });
            current = enabled;
        }
    }
    public void ConfirmClock()
    {
        lock (gate)
        {
            // A duplicate confirmation must not cancel homework started after recovery.
            if (!hold) return;
            var now = clock.GetUtcNow();
            var stamp = clock.GetTimestamp();
            Ledger.Write(db, l =>
            {
                Put(l, "hold", "0"); Put(l, "clock", now.ToString("O"));
                l.Execute("DELETE FROM settings WHERE key='homework'");
                PolicyLog.RecordClock(l, now, "clock-confirmed");
                return l.Record(AuditKind.ClockConfirmed, now);
            });
            lastUtc = now; lastStamp = stamp;
            hold = restoredHold = false; previous = null; Tick(active, true);
        }
    }
    public void Schedule(DayPlan[] days, DateOnly? restartBaseOn = null)
    {
        Week.Validate(days);
        lock (gate)
        {
            var state = Tick(active, true);
            if (restartBaseOn != null && (state.ClockHold || restartBaseOn != state.BudgetDate))
                throw new ArgumentException("Check the budget date.");
            Ledger.Write(db, l =>
            {
                Put(l, "week", JsonSerializer.Serialize(days));
                if (restartBaseOn is { } date)
                {
                    l.Execute("UPDATE budget_usage SET base_used=0 WHERE date=$p0", date.ToString("O"));
                    l.Record(AuditKind.BaseTimeRestarted, lastUtc);
                }
                return true;
            });
            week = days.ToArray();
            Tick(active);
        }
    }

    private void SaveRules(SiteConfiguration proposed)
    {
        var json = JsonSerializer.Serialize(proposed, Web);
        file.Replace(json);
        Set("rules", json);
        rules = proposed;
    }
    public string SiteJson() { lock (gate) return JsonSerializer.Serialize(rules, new JsonSerializerOptions(Web) { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All) }); }
    public void Import(string json)
    {
        var next = SiteStore.Parse(json);
        lock (gate) { Tick(active, true); SaveRules(next); Tick(active); }
    }
    public void Toggle(string id, bool enabled)
    {
        lock (gate)
        {
            if (!rules.Sites.Any(s => s.Id == id)) throw new ArgumentException();
            var updated = rules with { Sites = rules.Sites.Select(s => s.Id == id ? s with { Enabled = enabled } : s).ToList() };
            Import(JsonSerializer.Serialize(updated, Web));
        }
    }
    public void SetExportCapability(string id, bool enabled)
    {
        lock (gate)
        {
            if (!rules.Sites.Any(s => s.Id == id)) throw new ArgumentException();
            var updated = rules with { Sites = rules.Sites.Select(s => s.Id == id ? s with { AllowExport = enabled } : s).ToList() };
            Import(JsonSerializer.Serialize(updated, Web));
        }
    }
    public FamilyStatus Snapshot() { lock (gate) return Tick(active); }
    private const double MaxStartupForwardDays = 90;
    private bool ClockChanged(DateTimeOffset now, long stamp, TimeSpan delta, TimeSpan elapsed, bool dateReversed)
    {
        if (dateReversed) return true;
        if (!initialized) return delta < TimeSpan.Zero || delta.TotalDays > MaxStartupForwardDays;
        var skew = elapsed - delta;
        if (Math.Abs(skew.TotalSeconds) > 120) return true;
        if (delta >= TimeSpan.Zero) return false;

        // Windows can step UTC back when synchronizing in Modern Standby or soon after
        // wake. Bound the actual correction (including elapsed time), not just the UTC step.
        if (lastStandbyStamp is long standby && clock.GetElapsedTime(standby, stamp) <= TimeSpan.FromMinutes(2)
            && skew <= TimeSpan.FromSeconds(5)) return false;
        // Outside the existing wake tolerance, require evidence of this exact Windows time step.
        return skew > TimeSpan.FromSeconds(30) || ConfirmTimeSync?.Invoke(now, elapsed, skew) != true;
    }

    public FamilyStatus Tick(bool isActive, bool flush = false, bool? parentConsole = null)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            var stamp = clock.GetTimestamp();
            var elapsed = initialized ? clock.GetElapsedTime(lastStamp, stamp) : TimeSpan.Zero;
            var awake = AwakeTicks?.Invoke() ?? 0;
            var delta = now - lastUtc;
            var date = DailyBudget.KoreaDate(now);
            var oldDate = DailyBudget.KoreaDate(lastUtc);
            bool rollover = date != oldDate;
            var visible = AwakeTicks != null && initialized
                ? TimeSpan.FromTicks(Math.Clamp(awake - lastAwake, 0, Math.Max(0, elapsed.Ticks)))
                : elapsed;
            var suspended = elapsed - visible > TimeSpan.FromMilliseconds(100);
            if (suspended) lastStandbyStamp = stamp;
            if (!hold && ClockChanged(now, stamp, delta, elapsed, date < oldDate))
            {
                var details = $"clock-hold initialized={initialized} dateReversed={date < oldDate} " +
                    $"deltaMs={(long)delta.TotalMilliseconds} elapsedMs={(long)elapsed.TotalMilliseconds} " +
                    $"skewMs={(long)(elapsed - delta).TotalMilliseconds}";
                Ledger.Write(db, l =>
                {
                    Put(l, "hold", "1");
                    l.Record(AuditKind.ClockHoldTriggered, now);
                    PolicyLog.RecordClock(l, now, details);
                    return true;
                });
                hold = true;
            }
            // A verified backward step must not add time to a running assignment.
            // Move its UTC deadline so only the visible monotonic interval is spent.
            var deadlineShift = TimeSpan.Zero;
            if (!hold && previous?.Homework is { PausedAt: null })
            {
                if (delta < TimeSpan.Zero) deadlineShift = delta - visible;
                else if (suspended) deadlineShift = elapsed - visible;
            }
            // Only the session monitor can confirm a locked child or an unlocked return.
            // Reads (including a status request racing resume) preserve the current pause.
            bool? pause = Fault != null || parentConsole == true ? true :
                parentConsole == false ? !isActive : null;
            var g = grants.Status(pause, now, deadlineShift);
            var charge = initialized && active && previous?.Mode == OperatingMode.General && !hold;
            // A sleep interval may span midnight. Split the awake interval only once.
            var beforeBoundary = rollover ? TimeSpan.FromDays(1) - lastUtc.ToOffset(TimeSpan.FromHours(9)).TimeOfDay : visible;
            var beforeTicks = Math.Min(visible.Ticks, beforeBoundary.Ticks);
            long chargedTicks = 0;
            if (charge)
            {
                var allowed = TimeSpan.FromSeconds(previous!.UntilEnd);
                chargedTicks = Math.Max(0, Math.Min(beforeTicks, allowed.Ticks));
                pendingTicks += chargedTicks;
            }
            var today = week[(int)date.DayOfWeek];
            var daily = today.Minutes * 60L;
            var saved = db.ReadBudget(date, daily);
            if (rollover)
            {
                var oldDaily = week[(int)oldDate.DayOfWeek].Minutes * 60L;
                Persist(oldDate, now, true, db.ReadBudget(oldDate, oldDaily)
                    .Charge(oldDaily, pendingTicks / TimeSpan.TicksPerSecond));
                if (charge && date.DayNumber == oldDate.DayNumber + 1)
                {
                    var sinceMidnight = now.ToOffset(TimeSpan.FromHours(9)).TimeOfDay;
                    if (today.Contains(0))
                    {
                        var left = DailyBudget.RemainingSeconds(daily, g.ExtraSeconds, saved.BaseUsed, saved.ExtraUsed);
                        pendingTicks = Math.Min(Math.Min(sinceMidnight.Ticks, Math.Max(0, visible.Ticks - beforeTicks)),
                            TimeSpan.FromSeconds(Math.Min(left, today.SecondsLeft(0))).Ticks);
                    }
                }
            }
            var homeworkNow = g.Homework?.PausedAt ?? now;
            var usage = saved.Charge(daily, pendingTicks / TimeSpan.TicksPerSecond);
            var remaining = DailyBudget.RemainingSeconds(daily, g.ExtraSeconds, usage.BaseUsed, usage.ExtraUsed);
            int window = today.SecondsLeft((int)now.ToOffset(TimeSpan.FromHours(9)).TimeOfDay.TotalSeconds);
            var target = SessionDecision.Evaluate(stopped, hold || !g.Configured, g.Homework?.Deadline, remaining, window > 0, homeworkNow);
            var mode = Fault == null ? target : OperatingMode.Waiting;
            long end = mode switch
            {
                OperatingMode.Homework => (long)Math.Ceiling((g.Homework!.Deadline - homeworkNow).TotalSeconds),
                OperatingMode.General => Math.Min(remaining, window),
                _ => 0
            };
            // A restart before the next checkpoint must not mistake a corrected clock for another rollback.
            if (!initialized || flush || delta < TimeSpan.Zero || active != isActive || mode != previous?.Mode || hold != previous?.ClockHold ||
                pendingTicks >= 30 * TimeSpan.TicksPerSecond || now - checkpoint >= TimeSpan.FromSeconds(30))
                Persist(date, now, false, usage);
            active = isActive; lastAwake = awake; lastStamp = stamp; lastUtc = now; initialized = true;
            var timed = CanChangeTimeLimit && timeLimit && g.Configured;
            var sample = activity.Enabled && active && mode == OperatingMode.General;
            Record(() => activity.Advance(now, date, chargedTicks, sample && !flush));
            return previous = new(mode, remaining, end, g.Homework, stopped, hold, g.Configured, g.RetryAt,
                rules.Sites.Select(s => new SiteChoice(s.Id, s.Name, s.Enabled, s.AllowExport,
                    SiteRules.IsLittleFox(s) ? "항상 허용" : s.MicrophoneOrigins.Count > 0 ? "지정 주소" : "—")).ToArray(),
                week.ToArray(), child, Enforcing || timed, Fault, g.ExtraSeconds, timed, CanChangeTimeLimit,
                CanChangeHomeworkLimit && homeworkLimit && g.Configured, CanChangeHomeworkLimit)
                {
                    TargetMode = target, ClockHoldRestored = restoredHold,
                    Reporting = activity.Enabled, SampleFocus = sample, ReportingError = reportingError,
                    BudgetDate = date, UsedSeconds = usage.Total, BaseUsedSeconds = usage.BaseUsed,
                    ExtraRemainingSeconds = Math.Max(0, g.ExtraSeconds - usage.ExtraUsed),
                    TimerPaused = mode == OperatingMode.General ? !active : g.Homework?.PausedAt != null
                };
        }
    }
    private void Persist(DateOnly date, DateTimeOffset now, bool endOfDay, DailyBudget.Usage usage)
    {
        long seconds = pendingTicks / TimeSpan.TicksPerSecond;
        long fraction = endOfDay ? 0 : pendingTicks % TimeSpan.TicksPerSecond;
        Ledger.Write(db, l =>
        {
            if (seconds > 0) l.Execute("""
                INSERT INTO daily_usage(date,used_seconds) VALUES($p0,$p1)
                ON CONFLICT(date) DO UPDATE SET used_seconds=used_seconds+excluded.used_seconds
                """, date.ToString("O"), seconds);
            // Also snapshot legacy usage before a schedule change or a new approval.
            if (usage.Total > 0) l.Execute("""
                INSERT OR REPLACE INTO budget_usage(date,base_used,extra_used) VALUES($p0,$p1,$p2)
                """, date.ToString("O"), usage.BaseUsed, usage.ExtraUsed);
            Put(l, "clock", now.ToString("O"));
            Put(l, "fraction", fraction.ToString());
            return true;
        });
        pendingTicks = fraction; checkpoint = now;
    }
}
