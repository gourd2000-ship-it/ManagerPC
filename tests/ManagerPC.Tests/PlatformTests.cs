using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using ManagerPC.Service.Windows;
using ManagerPC.Core;
using Microsoft.Win32;
namespace ManagerPC.Tests;

[SupportedOSPlatform("windows")]
public class PlatformTests
{
    [Fact]
    public void WtsReadOnlySnapshotIdentifiesTestProcess()
    {
        using var me = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        var p = Assert.Single(WindowsSession.Processes(), x => x.Id == Environment.ProcessId);
        Assert.Equal(process.SessionId, p.Session);
        Assert.Equal(me.User, p.Owner);
        Assert.NotEmpty(p.Name);
        Assert.True(WindowsSession.AwakeTicks() > 0);
        using var session = new WindowsSession();
        Assert.False(session.Active(null));
    }

    [Fact]
    public void RegistryCodecRoundTripInTemporaryCurrentUserKey()
    {
        var path = @"Software\ManagerPC-tests-" + Guid.NewGuid().ToString("N");
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path);
            key.SetValue("External", 9);
            var writer = new ChromeStore(key);
            var goal = ChromePolicy.Build(OperatingMode.Waiting, [], null);
            writer.Write(goal.Diff(writer.Read()));
            Assert.Empty(goal.Diff(writer.Read()));
            Assert.Equal(9, key.GetValue("External"));
            using var list = key.CreateSubKey("URLAllowlist");
            list.SetValue("3", "bad");
            writer.Write(goal.Diff(writer.Read()));
            Assert.Empty(list.GetValueNames());
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, false); }
    }
    [Fact]
    public void ClosingLidWithExternalDisplayStaysActive()
    {
        Assert.True(WindowsSession.Charge(true, true, true, true));
        Assert.False(WindowsSession.Charge(true, true, false, true));
        Assert.False(WindowsSession.Charge(false, true, true, false));
        Assert.False(WindowsSession.Charge(true, false, true, false));
    }
}
