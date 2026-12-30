using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using ManagerPC.Service.Windows;
using ManagerPC.Service.Ipc;
using ManagerPC.Core;
using Microsoft.Security.Extensions;
using Microsoft.Win32;
namespace ManagerPC.Tests;

[SupportedOSPlatform("windows")]
public class PlatformTests
{
    [Fact]
    public void ChromeShutdownAllowsBrieflyStaleAndRespawnedEntriesButRequiresAnEmptyProcessList()
    {
        int waited = 0, closes = 0;
        WindowsEnforcement.VerifyChromeClosed(() => Array.Empty<int>(), _ => closes++, ms => waited += ms);
        Assert.Equal(0, waited);
        Assert.Equal(0, closes);

        int[] stale = [1];
        WindowsEnforcement.VerifyChromeClosed(() => waited < 200 ? stale : [], _ => closes++, ms => waited += ms);
        Assert.Equal(200, waited);
        Assert.Equal(1, closes);

        // A helper respawned during pass 1 is closed on pass 2 instead of failing immediately.
        waited = 0; closes = 0;
        WindowsEnforcement.VerifyChromeClosed<int>(() => closes < 2 ? [10 + closes] : [], _ => closes++, ms => waited += ms);
        Assert.Equal(2, closes);
        Assert.Equal(500, waited);

        waited = 0; closes = 0;
        Assert.Throws<IOException>(() => WindowsEnforcement.VerifyChromeClosed<int>(() => [1], _ => closes++, ms => waited += ms));
        Assert.Equal(3, closes);
        Assert.Equal(1500, waited);
    }

    [Fact]
    public void FallbackMonitorSkipsRedundantPassWhenMonitorAlreadyRestrictedSession()
    {
        Assert.False(ApprovalWorker.NeedsFallbackMonitor("monitor", OperatingMode.Waiting));
        Assert.False(ApprovalWorker.NeedsFallbackMonitor("monitor", OperatingMode.Homework));
        Assert.True(ApprovalWorker.NeedsFallbackMonitor("monitor", OperatingMode.General));
        Assert.True(ApprovalWorker.NeedsFallbackMonitor("apply-chrome", OperatingMode.Homework));
        Assert.True(ApprovalWorker.NeedsFallbackMonitor("build-policy", OperatingMode.Homework));
    }

    [Fact]
    public void WindowsSyncMustMatchTheCurrentPollAndTheMeasuredRollback()
    {
        var now = new DateTimeOffset(2026, 12, 30, 6, 22, 23, 210, TimeSpan.Zero);
        const string after = "2026-12-30T06:22:22.897Z", before = "2026-12-30T06:22:37.88Z";
        bool Matches(ulong uptime = 164540, int skew = 14190, string oldTime = before, int secondsLater = 0) =>
            WindowsTimeSync.Matches(now.AddSeconds(secondsLater), TimeSpan.FromSeconds(1),
                TimeSpan.FromMilliseconds(skew), uptime, after, oldTime, 164234);
        Assert.True(Matches());
        Assert.False(Matches(165540));
        Assert.False(Matches(164000));
        Assert.False(Matches(skew: 14000));
        Assert.False(Matches(oldTime: "invalid"));
        Assert.False(Matches(secondsLater: 2));
        Assert.False(Matches(secondsLater: -1));
    }

    [Fact]
    public void ProfileNeedsBothHivesForTheSameChild()
    {
        const string sid = "S-1-5-21-100-200-300-1002";
        const string classes = sid + "_Classes";
        Assert.False(WindowsSession.ProfileLoaded(sid, []));
        Assert.False(WindowsSession.ProfileLoaded(sid, [sid, "S-1-5-21-100-200-300-1001_Classes"]));
        Assert.False(WindowsSession.ProfileLoaded(sid, [classes, sid + ".bak"]));
        Assert.True(WindowsSession.ProfileLoaded(sid, [classes, ".DEFAULT", sid]));
    }

