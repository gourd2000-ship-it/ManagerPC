using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using ManagerPC.Core;
using ManagerPC.Service.Auth;
using ManagerPC.Service.Ipc;
using ManagerPC.Service.Storage;

namespace ManagerPC.Tests;

[SupportedOSPlatform("windows")]
public sealed class ApprovalPipeTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("approval-pipe-");
    private readonly GrantHandler handler;
    private readonly SecurityIdentifier user = WindowsIdentity.GetCurrent().User!;
    private readonly uint session = (uint)Process.GetCurrentProcess().SessionId;

    public ApprovalPipeTests()
    {
        var db = new Database(Path.Combine(folder.FullName, "test.db"));
        db.Initialize();
        handler = new GrantHandler(db, () => [], TimeProvider.System);
    }

    [Fact]
    public void CommandLineSelectsCorrectChannelAndNeverAcceptsPasswordArguments()
    {
        var command = ApprovalConsole.Parse(["homework", "30", "fox,canva", "--export"]);
        Assert.False(command.Parent);
        Assert.True(command.NeedsPassword);
        Assert.False(ApprovalConsole.Parse(["homework", "10", "fox"]).NeedsPassword);
        Assert.False(ApprovalConsole.Parse(["extend", "10"]).NeedsPassword);
        Assert.False(ApprovalConsole.Parse(["shorten", "5"]).NeedsPassword);
        Assert.False(ApprovalConsole.Parse(["cancel"]).NeedsPassword);
        Assert.True(ApprovalConsole.Parse(["general", "10"]).NeedsPassword);
        Assert.True(ApprovalConsole.Parse(["sites", "fox"]).NeedsPassword);
        Assert.Equal(GrantKind.Homework, command.Request!.Kind);
        Assert.True(command.Request.Export);
        Assert.Equal(["fox", "canva"], command.Request.SiteIds);
        Assert.NotEqual(Guid.Empty, command.Request.Id);
        Assert.True(ApprovalConsole.Parse(["password"]).Parent);
        Assert.False(ApprovalConsole.Parse(["audit"]).NeedsPassword);
        Assert.Equal(new ApprovalConsole.Command(true, "diagnostics"), ApprovalConsole.Parse(["diagnostics"]));
        Assert.Throws<ArgumentException>(() => ApprovalConsole.Parse(["password", "plaintext"]));
        Assert.Throws<ArgumentException>(() => ApprovalConsole.Parse(["general", "-1"]));
        Assert.Throws<ArgumentException>(() => ApprovalConsole.Parse(["general", "30", "--export"]));
    }

    [Fact]
    public void StorageRejectsUnprotectedDirectoriesAndSeparatesAccounts()
    {
        Assert.Throws<UnauthorizedAccessException>(() => ApprovalStorage.Open(folder.FullName, user));
        var path = Path.Combine(folder.FullName, "private");
        var db = ApprovalStorage.Open(path, user);
        db.AddUsage(new DateOnly(2026, 12, 21), 42);
        Assert.Equal(42, ApprovalStorage.Open(path, user).GetUsage(new DateOnly(2026, 12, 21)));
        Assert.Throws<ArgumentException>(() => ApprovalWorker.ValidateAccounts(user, user));
        Assert.Throws<ArgumentException>(() => ApprovalWorker.ValidateAccounts(user,
            new SecurityIdentifier(WellKnownSidType.WorldSid, null)));
    }

    [Fact]
    public async Task ChildCanRequestApprovalButCannotRegisterOrReadAudit()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var name = Guid.NewGuid().ToString("N");
        var server = new ApprovalPipe(name, user, false, handler, () => session);
        var running = server.RunAsync(stop.Token);
        async Task<string> Send(string json) => await ApprovalClient.ExchangeAsync(name, user, json, stop.Token);
        try
        {
            Assert.Contains("Denied", await Send("""{"action":"audit"}"""));
            Assert.Contains("Denied", await Send("""{"action":"password","password":"fake"}"""));
            Assert.Contains("Denied", await Send("""{"action":"status","sid":"S-1-5-18"}"""));
            Assert.Contains("Denied", await Send("""{"action":"status","action":"audit"}"""));
            Assert.Contains("Denied", await Send("""{"action":"unknown"}"""));
            Assert.Contains("Denied", await Send("{broken"));
            Assert.False(handler.Status().Configured);
            handler.SetPassword("test-only");
            var grant = new GrantRequest(Guid.NewGuid(), GrantKind.General, 10, [], false);
            var payload = JsonSerializer.Serialize(new { action = "grant", password = "test-only", request = grant }, JsonSerializerOptions.Web);
            Assert.Contains("Granted", await Send(payload));
            Assert.Contains("Duplicate", await Send(payload));
            Assert.Contains("600", await Send("""{"action":"status"}"""));
        }
        finally { stop.Cancel(); await running; }
    }

    [Fact]
    public async Task ParentCommandsRequireAnActiveSessionAndTrustedServer()
    {
        var name = Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        uint active = uint.MaxValue;
        var running = new ApprovalPipe(name, user, true, handler, () => active).RunAsync(stop.Token);
        const string payload = """{"action":"password","password":"parent-test-only"}""";
        try
        {
            Assert.Contains("Denied", await ApprovalClient.ExchangeAsync(name, user, payload, stop.Token));
            active = session;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                ApprovalClient.ExchangeAsync(name, new SecurityIdentifier(WellKnownSidType.WorldSid, null), payload, stop.Token));
            Assert.False(handler.Status().Configured);
            Assert.Contains("Updated", await ApprovalClient.ExchangeAsync(name, user, payload, stop.Token));
            var result = await ApprovalClient.ExchangeAsync(name, user, """{"action":"audit"}""", stop.Token);
            Assert.Contains("PasswordChanged", result);
            Assert.DoesNotContain("parent-test-only", result);
        }
        finally { stop.Cancel(); await running; }
    }

    [Fact]
    public async Task WrongSidCannotUseEvenAnOpenPipe()
    {
        var name = Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var other = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var running = new ApprovalPipe(name, other, true, handler, () => session).RunAsync(stop.Token);
        try
        {
            Assert.Contains("Denied", await ApprovalClient.ExchangeAsync(name, user, """{"action":"audit"}""", stop.Token));
        }
        finally { stop.Cancel(); await running; }
    }

    public void Dispose() => folder.Delete(true);
}
