using ManagerPC.Core;
using ManagerPC.Service;
using ManagerPC.Service.Storage;

namespace ManagerPC.Tests;

public class SessionFlowTests : IDisposable
{
    readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    readonly FakeClock clock = new();
    readonly Database db;
    readonly FamilySession session;
    public SessionFlowTests()
    {
        db = new(Path.Combine(folder.FullName, "data.db"));
        db.Initialize();
        session = Open();
        session.Password("test");
        session.Schedule(Week.Uniform(1, 0, 1440));
    }
    FamilySession Open() => new(db, folder.FullName, clock);
    void Advance(int seconds) => clock.Advance(seconds);

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void PolicyErrorsSurviveRestartAndAreGroupedUntilRecovery()
    {
        var log = new PolicyLog(db, clock);
        session.Import(Sites);
        Assert.Equal(GrantResult.Granted, session.Grant(new(Guid.NewGuid(), GrantKind.Homework, 10, ["art"], false), ""));
        session.Fault = "private details";
        var waiting = session.Tick(false, true);
        var cause = new System.ComponentModel.Win32Exception(5, "https://private.example");
        cause.Data["app"] = "C:\\private\\Protected.exe\r\n";
        cause.Data["processId"] = 123;
        cause.Data["operation"] = "kill";
        var error = new IOException("private", cause);
        log.Error("monitor", error, waiting, 2);
        Advance(1);
        log.Error("monitor", error, waiting, 2);
        var first = Assert.Single(Open().Diagnostics());
        Assert.Contains("app=Protected.exe operation=kill appPid=123", first.Details);
        Assert.Contains("native=5", first.Details);
        Assert.Contains("target=Homework mode=Waiting", first.Details);
        Assert.Contains("paused=True homeworkSeconds=600", first.Details);
        Assert.DoesNotContain("private", first.Details);
        Assert.DoesNotContain("\r", first.Details);
        log.Error("fallback-monitor", error, waiting, 2);
        log.Error("monitor", error, waiting, 2);
        Assert.Equal(2, session.Diagnostics().Length);
        Advance(1800);
        log.Error("monitor", error, waiting, 2);
        log.Recovered(waiting, 2);
        log.Recovered(waiting, 2);
        log.Error("monitor", error, waiting, 2);
        var entries = session.Diagnostics();
        Assert.Equal(5, entries.Length);
        Assert.StartsWith("recovered", entries[1].Details);
        static string Incident(PolicyDiagnostic row) => row.Details.Split("incident=")[1].Split(' ')[0];
        Assert.Equal(Incident(first), Incident(entries[1]));
        Assert.NotEqual(Incident(first), Incident(entries[0]));
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void PolicyDiagnosticsAreBoundedAndStorageErrorsDoNotEscape()
    {
        var log = new PolicyLog(db, clock);
        var state = session.Snapshot();
        using (var connection = db.Open())
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM n WHERE i<200)
                INSERT INTO policy_diagnostics(occurred_utc,details) SELECT $now, 'test' || i FROM n;
                """;
            cmd.Parameters.AddWithValue("$now", clock.GetUtcNow().ToString("O"));
            cmd.ExecuteNonQuery();
            log.Error("monitor", new IOException(), state, 1);
            cmd.CommandText = "SELECT count(*) FROM policy_diagnostics";
            Assert.Equal(200L, cmd.ExecuteScalar());
            Assert.Equal("test2", session.Diagnostics()[^1].Details);
            cmd.CommandText = "DROP TABLE policy_diagnostics";
            cmd.ExecuteNonQuery();
        }
        log.Error("apply-chrome", new IOException(), state, 1);
        log.Recovered(state, 1);
        db.Initialize();
        Assert.Empty(session.Diagnostics());
        log.Error("apply-chrome", new IOException(), state, 1);
        Assert.Single(session.Diagnostics());
    }

    DayPlan[] WednesdayAfterUse()
    {
        Advance(86430);
        Assert.Equal(DayOfWeek.Wednesday, clock.Day.DayOfWeek);
        var days = Week.Uniform(60, 0, 1440);
        session.Schedule(days);
        session.Tick(true);
        Advance(401);
        days[(int)DayOfWeek.Wednesday] = new(3, 0, 1440);
        return days;
    }

    [Fact]
    public void ParentCanStartThreeFreshMinutesWithoutDeletingUsageOrRefillingOnSave()
    {
        var days = WednesdayAfterUse();
        session.Schedule(days, clock.Day);
        var state = session.Snapshot();
        Assert.Equal(OperatingMode.General, state.Mode);
        Assert.Equal(180, state.Remaining);
        Assert.Equal(401, state.UsedSeconds);
        Assert.Equal(0, state.BaseUsedSeconds);
        Advance(23);
        session.Schedule(days);
        days[0] = new(90, 0, 1440);
        session.Schedule(days);
        Assert.Throws<ArgumentException>(() => session.Schedule(days, clock.Day.AddDays(-1)));
        var reopened = Open();
        Assert.Equal(157, reopened.Tick(true).Remaining);
        Advance(157);
        Assert.Equal(OperatingMode.Waiting, reopened.Snapshot().Mode);
        Assert.Equal(581, db.GetUsage(clock.Day));
        Assert.Single(reopened.Audit(), a => a.Kind == AuditKind.BaseTimeRestarted);
    }

    [Fact]
    public void TwoMinuteApprovalUnlocksAfterLimitReductionAndOnlyChargesNewUsage()
    {
        var days = WednesdayAfterUse();
        session.Schedule(days);
        Assert.Equal(OperatingMode.Waiting, session.Snapshot().Mode);
        var grant = new GrantRequest(Guid.NewGuid(), GrantKind.General, 2, [], false);
        Assert.Equal(GrantResult.Granted, session.Grant(grant, "test"));
        Assert.Equal(OperatingMode.General, session.Snapshot().Mode);
        Assert.Equal(120, session.Snapshot().UntilEnd);
        Advance(41);
        Assert.Equal(79, session.Tick(false).ExtraRemainingSeconds);
        var reopened = Open();
        Assert.Equal(79, reopened.Tick(true).Remaining);
        Assert.Equal(GrantResult.Duplicate, reopened.Grant(grant, "test"));
        Advance(79);
        Assert.Equal(OperatingMode.Waiting, reopened.Snapshot().Mode);
        Assert.Equal(521, db.GetUsage(clock.Day));
        Assert.Equal(GrantResult.Granted, reopened.Grant(grant with { Id = Guid.NewGuid() }, "test"));
        Assert.Equal(120, reopened.Snapshot().Remaining);
        Advance(12);
        reopened.Schedule(days, clock.Day);
        Assert.Equal(288, reopened.Snapshot().Remaining);
        Advance(182);
        Assert.Equal(106, reopened.Snapshot().ExtraRemainingSeconds);
        reopened.Stop(true);
        reopened.Stop(false);
        Assert.Equal(0, reopened.Snapshot().Remaining);
        Assert.Equal(GrantResult.Granted, reopened.Grant(grant with { Id = Guid.NewGuid() }, "test"));
        Assert.Equal(120, reopened.Snapshot().Remaining);
    }

    [Fact]
    public void LegacyCombinedUsageDoesNotReplayOldGrantsOrAbsorbNewOnes()
    {
        Advance(30);
        db.AddUsage(clock.Day, 101);
        using (var c = db.Open())
        using (var sql = c.CreateCommand())
        {
            sql.CommandText = "INSERT INTO extra_time(day,seconds) VALUES($date,60)";
            sql.Parameters.AddWithValue("$date", clock.Day.ToString("O"));
            sql.ExecuteNonQuery();
        }
        var upgraded = Open();
        Assert.Equal(19, upgraded.Snapshot().Remaining);
        upgraded.Schedule(Week.Uniform(0, 0, 1440));
        Assert.Equal(19, upgraded.Snapshot().Remaining);
        Assert.Equal(GrantResult.Granted, upgraded.Grant(new(Guid.NewGuid(), GrantKind.General, 2, [], false), "test"));
        Assert.Equal(139, Open().Snapshot().Remaining);
    }
    [Fact]
    public void ActiveUsageFlushesAndRestartsWithoutDuplicatingTime()
    {
        Advance(30);
        Assert.Equal(60, session.Tick(true).Remaining);
        Advance(29);
        Assert.Equal(31, session.Tick(true).Remaining);
        Assert.Equal(0, db.GetUsage(clock.Day));
        Advance(1);
        session.Tick(true);
        Assert.Equal(30, db.GetUsage(clock.Day));
        Advance(3);
        session.Tick(false);
        Assert.Equal(33, db.GetUsage(clock.Day));
        Advance(120);
        var restarted = Open();
        Assert.Equal(27, restarted.Tick(true).Remaining);
        Advance(27);
        Assert.Equal(OperatingMode.Waiting, restarted.Tick(true).Mode);
    }

    [Fact]
    public void MidnightDoesNotDuplicateCreditAndClockHoldPersists()
    {
        session.Tick(true);
        session.Grant(new(Guid.NewGuid(), GrantKind.General, 1, [], false), "test");
        var yesterday = clock.Day;
        Advance(45);
        Assert.Equal(45, session.Tick(true).Remaining);
        Assert.Equal(30, db.GetUsage(yesterday));
        clock.Utc = clock.Utc.AddSeconds(-20);
        Assert.True(session.Tick(true).ClockHold);
        var restarted = Open();
        Assert.True(restarted.Tick(true).ClockHold);
        clock.Utc = clock.Utc.AddSeconds(20);
        restarted.ConfirmClock();
        Assert.Equal(45, restarted.Tick(true).Remaining);
    }
    [Fact]
    public void WeekAndWindowLimitActivityAndRejectInvalidSettings()
    {
        var week = Week.Uniform(10, 480, 1200);
        week[1] = new(10, 0, 1440);
        session.Schedule(week);
        Assert.Equal(30, session.Tick(true).UntilEnd);
        Advance(35);
        Assert.Equal(OperatingMode.Waiting, session.Tick(true).Mode);
        Assert.Equal(600, session.Tick(true).Remaining);
        Assert.Throws<ArgumentException>(() => session.Schedule([]));
        Assert.Throws<ArgumentException>(() => session.Schedule(Week.Uniform(-1, 300, 0)));
        Assert.Throws<ArgumentException>(() => session.Schedule(Week.Uniform(30, 300, 300)));
    }

    [Fact]
    public void ChildStartPreservesFreeTimeAndPolicyFaultFreezesHomeworkUntilRecovery()
    {
        Advance(30); // Begin after midnight so the whole test shares one daily budget.
        var timed = new FamilySession(db, folder.FullName, clock, defaultHomeworkLimit: true) { Enforcing = true };
        timed.Import(Sites);
        timed.Tick(true);
        Advance(5);
        var start = new GrantRequest(Guid.NewGuid(), GrantKind.Homework, 1, ["art"], false);
        Assert.Equal(GrantResult.Granted, timed.Grant(start, ""));
        Advance(10);
        Assert.Equal(55, timed.Snapshot().Remaining);
        timed.Fault = "app access denied";
        Assert.Equal(OperatingMode.Waiting, timed.Tick(false, parentConsole: false).Mode);
        Assert.Equal(OperatingMode.Homework, timed.Snapshot().TargetMode);
        Advance(90);
        Assert.NotNull(timed.Tick(false, parentConsole: false).Homework!.PausedAt);
        Assert.Equal(GrantResult.Invalid, timed.Grant(start with { Id = Guid.NewGuid() }, ""));
        timed.Fault = null;
        Assert.Equal(50, timed.Tick(true, parentConsole: false).UntilEnd);
        timed.Fault = "app access denied";
        var finish = new GrantRequest(Guid.NewGuid(), GrantKind.Cancel, 0, [], false);
        Assert.Equal(GrantResult.Granted, timed.Grant(finish, ""));
        Assert.Null(timed.Snapshot().Homework);
        Assert.Equal(OperatingMode.Waiting, timed.Snapshot().Mode);
        Assert.Equal(OperatingMode.General, timed.Snapshot().TargetMode);
        timed.Fault = null;
        Assert.Equal(OperatingMode.General, timed.Tick(true).Mode);
        Assert.Equal(55, timed.Snapshot().Remaining);
    }

    [Fact]
    public void HomeworkExpiryAndManualStopOverrideGeneral()
    {
        session.Tick(true);
        session.Import(Sites);
        Advance(5);
        Assert.Equal(GrantResult.Granted, session.Grant(new(Guid.NewGuid(), GrantKind.Homework, 1, ["art"], true), "test"));
        Assert.Equal(OperatingMode.Homework, session.Tick(false).Mode);
        Advance(70);
        Assert.Equal(OperatingMode.General, session.Tick(true).Mode);
        session.Grant(new(Guid.NewGuid(), GrantKind.Homework, 1, ["art"], true), "test");
        session.Stop(true);
        Assert.Equal(OperatingMode.Waiting, Open().Tick(true).Mode);
        Assert.Equal(GrantResult.Invalid, session.Grant(new(Guid.NewGuid(), GrantKind.General, 1, [], false), "test"));
        session.Stop(false);
        Assert.Null(session.Tick(true).Homework);
    }
    public const string Sites = """
    {"schemaVersion":1,"sites":[{"id":"art","name":"Art","startUrl":"https://art.example/","enabled":true,"allowExport":true,"allowedUrls":["https://art.example/"],"microphoneOrigins":[]}]}
    """;
    [Fact]
    public void ParentConsoleFreezesHomeworkThroughMidnightAndRestartUntilChildReturns()
    {
        session.Import(Sites);
        session.Schedule(Week.Uniform(0, 0, 1440));
        session.Tick(true);
        Assert.Equal(GrantResult.Granted, session.Grant(new(Guid.NewGuid(), GrantKind.Homework, 1, ["art"], true), "test"));
        Advance(13);
        var paused = session.Tick(false, parentConsole: true);
        Assert.Equal(47, paused.UntilEnd);
        Assert.Equal(clock.Utc, paused.Homework!.PausedAt);
        Advance(120);
        Assert.Equal(47, session.Snapshot().UntilEnd);
        var next = Open();
        Assert.Equal(47, next.Tick(false, parentConsole: true).UntilEnd);
        Advance(30);
        var resumed = next.Tick(true, parentConsole: false);
        Assert.Null(resumed.Homework!.PausedAt);
        Assert.True(resumed.Homework.Export);
        Assert.Equal(clock.Utc.AddSeconds(47), resumed.Homework.Deadline);
        Advance(20);
        Assert.Equal(27, next.Tick(false, parentConsole: true).UntilEnd);
        Advance(40);
        Assert.Equal(27, next.Tick(true, parentConsole: false).UntilEnd);
        Advance(27);
        Assert.Equal(OperatingMode.Waiting, next.Tick(true).Mode);
        Assert.Null(next.Tick(false, parentConsole: true).Homework);
    }

    [Fact]
    public void PausedHomeworkStillLosesRevokedSite()
    {
        session.Import(Sites);
        session.Grant(new(Guid.NewGuid(), GrantKind.Homework, 1, ["art"], false), "test");
        session.Tick(false, parentConsole: true);
        Advance(90);
        session.Toggle("art", false);
        session.Toggle("art", true);
        Assert.Null(session.Tick(true, parentConsole: false).Homework);
    }

    [Fact]
    public void TimedModePersistsAndWaitsOnlyAfterBothAllowancesRunOut()
    {
        Assert.Throws<UnauthorizedAccessException>(() => session.SetTimeLimit(true));
        FamilySession Timed() => new(db, folder.FullName, clock) { AllowTimeLimit = true };
        Timed().SetTimeLimit(true);
        var current = Timed();
        current.Import(Sites);
        current.Tick(true);
        current.Grant(new(Guid.NewGuid(), GrantKind.Homework, 1, ["art"], false), "test");
        Advance(60);
        Assert.Equal(OperatingMode.General, current.Tick(true).Mode);
        Advance(60);
        var end = current.Tick(true);
        Assert.True(end.Enforcing && end.TimeLimitOnly);
        Assert.Equal(OperatingMode.Waiting, end.Mode);
        current.Grant(new(Guid.NewGuid(), GrantKind.General, 1, [], false), "test");
        Assert.Equal(OperatingMode.General, current.Snapshot().Mode);
        current.SetTimeLimit(false);
        Assert.False(Timed().Snapshot().Enforcing);
    }
    [Fact]
    public void BadFileDoesNotReplaceApprovedRulesAndToggleRevokesPermanently()
    {
        session.Import(Sites);
        session.Grant(new(Guid.NewGuid(), GrantKind.Homework, 10, ["art"], true), "test");
        Assert.Throws<InvalidDataException>(() => session.Import("bad"));
        Assert.True(Open().Tick(true).Homework!.Export);
        session.Toggle("art", false);
        session.Toggle("art", true);
        Assert.Null(Open().Tick(true).Homework);
    }
    [Fact]
    public void LockedGeneralPreservesBudgetAndCannotExtendSchedule()
    {
        session.Schedule(Week.Uniform(10, 0, 1440));
        session.Tick(true, parentConsole: false);
        Advance(7);
        var locked = session.Tick(false, parentConsole: false);
        Assert.True(locked.TimerPaused);
        Assert.Equal(593, locked.Remaining);
        Advance(12);
        Assert.Equal(593, session.Snapshot().Remaining);
        var resumed = session.Tick(true, parentConsole: false);
        Assert.False(resumed.TimerPaused);
        Assert.Equal(11, resumed.UntilEnd);
        Advance(2);
        Assert.Equal(591, session.Tick(false, parentConsole: false).Remaining);
        Advance(9);
        session.Schedule(Week.Uniform(10, 60, 1440));
        Assert.Equal(OperatingMode.Waiting, session.Tick(true, parentConsole: false).Mode);
        session.Schedule(Week.Uniform(10, 0, 1440));
        session.Stop(true);
        Assert.Equal(OperatingMode.Waiting, session.Tick(true, parentConsole: false).Mode);
    }

    [Fact]
    public void LockedHomeworkSurvivesSleepAndParentSwitchWithNoDoubleCredit()
    {
        long awake = 0;
        var local = new FamilySession(db, folder.FullName, clock) { AwakeTicks = () => awake };
        local.Import(Sites);
        local.Tick(true, parentConsole: false);
        local.Grant(new(Guid.NewGuid(), GrantKind.Homework, 1, ["art"], true), "test");
        Advance(7); awake += TimeSpan.FromSeconds(7).Ticks;
        var locked = local.Tick(false, parentConsole: false);
        Assert.True(locked.TimerPaused);
        Assert.Equal(53, locked.UntilEnd);
        Advance(1800);
        Assert.Equal(53, local.Snapshot().UntilEnd);
        Assert.Equal(53, local.Tick(false, parentConsole: true).UntilEnd);
        Advance(30); awake += TimeSpan.FromSeconds(30).Ticks;
        Assert.True(local.Tick(false, parentConsole: false).TimerPaused);
        var resumed = local.Tick(true, parentConsole: false);
        Assert.False(resumed.TimerPaused);
        Assert.Equal(53, resumed.UntilEnd);
        Assert.Equal(60, resumed.Remaining);
        Assert.True(resumed.Homework!.Export);
        Advance(53); awake += TimeSpan.FromSeconds(53).Ticks;
        Assert.Equal(OperatingMode.General, local.Tick(true, parentConsole: false).Mode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SleepAcrossDeadlineAndMidnightIsSettledBeforeHomeworkExpiry(bool wakeUnlocked)
    {
        long awake = 0;
        var local = new FamilySession(db, folder.FullName, clock) { AwakeTicks = () => awake };
        local.Import(Sites);
        local.Tick(true, parentConsole: false);
        local.Grant(new(Guid.NewGuid(), GrantKind.Homework, 1, ["art"], false), "test");
        Advance(1800); awake += TimeSpan.FromSeconds(4).Ticks;
        var wake = local.Tick(wakeUnlocked, parentConsole: false);
        Assert.False(wake.ClockHold);
        Assert.Equal(OperatingMode.Homework, wake.Mode);
        Assert.Equal(!wakeUnlocked, wake.TimerPaused);
        Assert.Equal(56, wake.UntilEnd);
        Assert.Equal(56, local.Snapshot().UntilEnd);
        Advance(10); awake += TimeSpan.FromSeconds(10).Ticks;
        Assert.Equal(wakeUnlocked ? 46 : 56, local.Tick(true, parentConsole: false).UntilEnd);
        Assert.Equal(60, local.Snapshot().Remaining);
    }

    [Fact]
    public void SuspendAndResumeDoNotSpendTheSleepInterval()
    {
        Advance(30);
        long ticks = 1;
        var local = new FamilySession(db, folder.FullName, clock) { AwakeTicks = () => ticks };
        local.Tick(true);
        Advance(1800); ticks += TimeSpan.FromSeconds(4).Ticks;
        var state = local.Tick(true);
        Assert.Equal(56, state.Remaining);
        Assert.False(state.ClockHold);
    }
    [Fact]
    public void ExhaustedDayUnlocksInStandbyAndTimeSyncDoesNotRelockOrSpendNewBudget()
    {
        var yesterday = clock.Day;
        var week = Week.Uniform(65, 0, 1440);
        week[(int)yesterday.DayOfWeek] = new(60, 0, 1440);
        session.Schedule(week);
        db.AddUsage(yesterday, 3600);
        long visible = 0;
        var timed = new FamilySession(db, folder.FullName, clock)
            { AllowTimeLimit = true, AwakeTicks = () => visible };
        timed.SetTimeLimit(true);
        Assert.Equal(OperatingMode.Waiting, timed.Tick(true, parentConsole: false).Mode);
        timed.Tick(false, parentConsole: false);
        Advance(30 + 3998); // 01:06:38, with the screen still off
        var midnight = timed.Snapshot();
        Assert.Equal(OperatingMode.General, midnight.TargetMode);
        Assert.True(midnight.TimerPaused);
        Assert.Equal(3900, midnight.Remaining);

        Advance(1);
        clock.Utc = clock.Utc.AddMilliseconds(-1564);
        var synced = timed.Tick(false, parentConsole: false);
        Assert.False(synced.ClockHold);
        Assert.Equal(OperatingMode.General, synced.Mode);
        Advance(420);
        var wake = timed.Tick(true, parentConsole: false);
        Assert.Equal(OperatingMode.General, wake.TargetMode);
        Assert.False(wake.TimerPaused);
        Assert.Equal(3900, wake.Remaining);
        Assert.Equal(0, wake.UsedSeconds);
        Advance(12);
        visible += TimeSpan.FromSeconds(12).Ticks;
        Assert.Equal(3888, timed.Tick(false, true).Remaining);
        Assert.Equal(3600, db.GetUsage(yesterday));
        Assert.Equal(3888, Open().Tick(true).Remaining);
    }

    [Theory]
    [InlineData(1, -20)]
    [InlineData(5, -6)]
    [InlineData(1, 180)]
    public void ClockProtectionStillAppliesDuringStandbyAndAcrossMidnight(int elapsed, int correction)
    {
        var timed = new FamilySession(db, folder.FullName, clock) { AwakeTicks = () => 0 };
        timed.Tick(false);
        Advance(elapsed);
        clock.Utc = clock.Utc.AddSeconds(correction);
        Assert.True(timed.Tick(false).ClockHold);
        Advance(3600);
        Assert.True(timed.Tick(false).ClockHold);
        Assert.True(Open().Tick(true).ClockHold);
    }

    [Fact]
    public void ParentConsoleAloneDoesNotEnableStandbyTolerance()
    {
        long awake = 0;
        var timed = new FamilySession(db, folder.FullName, clock) { AwakeTicks = () => awake };
        timed.Tick(false, parentConsole: true);
        Advance(1);
        awake += TimeSpan.TicksPerSecond;
        clock.Utc = clock.Utc.AddMilliseconds(-1564);
        Assert.True(timed.Tick(false, parentConsole: true).ClockHold);
    }

    [Fact]
    public void StandbyCorrectionCannotReopenYesterday()
    {
        var timed = new FamilySession(db, folder.FullName, clock) { AwakeTicks = () => 0 };
        Advance(30);
        timed.Tick(false);
        Advance(1);
        clock.Utc = clock.Utc.AddMilliseconds(-1564);
        Assert.True(timed.Tick(false).ClockHold);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(121, true)]
    public void TimeSyncToleranceAfterWakeIsBrief(int seconds, bool expectHold)
    {
        long awake = 0;
        var timed = new FamilySession(db, folder.FullName, clock) { AwakeTicks = () => awake };
        timed.Tick(true);
        Advance(3600);
        Assert.Equal(60, timed.Tick(true).Remaining);
        Advance(seconds);
        awake += TimeSpan.FromSeconds(seconds).Ticks;
        timed.Tick(true);
        Advance(1);
        awake += TimeSpan.TicksPerSecond;
        clock.Utc = clock.Utc.AddMilliseconds(-1564);
        var synced = timed.Tick(true);
        Assert.Equal(expectHold, synced.ClockHold);
        if (!expectHold) Assert.Equal(58, synced.Remaining);
    }

    [Fact]
    public void ConfirmedWindowsCorrectionKeepsBudgetAndAllowsHomework()
    {
        var timed = new FamilySession(db, folder.FullName, clock)
        {
            AllowTimeLimit = true,
            ConfirmTimeSync = (now, elapsed, skew) => now == clock.Utc &&
                elapsed == TimeSpan.FromSeconds(1) && skew == TimeSpan.FromMilliseconds(14190)
        };
        timed.Import(Sites);
        timed.SetTimeLimit(true);
        timed.SetHomeworkLimit(true);
        timed.Tick(true);
        Advance(1);
        clock.Utc = clock.Utc.AddMilliseconds(-14190);
        var synced = timed.Tick(true);
        Assert.False(synced.ClockHold);
        Assert.Equal(OperatingMode.General, synced.Mode);
        Assert.Equal(59, synced.Remaining);
        Assert.Equal(GrantResult.Granted, timed.Grant(new(Guid.NewGuid(), GrantKind.Homework, 1, ["art"], false), ""));
        Advance(1);
        clock.Utc = clock.Utc.AddMilliseconds(-14190);
        var study = timed.Tick(true);
        Assert.Equal(OperatingMode.Homework, study.Mode);
        Assert.Equal(59, study.UntilEnd);
        Assert.Equal(59, study.Remaining);
        Assert.Equal(59, Open().Tick(true).UntilEnd);
    }

    [Theory]
    [InlineData(1, 14190, false)]
    [InlineData(1, 31000, true)]
    [InlineData(31, 14190, true)]
    public void UnverifiedLargeOrDateReversingStepsStillRequireParent(int advance, int ms, bool verified)
    {
        var timed = new FamilySession(db, folder.FullName, clock) { ConfirmTimeSync = (_, _, _) => verified };
        Advance(advance);
        timed.Tick(true);
        Advance(1);
        clock.Utc = clock.Utc.AddMilliseconds(-ms);
        Assert.True(timed.Tick(true).ClockHold);
        Assert.True(Open().Tick(true).ClockHold);
    }

    [Theory]
    [InlineData("2026-12-27T01:38:25.228Z", "2026-12-27T01:38:30.566Z", 2902750)]
    [InlineData("2026-12-30T07:07:19.823Z", "2026-12-30T07:07:22.754Z", 80850328)]
    [InlineData("2026-12-31T09:32:02.127Z", "2026-12-31T09:32:05.724Z", 2259906)]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void MatchingWindowsTimeEventsDoNotLockOrExtendUsage(string after, string before, int tick)
    {
        // Replay a one-second poll spanning a real Windows event 261.
        clock.Utc = DateTimeOffset.Parse(before).AddMilliseconds(-700);
        var timed = new FamilySession(db, folder.FullName, clock)
        {
            ConfirmTimeSync = (now, elapsed, skew) => Service.Windows.WindowsTimeSync.Matches(
                now, elapsed, skew, (ulong)tick + 300, after, before, (ulong)tick)
        };
        timed.Tick(true);
        Advance(1);
        clock.Utc = DateTimeOffset.Parse(after).AddMilliseconds(300);
        var result = timed.Tick(true);
        Assert.False(result.ClockHold);
        Assert.Equal(59, result.Remaining);
        Assert.Equal(OperatingMode.General, Open().Tick(true).Mode);
    }

    [Fact]
    public void LegacyHoldIsReportedOnceAndConfirmationSurvivesRestartWithoutResettingUsage()
    {
        session.Tick(true);
        Advance(7);
        session.Tick(false, true);
        Ledger.Write(db, ledger =>
        {
            ledger.Execute("INSERT OR REPLACE INTO settings(key,value) VALUES('hold','1')");
            return true;
        });
        var updated = Open();
        Assert.True(updated.Tick(true).ClockHoldRestored);
        Assert.Equal(OperatingMode.Waiting, updated.Snapshot().Mode);
        Advance(1);
        var rebooted = Open();
        Assert.True(rebooted.Tick(true).ClockHold);
        Assert.Equal("clock-restored", Assert.Single(rebooted.Diagnostics()).Details);
        Assert.DoesNotContain(rebooted.Audit(), a => a.Kind == AuditKind.ClockHoldTriggered);

        rebooted.ConfirmClock();
        var recovered = Open();
        var state = recovered.Tick(true);
        Assert.False(state.ClockHold);
        Assert.False(state.ClockHoldRestored);
        Assert.Equal(OperatingMode.General, state.Mode);
        Assert.Equal(53, state.Remaining);
        Assert.Equal("clock-confirmed", recovered.Diagnostics()[0].Details);
        recovered.Import(Sites);
        Assert.Equal(GrantResult.Granted, recovered.Grant(new(Guid.NewGuid(), GrantKind.Homework, 1, ["art"], false), ""));
        recovered.ConfirmClock();
        Assert.Equal(OperatingMode.Homework, recovered.Snapshot().Mode);
        Assert.Single(recovered.Audit(), a => a.Kind == AuditKind.ClockConfirmed);

        clock.Utc = clock.Utc.AddSeconds(-1);
        var next = recovered.Tick(true);
        Assert.True(next.ClockHold);
        Assert.False(next.ClockHoldRestored);
        Assert.True(Open().Snapshot().ClockHoldRestored);
        Assert.Equal(2, recovered.Diagnostics().Count(d => d.Details == "clock-restored"));
    }

    [Fact]
    public void ClockHoldAndParentRecoveryStillWorkWithoutTheDiagnosticTable()
    {
        Ledger.Write(db, ledger => { ledger.Execute("DROP TABLE policy_diagnostics"); return true; });
        session.Tick(true);
        clock.Utc = clock.Utc.AddSeconds(-1);
        Assert.True(session.Tick(true).ClockHold);
        var restored = Open();
        Assert.True(restored.Tick(true).ClockHoldRestored);
        restored.ConfirmClock();
        Assert.False(Open().Tick(true).ClockHold);
        Assert.Contains(restored.Audit(), a => a.Kind == AuditKind.ClockHoldTriggered);
        Assert.Contains(restored.Audit(), a => a.Kind == AuditKind.ClockConfirmed);
    }

    [Fact]
    public void ClockRollbackHoldPersistsAcrossTinyBackwardsJumps()
    {
        session.Tick(true);
        clock.Utc = clock.Utc.AddSeconds(-1);
        Assert.True(session.Tick(true).ClockHold);
        Assert.True(Open().Tick(true).ClockHold);
        Assert.Contains(session.Audit(), a => a.Kind == AuditKind.ClockHoldTriggered);
        var entry = Assert.Single(session.Diagnostics(), d => d.Details.StartsWith("clock-hold "));
        Assert.Contains("deltaMs=-1000", entry.Details);
        Assert.Contains("skewMs=1000", entry.Details);
    }

    [Fact]
    public void MultiDayPowerOffDoesNotTriggerClockHoldUnlessJumpIsExtreme()
    {
        session.Tick(false, true);
        Advance(5 * 86400);
        var afterHoliday = Open();
        Assert.False(afterHoliday.Tick(true).ClockHold);
        afterHoliday.Tick(false, true);

        Advance(91 * 86400);
        var extreme = Open();
        Assert.True(extreme.Tick(true).ClockHold);
        Assert.Contains(extreme.Audit(), a => a.Kind == AuditKind.ClockHoldTriggered);
    }
    [Fact]
    public void SiteUpdateWhileActiveCannotExpandGrant()
    {
        session.Import(Sites);
        session.Grant(new(Guid.NewGuid(), GrantKind.Homework, 5, ["art"], true), "test");
        session.Import(Sites.Replace("art.example", "modified.example"));
        Assert.Null(session.Tick(true).Homework);
    }
    [Fact]
    public void ThirdSiteWithoutOptionalPermissionsDefaultsToDeny()
    {
        session.Import(Sites.Replace("\"allowExport\":true,", "").Replace(",\"microphoneOrigins\":[]", ""));
        Assert.False(Assert.Single(session.Sites).AllowExport);
        Assert.Empty(Assert.Single(session.Sites).MicrophoneOrigins);
    }
    [Fact]
    public void ParentEditFileKeepsKoreanNamesReadable()
    {
        session.Import(Sites.Replace("Art", "새 학습 사이트"));
        Assert.Contains("새 학습 사이트", session.SiteJson());
    }

    [Fact]
    public void SuspendedMidnightCannotBillBothDaysForTheSameSecond()
    {
        long awake = 1;
        var view = new FamilySession(db, folder.FullName, clock) { AwakeTicks = () => awake };
        var before = clock.Day;
        view.Tick(true);
        Advance(60); awake += TimeSpan.TicksPerSecond;
        view.Tick(false, true);
        Assert.Equal(1, db.GetUsage(before) + db.GetUsage(clock.Day));
    }

    [Fact]
    public void ForegroundIntervalsFollowTheChildClockAndKeepOnlyHostNames()
    {
        session.ChildProcesses(new Dictionary<int, string> { [1] = "Chrome.EXE", [2] = "Paint.exe" });
        Assert.False(session.Tick(true).SampleFocus);
        session.Focus(new(1, "disabled.test"));
        session.SetReporting(true);
        Assert.True(session.Tick(true).SampleFocus);
        session.Focus(new(1, "https://School.test/lesson?secret=true"));
        Advance(2);
        session.Tick(true);
        session.Focus(new(1, "school.test/page"));
        Advance(1);
        session.Tick(true);
        session.Focus(new(2, "untrusted.test"));
        Advance(1);
        session.Tick(false);
        session.Focus(new(1, "inactive.test"));
        Advance(5);
        session.Tick(true);
        session.Focus(new(999, "unknown.test"));
        Advance(1);
        session.Tick(true);
        session.Blocked("Game.exe", "policy");
        var report = session.Report(1);
        Assert.Equal(2, report.Allowed);
        Assert.Equal(1, report.Blocked);
        Assert.Equal("game.exe", Assert.Single(report.Blocks).App);
        Assert.Equal(4000, Assert.Single(report.Days).Milliseconds);
        Assert.Equal(new ActivityTotal("school.test", 3000, 1), Assert.Single(report.Hosts));
        Assert.Equal(new ActivityTotal("chrome.exe", 3000, 1), report.Apps[0]);
        Assert.Equal(new ActivityTotal("paint.exe", 1000, 1), report.Apps[1]);
        Assert.Equal(3, report.Recent.Length);
        Assert.True(Open().Snapshot().Reporting);
        session.SetReporting(false);
        session.Blocked("hidden.exe", "limit");
        Assert.Single(session.Report(7).Blocks);
        session.ClearActivity();
        Assert.Empty(session.Report(30).Recent);
        Assert.False(Open().Snapshot().Reporting);
        Assert.Equal(55, session.Snapshot().Remaining);
    }

    [Fact]
    public void ActivityBreaksAtMidnightAndDoesNotContinueIntoHomeworkOrAfterLostSamples()
    {
        session.SetReporting(true);
        session.ChildProcesses(new Dictionary<int, string> { [1] = "brave.exe" });
        Advance(29);
        session.Tick(true);
        session.Focus(new(1, "last.test"));
        Advance(2);
        session.Tick(true);
        Assert.Empty(session.Report(1).Recent);
        Assert.Equal(1000, Assert.Single(session.Report(7).Days).Milliseconds);
        session.Focus(new(1, "today.test"));
        Advance(1);
        session.Tick(true);
        Advance(10);
        session.Tick(true);
        Assert.Equal(1000, Assert.Single(session.Report(1).Days).Milliseconds);
        session.Import(Sites);
        session.Grant(new(Guid.NewGuid(), GrantKind.Homework, 2, ["art"], false), "test");
        Assert.False(session.Tick(true).SampleFocus);
        session.Focus(new(1, "excluded.test"));
        Assert.Single(session.Report(1).Hosts);
        Advance(31 * 86400);
        session.Tick(false);
        using var connection = db.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM activity";
        Assert.Equal(0L, cmd.ExecuteScalar());
    }

    [Theory]
    [InlineData("https://foo.test/path?q=secret#fragment", "foo.test")]
    [InlineData("www.Example.com:443/abc", "www.example.com")]
    [InlineData("https://a:b@foo.test", null)]
    [InlineData("chrome://settings", null)]
    [InlineData("file:///C:/Users/test", null)]
    [InlineData("some search", null)]
    public void SiteHistoryRedactsSensitiveParts(string input, string? expected)
        => Assert.Equal(expected, SiteAddress.Host(input));

    public void Dispose() => folder.Delete(true);

    class FakeClock : TimeProvider
    {
        public DateTimeOffset Utc = new(2026, 12, 21, 14, 59, 30, TimeSpan.Zero);
        public DateOnly Day => DailyBudget.KoreaDate(Utc);
        long elapsed;
        public override DateTimeOffset GetUtcNow() => Utc;
        public override long GetTimestamp() => elapsed;
        public void Advance(int seconds) { Utc = Utc.AddSeconds(seconds); elapsed += seconds * TimestampFrequency; }
    }
}