    [Fact]
    public void SignedOutChildDefersChromeWorkButExplicitRecoveryStillChecksTheProfile()
    {
        var child = new SecurityIdentifier("S-1-5-21-100-200-300-1002");
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var backup = Path.Combine(folder.FullName, $"chrome-{child.Value}.json");
            File.WriteAllText(backup, """{"AudioCaptureAllowedUrls/1":null}""");
            var platform = new WindowsEnforcement(child);
            var chrome = new ChildChrome(child, folder.FullName, platform);
            chrome.Reconcile(null, true);
            chrome.Reconcile(null, false);
            chrome.Reconcile(ChromePolicy.Build(OperatingMode.Waiting, [], null), false);
            Assert.Throws<IOException>(() => chrome.Reconcile(null, false, recovery: true));
            platform.Session = 1;
            Assert.Throws<IOException>(() => chrome.Reconcile(null, true));
            Assert.True(File.Exists(backup));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void AccessDeniedShowsOnlyTheBlockedFileNameWhileTheFaultIsActive()
    {
        var error = new System.ComponentModel.Win32Exception(5);
        Assert.Null(ApprovalWorker.DeniedApp(error));
        error.Data["app"] = "C:\\private\\folder\\Example.exe\r\n";
        Assert.Equal("Example.exe", ApprovalWorker.DeniedApp(new IOException("close", error)));
        var other = new System.ComponentModel.Win32Exception(87);
        other.Data["app"] = "Example.exe";
        Assert.Null(ApprovalWorker.DeniedApp(other));
    }

    [Fact]
    public void DisplayClockExcludesStandbyWorkEvenWithoutPollingOrWithDuplicateNotifications()
    {
        long awake = 50;
        var display = new DisplayClock(() => awake);
        Assert.Equal(50, display.Ticks());
        awake += 7;
        display.Set(false);
        awake += 500;
        display.Set(false);
        Assert.False(display.On);
        Assert.Equal(57, display.Ticks());
        awake += 250;
        display.Set(true);
        display.Set(true);
        awake += 3;
        Assert.True(display.On);
        Assert.Equal(60, display.Ticks());
    }

    [Theory]
    [InlineData("STSESS.EXE")]
    [InlineData(@"Nz32\StSess32.exe")]
    public void SessionHelperIsNotAllowedByFileNameAlone(string relativePath)
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var install = Path.Combine(root, @"AhnLab\Safe Transaction");
        Assert.True(SecurityHelpers.IsInstallPath(Path.Combine(install, relativePath)));
        Assert.True(SecurityHelpers.IsInstallPath(Path.Combine(install, "MUpdate2", relativePath)));
        Assert.False(SecurityHelpers.IsInstallPath(Path.Combine(root, "AhnLabFake", "StSess.exe")));
        Assert.False(SecurityHelpers.IsInstallPath(Path.Combine(install, @"..\..\Users\child\StSess.exe")));
        Assert.False(SecurityHelpers.IsInstallPath(Path.Combine(Path.GetTempPath(), @"AhnLab\Safe Transaction", relativePath)));
        Assert.False(SecurityHelpers.IsInstallPath(relativePath));
        foreach (var mode in new[] { OperatingMode.Waiting, OperatingMode.Homework })
        {
            Assert.True(AppDecision.Restrict(Path.GetFileName(relativePath), true, mode));
            Assert.True(AppDecision.Restrict("game.exe", true, mode));
        }
    }

    [Theory]
    [InlineData(Environment.SpecialFolder.ProgramFilesX86, @"AhnLab\EPP Agent\1.0\bin\neat.exe", "AhnLab, Inc.")]
    [InlineData(Environment.SpecialFolder.ProgramFilesX86, @"AhnLab\ESA Agent\1.0\esaui.exe", "AhnLab, Inc.")]
    [InlineData(Environment.SpecialFolder.ProgramFilesX86, @"AhnLab\ESA Agent\1.0\esatray.exe", "AhnLab, Inc.")]
    [InlineData(Environment.SpecialFolder.ProgramFilesX86, @"AhnLab\ESA Agent\1.0\esatoast.exe", "AhnLab, Inc.")]
    [InlineData(Environment.SpecialFolder.ProgramFilesX86, @"AhnLab\ESA Agent\2.0\esawidget.exe", "AhnLab, Inc.")]
    [InlineData(Environment.SpecialFolder.ProgramFiles, @"AhnLab\V3IS90\V3UI.exe", "AhnLab, Inc.")]
    [InlineData(Environment.SpecialFolder.ProgramFiles, @"AhnLab\V3IS90\V3APKmd.exe", "AhnLab, Inc.")]
    [InlineData(Environment.SpecialFolder.ProgramFiles, @"AhnLab\V3IS100\V3Tray.exe", "AhnLab, Inc.")]
    [InlineData(Environment.SpecialFolder.ProgramFiles, @"White Security Center\Agent\WSCTray.exe", "Everyzone Inc.")]
    public void EndpointHelperRequiresVendorInstallRootAndMatchingPublisher(
        Environment.SpecialFolder folder, string relativePath, string publisher)
    {
        var image = Path.Combine(Environment.GetFolderPath(folder), relativePath);
        var other = publisher == "AhnLab, Inc." ? "Everyzone Inc." : "AhnLab, Inc.";
        Assert.True(SecurityHelpers.TrustedSigner(image, SignatureState.SignedAndTrusted, SignatureKind.Embedded, publisher));
        Assert.False(SecurityHelpers.TrustedSigner(image, SignatureState.SignedAndTrusted, SignatureKind.Embedded, other));
        Assert.False(SecurityHelpers.TrustedSigner(image, SignatureState.SignedAndNotTrusted, SignatureKind.Embedded, publisher));
        Assert.False(SecurityHelpers.TrustedSigner(image, SignatureState.SignedAndTrusted, SignatureKind.None, publisher));
        Assert.False(SecurityHelpers.IsInstallPath(Path.Combine(Path.GetTempPath(), relativePath)));
        Assert.False(SecurityHelpers.IsInstallPath(Path.Combine(Environment.GetFolderPath(folder), "OtherVendor", Path.GetFileName(image))));
        foreach (var mode in new[] { OperatingMode.Waiting, OperatingMode.Homework })
            Assert.True(AppDecision.Restrict(Path.GetFileName(image), true, mode));
    }

