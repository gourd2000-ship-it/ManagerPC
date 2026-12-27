using ManagerPC.Core;
using ManagerPC.Service;
using ManagerPC.Service.Ipc;
using ManagerPC.Service.Storage;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace ManagerPC.Tests;

public class FamilyPipeTests
{
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task RealPipeSupportsParentConfigurationAndChildHomeworkOnly()
    {
        var folder = Directory.CreateTempSubdirectory();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var me = WindowsIdentity.GetCurrent();
        var owner = me.User!;
        var db = new Database(Path.Combine(folder.FullName, "data.db"));
        db.Initialize();
        db.AddUsage(DailyBudget.KoreaDate(DateTimeOffset.UtcNow), 401);
        var family = new FamilySession(db, folder.FullName, TimeProvider.System) { AllowTimeLimit = true };
        var channel = Guid.NewGuid().ToString();
        var run = FamilyHost.Listen(family, owner, owner, channel, () => (uint)System.Diagnostics.Process.GetCurrentProcess().SessionId, stop.Token);
        try
        {
            var parent = new FamilyClient(true, channel, owner);
            var child = new FamilyClient(false, channel, owner);
            await parent.Command(new { action = "password", password = "test" });
            await parent.Command(new { action = "timeLimit", enabled = true });
            await Assert.ThrowsAsync<InvalidOperationException>(() => child.Command(new { action = "timeLimit", enabled = false }));
            Assert.True((await child.Status()).TimeLimitOnly);
            var days = Week.Uniform(3, 0, 1440);
            var restartBaseOn = (await parent.Status()).BudgetDate;
            await parent.Command(new { action = "schedule", days });
            Assert.Equal(0, (await child.Status()).Remaining);
            var restart = new { action = "schedule", days, restartBaseOn };
            await Assert.ThrowsAsync<InvalidOperationException>(() => child.Command(restart));
            await parent.Command(restart);
            Assert.Equal(180, (await child.Status()).Remaining);
            await parent.Command(new { action = "schedule", days = Week.Uniform(15, 0, 1440) });
            Assert.Equal(900, (await child.Status()).Remaining);
            await Assert.ThrowsAsync<InvalidOperationException>(() => child.Report(1));
            await Assert.ThrowsAsync<InvalidOperationException>(() => child.Command(new { action = "reporting", enabled = true }));
            await Assert.ThrowsAsync<InvalidOperationException>(() => child.Command(new { action = "clearActivity" }));
            await Assert.ThrowsAsync<InvalidOperationException>(() => parent.Report(99));
            await parent.Command(new { action = "reporting", enabled = true });
            family.Tick(true);
            family.ChildProcesses(new Dictionary<int, string> { [7] = "msedge.exe" });
            await child.Command(new { action = "focus", sample = new FocusSample(7, "example.org") });
            Assert.Equal("example.org", Assert.Single((await parent.Report(7)).Hosts).Name);
            await parent.Command(new { action = "clearActivity" });
            Assert.Empty((await parent.Report(1)).Apps);
            family.Tick(false);
            await Assert.ThrowsAsync<InvalidOperationException>(() => child.Command(new { action = "stop", enabled = true }));
            await parent.Command(new { action = "import", json = SessionFlowTests.Sites });
            await Assert.ThrowsAsync<InvalidOperationException>(() => child.Command(new { action = "exportCapability", site = "art", enabled = false }));
            await parent.Command(new { action = "exportCapability", site = "art", enabled = false });
            Assert.False(Assert.Single((await parent.Status()).Sites).AllowExport);
            await parent.Command(new { action = "exportCapability", site = "art", enabled = true });
            var req = new GrantRequest(Guid.NewGuid(), GrantKind.Homework, 10, ["art"], true);
            var start = req with { Id = Guid.NewGuid(), Export = false };
            await Assert.ThrowsAsync<InvalidOperationException>(() => child.Command(new { action = "grant", request = start }));
            await parent.Command(new { action = "homeworkLimit", enabled = true });
            await Assert.ThrowsAsync<InvalidOperationException>(() => child.Command(new { action = "grant", request = req }));
            await child.Command(new { action = "grant", request = start });
            Assert.Equal(OperatingMode.Homework, (await child.Status()).Mode);
            var log = new PolicyLog(db, TimeProvider.System);
            log.Error("apply-chrome", new InvalidDataException("private"), family.Snapshot(), 3);
            await Assert.ThrowsAsync<InvalidOperationException>(() => child.Diagnostics());
            Assert.Contains("stage=apply-chrome", Assert.Single(await parent.Diagnostics()).Details);
            foreach (var kind in new[] { GrantKind.General, GrantKind.ChangeSites })
            {
                var request = new GrantRequest(Guid.NewGuid(), kind, kind == GrantKind.ChangeSites ? 0 : 1,
                    kind == GrantKind.ChangeSites ? ["art"] : [], false);
                await Assert.ThrowsAsync<InvalidOperationException>(() => child.Command(new { action = "grant", request }));
            }
            Task Adjust(GrantKind kind, int minutes) => child.Command(new { action = "grant",
                request = new GrantRequest(Guid.NewGuid(), kind, minutes, [], false) });
            var end = (await child.Status()).Homework!.Deadline;
            await Adjust(GrantKind.Extend, 10);
            Assert.Equal(end.AddMinutes(10), (await child.Status()).Homework!.Deadline);
            await Adjust(GrantKind.Shorten, 5);
            Assert.Equal(end.AddMinutes(5), (await child.Status()).Homework!.Deadline);
            await parent.Command(new { action = "homeworkLimit", enabled = false });
            await Assert.ThrowsAsync<InvalidOperationException>(() => Adjust(GrantKind.Extend, 10));
            await Adjust(GrantKind.Cancel, 0);
            Assert.Null((await child.Status()).Homework);
            await parent.Command(new { action = "homeworkLimit", enabled = true });
            await child.Command(new { action = "grant", password = "test", request = req });
            Assert.True((await child.Status()).Homework!.Export);
            await parent.Command(new { action = "exportCapability", site = "art", enabled = false });
            Assert.Null((await child.Status()).Homework);
            await parent.Command(new { action = "exportCapability", site = "art", enabled = true });
            await child.Command(new { action = "grant", password = "test", request = req with { Id = Guid.NewGuid() } });
            await parent.Command(new { action = "toggle", site = "art", enabled = false });
            Assert.Null((await child.Status()).Homework);
            await parent.Command(new { action = "stop", enabled = true });
            Assert.True((await child.Status()).Stopped);
            Assert.Contains("art", await parent.SiteFile());
        }
        finally { stop.Cancel(); await run; folder.Delete(true); }
    }
    [Fact]
    public void AnnouncementsDoNotRepeatAndRearmAfterExtension()
    {
        var warnings = new Warnings();
        Assert.Null(warnings.Update(80));
        Assert.Equal(60, warnings.Update(59));
        Assert.Null(warnings.Update(58));
        Assert.Equal(9, warnings.Update(9));
        Assert.Null(warnings.Update(9));
        Assert.Null(warnings.Update(301));
        Assert.Equal(300, warnings.Update(300));
        Assert.Null(warnings.Update(0));
    }
}
