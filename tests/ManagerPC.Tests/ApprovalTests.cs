using ManagerPC.Core;
using ManagerPC.Service.Auth;
using ManagerPC.Service.Storage;
using Microsoft.Data.Sqlite;

namespace ManagerPC.Tests;

public sealed class ApprovalTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("approval-");
    private readonly Clock clock = new();
    private readonly Database db;
    private const string Password = "test-only-secret";
    private static readonly SiteRule Fox = new("fox", "Fox", "https://fox.example/", true, false, ["https://fox.example/"], []);
    private static readonly SiteRule Canva = new("canva", "Canva", "https://canva.example/", true, true, ["https://canva.example/"], []);
    private SiteRule[] sites = [Fox, Canva];
    private GrantHandler Open() => new(db, () => sites, clock);
    private static GrantRequest General() => new(Guid.NewGuid(), GrantKind.General, 10, [], false);

    public ApprovalTests()
    {
        db = new Database(Path.Combine(folder.FullName, "test.db"));
        db.Initialize();
        Open().SetPassword(Password);
    }

    [Fact]
    public void FailedAttemptsSurviveRestartWithoutCountingRetriesTwice()
    {
        var handler = Open();
        var first = General();
        Assert.Equal(GrantResult.BadPassword, handler.Submit(first, "wrong"));
        Assert.Equal(GrantResult.Duplicate, handler.Submit(first, Password));
        for (var i = 2; i <= 4; i++)
            Assert.Equal(GrantResult.BadPassword, handler.Submit(General(), "wrong"));
        Assert.Null(handler.Status().RetryAt);
        Assert.Equal(GrantResult.BadPassword, handler.Submit(General(), "wrong"));
        var reopened = Open();
        Assert.Equal(clock.Now.AddSeconds(5), reopened.Status().RetryAt);
        Assert.Equal(GrantResult.Throttled, reopened.Submit(General(), Password));
        clock.Now = clock.Now.AddSeconds(5);
        Assert.Equal(GrantResult.BadPassword, reopened.Submit(General(), "wrong"));
        Assert.Equal(clock.Now.AddSeconds(10), reopened.Status().RetryAt);
        clock.Now = clock.Now.AddSeconds(10);
        Assert.Equal(GrantResult.Granted, reopened.Submit(General(), Password));
        Assert.Null(reopened.Status().RetryAt);
        Assert.Equal(6, reopened.Audit().Count(x => x.Kind == AuditKind.AuthenticationFailed));
    }

    [Fact]
    public void DirectStartCannotReplaceHomeworkResetBackoffOrGrantExport()
    {
        var h = Open();
        var request = new GrantRequest(Guid.NewGuid(), GrantKind.Homework, 10, ["canva"], false);
        for (int i = 0; i < 5; i++) h.Submit(General(), "wrong");
        var retry = h.Status().RetryAt;
        Assert.NotNull(retry);
        Assert.Equal(GrantResult.Granted, h.Submit(request, ""));
        Assert.Equal(AuditKind.HomeworkStarted, h.Audit()[0].Kind);
        Assert.Equal(GrantResult.Duplicate, h.Submit(request, ""));
        Assert.Equal(retry, h.Status().RetryAt);
        var end = clock.Now.AddMinutes(10);
        clock.Now = clock.Now.AddSeconds(10);
        Assert.Equal(GrantResult.Invalid, Open().Submit(request with { Id = Guid.NewGuid() }, ""));
        Assert.Equal(end, h.Status().Homework!.Deadline);
        Assert.False(h.Status().Homework!.Export);
        Assert.Equal(GrantResult.BadPassword, h.Submit(request with { Id = Guid.NewGuid(), Export = true }, ""));
        Assert.Equal(clock.Now.AddSeconds(10), h.Status().RetryAt);
    }

    [Fact]
    public void RequestContractAndAuditExposeOnlyApprovalMetadata()
    {
        var request = General();
        var json = System.Text.Json.JsonSerializer.Serialize(request, System.Text.Json.JsonSerializerOptions.Web);
        Assert.Contains("\"requestId\"", json);
        var h = Open();
        h.Submit(request, Password);
        Assert.Equal("Granted", h.Audit().First().Result);
        h.Submit(General(), "wrong");
        var denied = h.Audit().First();
        Assert.Equal("BadPassword", denied.Result);
        Assert.Empty(denied.SiteIds);
    }

    [Fact]
    public void BackoffIsCappedAndSurvivesReopeningTheDatabase()
    {
        var h = Open();
        for (int i = 0; i < 4; i++) h.Submit(General(), "wrong");
        foreach (var seconds in new[] { 5, 10, 20, 40, 80, 160, 300, 300 })
        {
            Assert.Equal(GrantResult.BadPassword, h.Submit(General(), "wrong"));
            clock.Now = clock.Now.AddSeconds(seconds);
            var reopened = Open();
            clock.Now = clock.Now.AddMilliseconds(-1);
            Assert.Equal(clock.Now.AddMilliseconds(1), reopened.Status().RetryAt);
            clock.Now = clock.Now.AddMilliseconds(1);
            Assert.Null(reopened.Status().RetryAt);
        }
    }

    [Fact]
    public async Task ConcurrentRetriesCreditTodayOnlyOnce()
    {
        var request = General();
        var results = await Task.WhenAll(Enumerable.Range(0, 2)
            .Select(_ => Task.Run(() => Open().Submit(request, Password))));
        Assert.Contains(GrantResult.Duplicate, results);
        Assert.Contains(GrantResult.Granted, results);
        Assert.Equal(600, Open().Status().ExtraSeconds);
        clock.Now = clock.Now.AddMinutes(30);
        Assert.Equal(0, Open().Status().ExtraSeconds);
    }

    [Fact]
    public void HomeworkChangesPreserveDeadlineAndRevokedSitesDoNotReturn()
    {
        var h = Open();
        var request = new GrantRequest(Guid.NewGuid(), GrantKind.Homework, 40, ["fox", "canva"], true);
        Assert.Equal(GrantResult.Granted, h.Submit(request, Password));
        var end = clock.Now.AddMinutes(40);
        clock.Now = clock.Now.AddMinutes(10);
        Assert.Equal(end, Open().Status().Homework!.Deadline);
        sites = [Fox];
        Assert.False(h.Status().Homework!.Export);
        sites = [Fox, Canva];
        Assert.Equal(["fox"], Open().Status().Homework!.SiteIds);
        var change = request with { Id = Guid.NewGuid(), Kind = GrantKind.ChangeSites, Minutes = 0 };
        Assert.Equal(GrantResult.Granted, h.Submit(change, Password));
        Assert.Equal(end, h.Status().Homework!.Deadline);
        Assert.Equal(0, h.Status().ExtraSeconds);
        clock.Now = end;
        Assert.Null(h.Status().Homework);
    }

    [Fact]
    public void PasswordChangeRevokesExistingApprovals()
    {
        var h = Open();
        h.Submit(General(), Password);
        h.Submit(new(Guid.NewGuid(), GrantKind.Homework, 30, ["fox"], false), Password);
        h.SetPassword("second-test-secret");
        Assert.Null(h.Status().Homework);
        Assert.Equal(0, h.Status().ExtraSeconds);
        Assert.Equal(GrantResult.BadPassword, h.Submit(General(), Password));
        Assert.Equal(GrantResult.Granted, h.Submit(General(), "second-test-secret"));
        Assert.DoesNotContain(Password, File.ReadAllText(Path.Combine(folder.FullName, "test.db")));
    }

    [Fact]
    public void AFailedAuditWriteRollsBackTheCreditAndRequestId()
    {
        using var c = db.Open();
        using var command = c.CreateCommand();
        command.CommandText = "CREATE TRIGGER refuse BEFORE INSERT ON audit BEGIN SELECT RAISE(ABORT, 'unavailable'); END;";
        command.ExecuteNonQuery();
        var request = General();
        Assert.Throws<SqliteException>(() => Open().Submit(request, Password));
        Assert.Equal(0, Open().Status().ExtraSeconds);
        command.CommandText = "DROP TRIGGER refuse";
        command.ExecuteNonQuery();
        Assert.Equal(GrantResult.Granted, Open().Submit(request, Password));
    }

    [Fact]
    public void ChildCanAdjustTimeWithoutRevivingExpiredHomework()
    {
        var h = Open();
        GrantResult Adjust(GrantKind kind, int minutes, string secret = "") =>
            h.Submit(new(Guid.NewGuid(), kind, minutes, [], false), secret);
        Assert.Equal(GrantResult.Invalid, Adjust(GrantKind.Extend, 10));
        Assert.Equal(GrantResult.Granted, h.Submit(new(Guid.NewGuid(), GrantKind.Homework, 15, ["fox"], false), Password));
        Assert.Equal(GrantResult.BadPassword, Adjust(GrantKind.Extend, 10, "wrong"));
        Assert.Equal(GrantResult.Granted, Adjust(GrantKind.Extend, 10));
        Assert.Equal(GrantResult.Granted, Adjust(GrantKind.Shorten, 5));
        Assert.Equal(clock.Now.AddMinutes(20), h.Status().Homework!.Deadline);
        Assert.Equal(GrantResult.Granted, Adjust(GrantKind.Cancel, 0));
        Assert.Null(h.Status().Homework);
        Assert.Equal(GrantResult.Granted, h.Submit(new(Guid.NewGuid(), GrantKind.Homework, 5, ["fox"], false), Password));
        Assert.Equal(GrantResult.Granted, Adjust(GrantKind.Shorten, int.MaxValue));
        Assert.Null(h.Status().Homework);
        Assert.Equal(GrantResult.Invalid, Adjust(GrantKind.Extend, 5));
    }

    [Fact]
    public void ChildAdjustmentsPreservePausePermissionsAndParentBackoff()
    {
        var h = Open();
        Assert.Equal(GrantResult.Granted, h.Submit(new(Guid.NewGuid(), GrantKind.Homework, 10, ["canva"], true), Password));
        var paused = h.Status(true).Homework!;
        clock.Now = clock.Now.AddHours(1);
        for (int i = 0; i < 5; i++) h.Submit(General(), "wrong");
        var retry = h.Status().RetryAt;
        Assert.NotNull(retry);
        var extend = new GrantRequest(Guid.NewGuid(), GrantKind.Extend, 5, [], false);
        Assert.Equal(GrantResult.Granted, h.Submit(extend, ""));
        Assert.Equal(GrantResult.Duplicate, h.Submit(extend, ""));
        Assert.Equal(GrantResult.Granted, h.Submit(new(Guid.NewGuid(), GrantKind.Shorten, 2, [], false), ""));
        var adjusted = Open().Status().Homework!;
        Assert.Equal(paused.PausedAt, adjusted.PausedAt);
        Assert.Equal(paused.Deadline.AddMinutes(3), adjusted.Deadline);
        Assert.Equal(paused.SiteIds, adjusted.SiteIds);
        Assert.True(adjusted.Export);
        Assert.Equal(clock.Now.AddMinutes(13), h.Status(false).Homework!.Deadline);
        Assert.Equal(GrantResult.Granted, h.Submit(new(Guid.NewGuid(), GrantKind.Cancel, 0, [], false), ""));
        Assert.Equal(3, h.Audit().Count(x => x.Kind == AuditKind.HomeworkAdjusted));
        Assert.Equal(retry, h.Status().RetryAt);
        Assert.Null(h.Status().Homework);
    }

    [Fact]
    public void AuditCannotContainSiteUrlsDisguisedAsIds()
    {
        sites = [Fox with { Id = Fox.StartUrl }];
        Assert.Equal(GrantResult.Invalid, Open().Submit(new(Guid.NewGuid(), GrantKind.Homework,
            5, [Fox.StartUrl], false), Password));
        Assert.DoesNotContain("https://", System.Text.Json.JsonSerializer.Serialize(Open().Audit()));
    }

    [Fact]
    public void InvalidOptionsDoNotChangeAccess()
    {
        var h = Open();
        foreach (var request in new GrantRequest[] {
            General() with { Minutes = 0 }, General() with { Export = true },
            new(Guid.NewGuid(), GrantKind.Homework, 5, ["unknown"], false),
            new(Guid.NewGuid(), GrantKind.Homework, 5, ["fox"], true),
            new(Guid.NewGuid(), GrantKind.Homework, 5, [], false) })
            Assert.Equal(GrantResult.Invalid, h.Submit(request, Password));
        Assert.Null(h.Status().Homework);
        Assert.Equal(0, h.Status().ExtraSeconds);
    }

    public void Dispose() => folder.Delete(true);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 21, 14, 30, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