    [Theory]
    [InlineData(SignatureState.SignedAndTrusted, SignatureKind.Embedded, "AhnLab, Inc.", true)]
    [InlineData(SignatureState.SignedAndTrusted, SignatureKind.Embedded, "Other, Inc.", false)]
    [InlineData(SignatureState.SignedAndNotTrusted, SignatureKind.Embedded, "AhnLab, Inc.", false)]
    [InlineData(SignatureState.Invalid, SignatureKind.Embedded, "AhnLab, Inc.", false)]
    [InlineData(SignatureState.Unsigned, SignatureKind.None, null, false)]
    public void OnlyTrustedAhnLabSignatureQualifies(SignatureState state, SignatureKind kind, string? publisher, bool expected)
    {
        var image = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            @"AhnLab\Safe Transaction\StSess.exe");
        Assert.Equal(expected, SecurityHelpers.TrustedSigner(image, state, kind, publisher));
    }

    [Fact]
    public void PinnedHandleDistinguishesExitedProcessesFromLiveOnes()
    {
        using var current = Process.GetCurrentProcess();
        Assert.False(WindowsEnforcement.Exited(current.SafeHandle));
        using var finished = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c exit 0")
            { UseShellExecute = false, CreateNoWindow = true })!;
        var handle = finished.SafeHandle;
        Assert.True(finished.WaitForExit(5000));
        Assert.True(WindowsEnforcement.Exited(handle));
    }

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
    public void SwitchingHomeworkRemovesSchoolPopupPermissionFromRegistry()
    {
        var path = @"Software\ManagerPC-tests-" + Guid.NewGuid().ToString("N");
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path);
            var writer = new ChromeStore(key);
            var sites = new Service.Sites.SiteStore(Path.Combine(AppContext.BaseDirectory, "sites.json"))
                .Read().Sites.Select(site => site with { Enabled = true }).ToArray();
            var fox = ChromePolicy.Probe(sites, "fox", false);
            writer.Write(fox.Diff(writer.Read()));
            Assert.Equal("https://school.littlefox.co.kr:443", writer.Read()["PopupsAllowedForUrls/1"]);
            Assert.Empty(fox.Diff(writer.Read()));

            var canva = ChromePolicy.Probe(sites, "canva", false);
            writer.Write(canva.Diff(writer.Read()));
            Assert.False(writer.Read().ContainsKey("PopupsAllowedForUrls/1"));
            Assert.Empty(canva.Diff(writer.Read()));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, false); }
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
    public void ChargingRequiresAnUnlockedChildWithDisplayOnAndLidOpen()
    {
        Assert.True(WindowsSession.Charge(true, true, true, false));
        Assert.False(WindowsSession.Charge(true, true, true, true));
        Assert.False(WindowsSession.Charge(true, true, false, false));
        Assert.False(WindowsSession.Charge(false, true, true, false));
        Assert.False(WindowsSession.Charge(true, false, true, false));
    }

    [Fact]
    public void ClosingLidPausesEvenWithExternalDisplayAndOverlappingPowerEvents()
    {
        long awake = 10;
        var display = new DisplayClock(() => awake);
        display.Set(closed: true);
        awake += 50;
        display.Set(on: true);
        Assert.False(display.On);
        Assert.Equal(10, display.Ticks());
        display.Set(on: false);
        awake += 12;
        display.Set(closed: false);
        Assert.False(display.On);
        awake += 9;
        display.Set(on: true);
        Assert.True(display.On);
        awake += 3;
        Assert.Equal(13, display.Ticks());

        display.Set(closed: true);
        awake += 100;
        display.Set(closed: true);
        display.Set(closed: false);
        Assert.Equal(13, display.Ticks());
        Assert.True(display.On);
    }
}
